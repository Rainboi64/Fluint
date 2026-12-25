//
// SurfaceWriter.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Shaders;

/// <summary>Writes one surface with the functions it uses. It goes on after something that a graphics card cannot do, so that all of it is said at once.</summary>
/// <remarks>
///     Every function becomes one of the shader. Boxes that only calculate are written in front of the box that needs them, each once.
///     A shader has no jumps, so where white wires part, a number says which box is next: every box looks whether it is its turn.
///     They are written in an order in which none leads back.
/// </remarks>
internal sealed class SurfaceWriter(CheckedScript script)
{
    // For every point of a picture, 60 times a second. A noise counts as many.
    private const long MostWork = 20_000;
    private const int MostRounds = 1000;
    private const int WorkOfNoise = 20;

    private readonly Dictionary<int, long> _done = [];
    private readonly List<string> _images = [];
    private readonly List<ScriptProblem> _problems = [];
    private readonly HashSet<(string, string)> _said = [];
    private readonly List<int> _settings = [];
    private readonly List<int> _shared = [];
    private readonly StringBuilder _text = new();
    private readonly SortedSet<int> _variables = [];
    private readonly HashSet<int> _working = [];

    private CheckedFunction Surface => script.Functions[script.Surface];

    public ScriptShader? Write(out IReadOnlyList<ScriptProblem> problems)
    {
        problems = _problems;
        var work = Function(script.Surface);
        if (work > MostWork)
        {
            Say("", $"It is too much work for every point: about {work} steps, and at most {MostWork} are allowed.", "Let loops go around less often.");
        }

        if (_settings.Count > ScriptShader.MostSettings)
        {
            Say("", $"It uses {_settings.Count} settings. A surface can have {ScriptShader.MostSettings}.");
        }

        if (_images.Count > ScriptShader.MostImages)
        {
            Say("", $"It uses {_images.Count} pictures. A surface can have {ScriptShader.MostImages}.");
        }

        if (_shared.Count > ScriptShader.MostShared)
        {
            Say("", $"It reads {_shared.Count} values of the level. A surface can read {ScriptShader.MostShared}.");
        }

        if (_problems.Count > 0)
        {
            return null;
        }

        var boxes = Surface.Body.Boxes;
        var ends = boxes.Where(box => box.Kind == CheckedKind.Return).ToList();
        var time = IndexOf(ScriptSurfaces.Takes.Select(pin => pin.Name), "time");
        return new ScriptShader(ShaderMath.Tools + Variables() + _text + Main(), [.. _settings.Select(index => script.Variables[index]).Select(setting => new ScriptShaderSetting(setting.Name, setting.Type, ScriptSurfaces.ToShader(setting.Default)))],
            [.. _images])
        {
            UsesTime = boxes.SelectMany(box => box.Inputs).Any(input => WireOf(input.Value) is { Box: 0 } wire && wire.Output == time),
            Shared = [.. _shared.Select(index => script.Variables[index]).Select(value => new ScriptShaderValue(value.Name, ScriptSurfaces.ToShader(value.Default).X, value.Per == ScriptPer.Cell))],
            HasBumps = ends.Exists(end => !IsNothing(end, "bumps")), IsSeeThrough = ends.Exists(end => !IsNothing(end, "transparency"))
        };

        static bool IsNothing(CheckedBox end, string name)
        {
            return end.Inputs.First(input => input.Name == name).Value is CheckedValue.Typed { Value: 0.0 };
        }

        static int IndexOf(IEnumerable<string> names, string name)
        {
            return names.TakeWhile(other => other != name).Count();
        }
    }

    private void Say(string box, string message, string? hint = null)
    {
        if (_said.Add((box, message)))
        {
            _problems.Add(new ScriptProblem(box, message, hint));
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Whole functions
    // ---------------------------------------------------------------------------------------------------------

    private string Variables()
    {
        return string.Concat(_variables.Select(index => $"{ShaderMath.NameOf(script.Variables[index].Type)} script_v{index};\n"));
    }

    // The names of what goes in and out are those that everybody else knows.
    private string Main()
    {
        var names = ScriptSurfaces.Takes.Select(pin => (Text: $"{ShaderMath.NameOf(ScriptTypes.Find(pin.Type)!)} {pin.Name}", pin.Name))
            .Concat(ScriptSurfaces.Gives.Select(input => (Text: $"out {ShaderMath.NameOf(ScriptTypes.Find(input.Type)!)} {input.Name}", input.Name))).ToList();
        var first = string.Concat(_variables.Select(index => $"    script_v{index} = {ShaderMath.Literal(script.Variables[index].Default)};\n"));
        return $"void script_surface({string.Join(", ", names.Select(name => name.Text))})\n{{\n{first}    script_f{script.Surface}({string.Join(", ", names.Select(name => name.Name))});\n}}\n";
    }

    /// <summary>Writes a function, after those that it calls.</summary>
    /// <returns>How much work it is.</returns>
    private long Function(int index)
    {
        if (_done.TryGetValue(index, out var known))
        {
            return known;
        }

        var function = script.Functions[index];
        _working.Add(index);
        var parameters = new List<string>();
        for (var i = 0; i < function.Takes.Length; i++)
        {
            parameters.Add($"{TypeOf(function.Takes[i].Type, function.Name, $"\"{function.Takes[i].Name}\"")} b0_{i}");
        }

        for (var i = 0; i < function.Gives.Length; i++)
        {
            parameters.Add($"out {TypeOf(function.Gives[i].Type, function.Name, $"\"{function.Gives[i].Name}\"")} g{i}");
        }

        var text = new StringBuilder($"void script_f{index}({string.Join(", ", parameters)})\n{{\n");
        var body = function.Body.Boxes;
        long work;
        if (function.OnlyCalculates)
        {
            work = Act(function.Result, body, text, "    ", _ => "");
        }
        else
        {
            for (var i = 0; i < function.Gives.Length; i++)
            {
                text.Append($"    g{i} = {Nothing(function.Gives[i].Type)};\n");
            }

            // What a box that acts has given can be used until the end, also by one that does not know whether it has run.
            for (var i = 1; i < body.Length; i++)
            {
                for (var output = 0; !body[i].OnlyCalculates && output < body[i].Outputs.Length; output++)
                {
                    text.Append($"    {TypeOf(body[i].Outputs[output].Type, body[i].Label, $"\"{body[i].Outputs[output].Name}\"")} b{i}_{output} = {Nothing(body[i].Outputs[output].Type)};\n");
                }
            }

            work = Region(body[0].Then[0].Box, body, text, "    ");
        }

        _text.Append(text).Append("}\n\n");
        _working.Remove(index);
        _done.Add(index, work);
        return work;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Order
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Everything from a box on, until no white wire goes further: a whole function, or the inside of a loop.</summary>
    private long Region(int start, ImmutableArray<CheckedBox> body, StringBuilder text, string indent)
    {
        if (start < 0)
        {
            return 0;
        }

        var order = OrderFrom(start, body);
        var hasWays = order.Exists(index => IsIf(body[index]));
        var next = $"next{start}";
        if (hasWays)
        {
            text.Append($"{indent}int {next} = {start};\n");
        }

        long work = 0;
        foreach (var index in order)
        {
            text.Append(hasWays ? $"{indent}if ({next} == {index}) {{\n" : $"{indent}{{\n");
            work += Act(index, body, text, indent + "    ", box => hasWays ? $"{next} = {box};" : "");
            text.Append($"{indent}}}\n");
        }

        return work;
    }

    /// <summary>The boxes that come after this one, without what is inside of loops, so that every box comes before those it leads to.</summary>
    private static List<int> OrderFrom(int start, ImmutableArray<CheckedBox> body)
    {
        var order = new List<int>();
        var seen = new HashSet<int> { start };
        var way = new Stack<(int Box, int Next)>([(start, 0)]);
        while (way.TryPop(out var at))
        {
            var box = body[at.Box];
            if (at.Next == box.Then.Length)
            {
                order.Add(at.Box);
                continue;
            }

            way.Push((at.Box, at.Next + 1));
            var next = box.Then[at.Next].Box;
            if (next >= 0 && !(IsLoop(box) && at.Next == 0) && seen.Add(next))
            {
                way.Push((next, 0));
            }
        }

        order.Reverse();
        return order;
    }

    private static bool IsIf(CheckedBox box)
    {
        return box is { Kind: CheckedKind.Operation, Operation: ScriptOperation.If };
    }

    private static bool IsLoop(CheckedBox box)
    {
        return box is { Kind: CheckedKind.Operation, Operation: ScriptOperation.Repeat or ScriptOperation.RepeatWhile or ScriptOperation.ForEach };
    }

    /// <summary>One box that acts, or the end of a function, with all that it needs in front of it.</summary>
    /// <param name="index">Which box.</param>
    /// <param name="body">All of them.</param>
    /// <param name="text">Gets the code.</param>
    /// <param name="indent">In front of every line.</param>
    /// <param name="to">The code for going on with another box.</param>
    private long Act(int index, ImmutableArray<CheckedBox> body, StringBuilder text, string indent, Func<int, string> to)
    {
        var box = body[index];
        var work = 1 + Calculate(box, body, text, indent);
        var after = box.Then.Length > 0 ? to(box.Then[^1].Box) : "";
        switch (box.Kind)
        {
            case CheckedKind.Return:
                for (var i = 0; i < box.Inputs.Length; i++)
                {
                    text.Append($"{indent}g{i} = {Read(box, box.Inputs[i], body)};\n");
                }

                after = "return;";
                break;
            case CheckedKind.Set or CheckedKind.Increase when script.Variables[box.Variable].Per == ScriptPer.Run:
                var variable = VariableOf(box);
                var value = Read(box, box.Inputs[0], body);
                text.Append($"{indent}{variable} = {(box.Kind == CheckedKind.Set ? value : $"{variable} + {value}")};\n");
                break;
            case CheckedKind.Call:
                work += Call(index, box, body, text, indent);
                break;
            case CheckedKind.Operation when box.Operation == ScriptOperation.If:
                text.Append($"{indent}if ({Read(box, box.Inputs[0], body)}) {{ {to(box.Then[0].Box)} }} else {{ {to(box.Then[1].Box)} }}\n");
                return work;
            case CheckedKind.Operation when box.Operation == ScriptOperation.Repeat:
                work += Repeat(index, box, body, text, indent);
                break;
            case CheckedKind.Operation when box.Operation == ScriptOperation.RepeatWhile:
                Say(box.Label, "It is not known beforehand when \"repeat-while\" ends, and a graphics card needs an end.", "Use \"repeat\" with a number, and \"if\" inside of it.");
                break;
            case CheckedKind.Operation when box.Operation == ScriptOperation.ForEach:
                break; // Its list was refused.
            case CheckedKind.Method:
                Refuse(box);
                break;
            default:
                Say(box.Label, "A graphics card cannot do this.");
                break;
        }

        text.Append($"{indent}{after}\n");
        return work;
    }

    private long Repeat(int index, CheckedBox box, ImmutableArray<CheckedBox> body, StringBuilder text, string indent)
    {
        if (MostOf(box.Inputs[0].Value, body) is not { } most)
        {
            Say(box.Label, "It is not known beforehand how often it goes around at most, and a graphics card needs that.", "Type a number, or use a setting that has a \"max\", or lead the wire through \"limit\" or \"smaller-of\" with a typed number.");
            return 0;
        }

        if (most > MostRounds)
        {
            Say(box.Label, string.Create(CultureInfo.InvariantCulture, $"It goes around up to {most} times for every point. At most {MostRounds} are allowed."));
            return 0;
        }

        text.Append($"{indent}int count{index} = {Read(box, box.Inputs[0], body)};\n{indent}for (int round{index} = 1; round{index} <= count{index}; round{index}++) {{\n{indent}    b{index}_0 = round{index};\n");
        var work = Region(box.Then[0].Box, body, text, indent + "    ");
        text.Append($"{indent}}}\n");
        return Math.Min((work + 1) * Math.Max(0, (long)most), long.MaxValue / 1_000_000);
    }

    /// <summary>The largest that a number can be, or null when nobody knows.</summary>
    private double? MostOf(CheckedValue value, ImmutableArray<CheckedBox> body)
    {
        switch (value)
        {
            case CheckedValue.Typed typed:
                return Convert.ToDouble(typed.Value, CultureInfo.InvariantCulture);
            case CheckedValue.Converted converted:
                return MostOf(converted.From, body) is { } most ? Math.Round(most, MidpointRounding.AwayFromZero) : null;
            case CheckedValue.Wire wire when body[wire.Box] is { Kind: CheckedKind.Get } get:
                var variable = script.Variables[get.Variable];
                return variable.Per != ScriptPer.Script ? null : variable.IsSetting ? variable.Max : Convert.ToDouble(variable.Default, CultureInfo.InvariantCulture);
            case CheckedValue.Wire wire when body[wire.Box] is { Kind: CheckedKind.Operation, Operation: ScriptOperation.Limit } limit:
                return MostOf(limit.Inputs[2].Value, body);
            case CheckedValue.Wire wire when body[wire.Box] is { Kind: CheckedKind.Operation, Operation: ScriptOperation.SmallerOf } smaller:
                var (a, b) = (MostOf(smaller.Inputs[0].Value, body), MostOf(smaller.Inputs[1].Value, body));
                return a == null || b < a ? b : a;
            default:
                return null;
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Values
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Writes the boxes that only calculate and that a box needs, directly or through others.</summary>
    private long Calculate(CheckedBox root, ImmutableArray<CheckedBox> body, StringBuilder text, string indent)
    {
        var needed = new SortedSet<int>();
        var open = new Stack<CheckedBox>([root]);
        while (open.TryPop(out var one))
        {
            foreach (var input in one.Inputs)
            {
                if (WireOf(input.Value) is { } wire && body[wire.Box].OnlyCalculates && needed.Add(wire.Box))
                {
                    open.Push(body[wire.Box]);
                }
            }
        }

        // One that calculates comes after those it needs.
        long work = 0;
        foreach (var index in needed)
        {
            work += Calculate(index, body[index], body, text, indent);
        }

        return work;
    }

    private long Calculate(int index, CheckedBox box, ImmutableArray<CheckedBox> body, StringBuilder text, string indent)
    {
        switch (box.Kind)
        {
            case CheckedKind.Method:
                Refuse(box);
                return 1;
            case CheckedKind.Call:
                for (var i = 0; i < box.Outputs.Length; i++)
                {
                    text.Append($"{indent}{TypeOf(box.Outputs[i].Type, box.Label, "What it gives")} b{index}_{i};\n");
                }

                return Call(index, box, body, text, indent);
            case CheckedKind.Get:
                text.Append($"{indent}{TypeOf(box.Outputs[0].Type, box.Label, "The variable")} b{index}_0 = {VariableOf(box)};\n");
                return 1;
        }

        var inputs = box.Inputs.Select((input, i) => box.Operation == ScriptOperation.Image && i == 0 ? "" : Read(box, input, body)).ToArray();
        if (box.Operation is ScriptOperation.PartsOfColor or ScriptOperation.PartsOfPlace)
        {
            text.Append($"{indent}float b{index}_0 = {inputs[0]}.x, b{index}_1 = {inputs[0]}.y, b{index}_2 = {inputs[0]}.z;\n");
            return 1;
        }

        text.Append($"{indent}{TypeOf(box.Outputs[0].Type, box.Label, "What it gives")} b{index}_0 = {Operate(box, inputs)};\n");
        return box.Operation is ScriptOperation.Noise or ScriptOperation.Image ? WorkOfNoise : 1;
    }

    private string Operate(CheckedBox box, string[] inputs)
    {
        var a = inputs.Length > 0 ? inputs[0] : "";
        var b = inputs.Length > 1 ? inputs[1] : "";
        var all = string.Join(", ", inputs);
        return box.Operation switch
        {
            ScriptOperation.Plus => $"{a} + {b}",
            ScriptOperation.Minus => $"{a} - {b}",
            ScriptOperation.Times => $"{a} * {b}",
            ScriptOperation.DividedBy => $"script_divide({all})",
            ScriptOperation.Remainder => $"script_remainder({all})",
            ScriptOperation.Power => $"script_power({all})",
            ScriptOperation.SmallerOf => $"min({all})",
            ScriptOperation.LargerOf => $"max({all})",
            ScriptOperation.Limit => $"script_within({all})",
            ScriptOperation.Absolute => $"abs({a})",
            ScriptOperation.Round => $"script_round({a})",
            ScriptOperation.RoundDown => $"floor({a})",
            ScriptOperation.RoundUp => $"ceil({a})",
            ScriptOperation.SquareRoot => $"sqrt(max({a}, 0.0))",
            ScriptOperation.Sine => $"sin(script_radians({a}))",
            ScriptOperation.Cosine => $"cos(script_radians({a}))",
            ScriptOperation.Equal => $"{a} == {b}",
            ScriptOperation.NotEqual => $"{a} != {b}",
            ScriptOperation.MoreThan => $"{a} > {b}",
            ScriptOperation.LessThan => $"{a} < {b}",
            ScriptOperation.AtLeast => $"{a} >= {b}",
            ScriptOperation.AtMost => $"{a} <= {b}",
            ScriptOperation.AllOf => inputs.Length == 0 ? "true" : string.Join(" && ", inputs),
            ScriptOperation.AnyOf => inputs.Length == 0 ? "false" : string.Join(" || ", inputs),
            ScriptOperation.Not => $"!{a}",
            ScriptOperation.Choose => $"{a} ? {b} : {inputs[2]}",
            ScriptOperation.Mix => $"{a} + ({b} - {a}) * {inputs[2]}",
            ScriptOperation.Noise => $"script_noise({all})",
            ScriptOperation.Color or ScriptOperation.Place => $"vec3({all})",
            ScriptOperation.Distance => $"distance({all})",
            ScriptOperation.Image => $"script_picture(script_image{ImageOf(box)}, {b}, {inputs[2]}, {inputs[3]})",
            _ => Unknown(box)
        };
    }

    private string Unknown(CheckedBox box)
    {
        Say(box.Label, "A graphics card cannot do this.");
        return "0";
    }

    private int ImageOf(CheckedBox box)
    {
        var file = (string)((CheckedValue.Typed)box.Inputs[0].Value).Value;
        var index = _images.IndexOf(file);
        if (index < 0)
        {
            index = _images.Count;
            _images.Add(file);
        }

        return index;
    }

    private long Call(int index, CheckedBox box, ImmutableArray<CheckedBox> body, StringBuilder text, string indent)
    {
        var function = script.Functions[box.Function];
        if (function.CallsItself || _working.Contains(box.Function))
        {
            Say(box.Label, $"The function \"{function.Name}\" calls itself. A graphics card cannot do that.", "Use \"repeat\" with a number.");
            return 0;
        }

        var arguments = box.Inputs.Select(input => Read(box, input, body)).Concat(Enumerable.Range(0, box.Outputs.Length).Select(output => $"b{index}_{output}"));
        text.Append($"{indent}script_f{box.Function}({string.Join(", ", arguments)});\n");
        return Function(box.Function);
    }

    private string VariableOf(CheckedBox box)
    {
        var variable = script.Variables[box.Variable];
        var type = TypeOf(variable.Type, box.Label, "The variable");
        if (variable.Per == ScriptPer.Run)
        {
            _variables.Add(box.Variable);
            return $"script_v{box.Variable}";
        }

        if (variable.IsShared)
        {
            var slot = _shared.IndexOf(box.Variable);
            if (slot < 0)
            {
                slot = _shared.Count;
                _shared.Add(box.Variable);
            }

            if (box.Inputs.Any(input => WireOf(input.Value) != null))
            {
                Say(box.Label, "A surface knows a value only at the point that is seen, not in another cell.", "Take the wire to \"cell\" away.");
            }

            return type switch
            {
                "bool" => $"script_shared[{slot}] >= 0.5",
                "int" => $"script_whole(script_shared[{slot}])",
                "float" => $"script_shared[{slot}]",
                _ => Unknown(box)
            };
        }

        if (variable.Per == ScriptPer.Cell)
        {
            Say(box.Label, "A surface has no cells.", "A material does not know about the grid of a script that runs.");
            return "0";
        }

        if (!variable.IsSetting)
        {
            return ShaderMath.NameOf(variable.Type) == null ? "0" : ShaderMath.Literal(variable.Default);
        }

        var place = _settings.IndexOf(box.Variable);
        if (place < 0)
        {
            place = _settings.Count;
            _settings.Add(box.Variable);
        }

        return type switch
        {
            "bool" => $"script_settings[{place}].x > 0.5",
            "int" => $"script_whole(script_settings[{place}].x)",
            "vec3" => $"script_settings[{place}].xyz",
            _ => $"script_settings[{place}].x"
        };
    }

    private string Read(CheckedBox box, CheckedInput input, ImmutableArray<CheckedBox> body)
    {
        var value = Read(box, input.Name, input.Value, body);
        if (input.Value is CheckedValue.Typed || (input.Min ?? input.Max) == null || !input.Value.Type.IsNumber)
        {
            return value;
        }

        return input.Value.Type == ScriptTypes.Whole
            ? $"script_within({value}, {ShaderMath.Literal((int)Math.Ceiling(input.Min ?? int.MinValue))}, {ShaderMath.Literal((int)Math.Floor(input.Max ?? int.MaxValue))})"
            : $"script_within({value}, {ShaderMath.Number(input.Min ?? double.MinValue)}, {ShaderMath.Number(input.Max ?? double.MaxValue)})";
    }

    private string Read(CheckedBox box, string name, CheckedValue value, ImmutableArray<CheckedBox> body)
    {
        if (TypeOf(value.Type, box.Label, $"The input \"{name}\"") == Refused)
        {
            return "0";
        }

        switch (value)
        {
            case CheckedValue.Typed typed:
                return $"({ShaderMath.Literal(typed.Value)})";
            case CheckedValue.Wire wire:
                return $"b{wire.Box}_{wire.Output}";
            case CheckedValue.Converted converted:
                var from = Read(box, name, converted.From, body);
                return converted.Type == ScriptTypes.Whole ? $"script_whole({from})" : converted.Type == ScriptTypes.Number ? $"float({from})" : from;
            default:
                Say(box.Label, $"The input \"{name}\" is something that a graphics card does not have.");
                return "0";
        }
    }

    private static CheckedValue.Wire? WireOf(CheckedValue value)
    {
        return value switch
        {
            CheckedValue.Wire wire => wire,
            CheckedValue.Converted converted => WireOf(converted.From),
            _ => null
        };
    }

    // It has to be some type, so that the rest can be looked at. Nobody compiles it.
    private const string Refused = "refused";

    private string TypeOf(ScriptType type, string box, string what)
    {
        if (ShaderMath.NameOf(type) is { } name)
        {
            return name;
        }

        Say(box, $"{what} is a {type}, and a graphics card has nothing like that.", "It knows truths, numbers, colours and places.");
        return Refused;
    }

    private static string Nothing(ScriptType type)
    {
        return ShaderMath.NameOf(type) == null ? "0" : ShaderMath.Literal(type.Nothing);
    }

    private void Refuse(CheckedBox box)
    {
        var name = box.Method!.GetCustomAttributes(typeof(ScriptBoxAttribute), false) is [ScriptBoxAttribute mark, ..] ? mark.Name : box.Method.Name;
        Say(box.Label, $"The box \"{name}\" is made in C#, and a graphics card can only run the language itself.", "script-boxes says which boxes are made in C#. Build it from operations, or let a function do it.");
    }
}
