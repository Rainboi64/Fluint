//
// BodyCompiler.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Engine;

/// <summary>Writes the code of one function of a script.</summary>
/// <remarks>
///     <para>
///         <b>White wires.</b> Every box that acts becomes a piece of code with a label, and white wires become jumps. The inside
///         of a loop is written like a function of its own: whatever ends there goes on with the next round.
///     </para>
///     <para>
///         <b>Coloured wires.</b> Boxes that only calculate are written in front of the box that needs them, each once.
///     </para>
/// </remarks>
internal sealed class BodyCompiler
{
    // Deeper than this, a calculation is cut into several, because .NET goes through it by calling itself.
    private const int Deepest = 24;

    private readonly ImmutableArray<CheckedBox> _boxes;
    private readonly Dictionary<(int Box, int Output), ParameterExpression> _given = [];
    private readonly Dictionary<object, ParameterExpression> _held = [];
    private readonly List<Expression> _hold = [];
    private readonly ScriptCode _code;
    private readonly ParameterExpression[] _results;
    private readonly LabelTarget _return = Expression.Label("return");
    private readonly ParameterExpression _run = Expression.Parameter(typeof(IStrongBox[]), "run");

    private BodyCompiler(ScriptCode code, CheckedFunction function)
    {
        (_code, _boxes) = (code, function.Body.Boxes);
        _results = [.. function.Gives.Select(output => Expression.Variable(output.Type.Clr, output.Name))];
    }

    /// <returns>It takes the variables of the run and then what the function takes.</returns>
    public static Delegate Compile(ScriptCode code, CheckedFunction function)
    {
        return new BodyCompiler(code, function).Compile(function);
    }

    private Delegate Compile(CheckedFunction function)
    {
        var inputs = function.Takes.Select(output => Expression.Parameter(output.Type.Clr, output.Name)).ToArray();
        for (var i = 0; i < inputs.Length; i++)
        {
            _given.Add((0, i), inputs[i]);
        }

        var statements = new List<Expression>();
        var places = FindGiven();
        if (function.OnlyCalculates)
        {
            statements.Add(Act(function.Result, _return, _ => Expression.Empty()));
        }
        else
        {
            statements.AddRange(_results.Select((result, i) => Expression.Assign(result, Constant(function.Gives[i].Type.Nothing))));
            statements.AddRange(places.Select(place => Expression.Assign(place.Variable, Constant(place.Type.Nothing))));
            statements.Add(From(_boxes[0].Then[0].Box, _return));
        }

        statements.Add(Expression.Label(_return));
        statements.Add(_results.Length switch
        {
            0 => Expression.Empty(),
            1 => _results[0],
            _ => Expression.New(TupleOf(function).GetConstructor([.. _results.Select(result => result.Type)])!, _results)
        });
        var body = Expression.Block([.. _held.Values, .. _results, .. places.Select(place => place.Variable)], [.. _hold, .. statements]);
        return Expression.Lambda(TypeOf(function), body, function.Name, [_run, .. inputs]).Compile();
    }

    private static Type TupleOf(CheckedFunction function)
    {
        var types = function.Gives.Select(output => output.Type.Clr).ToArray();
        return types.Length switch
        {
            0 => typeof(void),
            1 => types[0],
            2 => typeof(ValueTuple<,>).MakeGenericType(types),
            3 => typeof(ValueTuple<,,>).MakeGenericType(types),
            4 => typeof(ValueTuple<,,,>).MakeGenericType(types),
            5 => typeof(ValueTuple<,,,,>).MakeGenericType(types),
            6 => typeof(ValueTuple<,,,,,>).MakeGenericType(types),
            _ => typeof(ValueTuple<,,,,,,>).MakeGenericType(types)
        };
    }

    private static Type TypeOf(CheckedFunction function)
    {
        return Expression.GetDelegateType([typeof(IStrongBox[]), .. function.Takes.Select(output => output.Type.Clr), TupleOf(function)]);
    }

    /// <summary>Gives what boxes that act give a place, as far as anybody uses it.</summary>
    private List<(ParameterExpression Variable, ScriptType Type)> FindGiven()
    {
        var places = new List<(ParameterExpression, ScriptType)>();
        foreach (var wire in _boxes.SelectMany(box => box.Inputs).Select(input => WireOf(input.Value)).OfType<CheckedValue.Wire>())
        {
            var box = _boxes[wire.Box];
            if (box.OnlyCalculates || _given.ContainsKey((wire.Box, wire.Output)))
            {
                continue;
            }

            var output = box.Outputs[wire.Output];
            var place = Expression.Variable(output.Type.Clr, $"{box.Name}.{output.Name}");
            _given.Add((wire.Box, wire.Output), place);
            places.Add((place, output.Type));
        }

        return places;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Order
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Everything from this box on. It ends by jumping to the end.</summary>
    private Expression From(int start, LabelTarget end)
    {
        if (start < 0)
        {
            return Expression.Goto(end);
        }

        RuntimeHelpers.EnsureSufficientExecutionStack();
        var order = OrderFrom(start);
        var labels = order.ToDictionary(box => box, box => Expression.Label(_boxes[box].Name));
        return Expression.Block(typeof(void), order.SelectMany(index => new Expression[] { Expression.Label(labels[index]), Act(index, end, box => Expression.Goto(box < 0 ? end : labels[box])) }));
    }

    /// <summary>The boxes that come after this one, without what is inside of loops, so that every box comes before those it leads to.</summary>
    private List<int> OrderFrom(int start)
    {
        var order = new List<int>();
        var seen = new HashSet<int> { start };
        var way = new Stack<(int Box, int Next)>([(start, 0)]);
        while (way.TryPop(out var at))
        {
            var box = _boxes[at.Box];
            if (at.Next == box.Then.Length)
            {
                order.Add(at.Box);
                continue;
            }

            way.Push((at.Box, at.Next + 1));
            var next = box.Then[at.Next].Box;
            if (next >= 0 && !(box.Operation == ScriptOperation.Repeat && box.Kind == CheckedKind.Operation && at.Next == 0) && seen.Add(next))
            {
                way.Push((next, 0));
            }
        }

        order.Reverse();
        return order;
    }

    /// <summary>One box that acts, or the end of a function, with all that it needs in front of it.</summary>
    private Expression Act(int index, LabelTarget end, Func<int, Expression> to)
    {
        var box = _boxes[index];
        var code = new Code();
        var inputs = Evaluate(box, code);
        switch (box.Kind)
        {
            case CheckedKind.Operation when box.Operation == ScriptOperation.If:
                code.Statements.Add(Expression.IfThenElse(inputs[0], to(box.Then[0].Box), to(box.Then[1].Box)));
                break;
            case CheckedKind.Operation when box.Operation == ScriptOperation.Repeat:
                Repeat(index, box, inputs[0], code);
                code.Statements.Add(to(box.Then[1].Box));
                break;
            case CheckedKind.Return:
                code.Statements.AddRange(inputs.Select((value, i) => Expression.Assign(_results[i], value)));
                code.Statements.Add(Expression.Goto(_return));
                break;
            case CheckedKind.Set or CheckedKind.Increase:
                var place = Variable(box.Variable);
                code.Statements.Add(Expression.Assign(place, box.Kind == CheckedKind.Set ? inputs[0] : Sum(place, inputs[0])));
                code.Statements.Add(to(box.Then[0].Box));
                break;
            case CheckedKind.Call:
                Keep(index, box, Call(box, inputs), code);
                code.Statements.Add(to(box.Then[0].Box));
                break;
            default:
                throw new InvalidOperationException($"{box.Label} cannot have a white wire.");
        }

        return Expression.Block(typeof(void), code.Variables, code.Statements);
    }

    /// <summary>Puts what a box has given where others find it.</summary>
    private void Keep(int index, CheckedBox box, Expression call, Code code)
    {
        var used = Enumerable.Range(0, box.Outputs.Length).Where(output => _given.ContainsKey((index, output))).ToList();
        if (used.Count == 0)
        {
            code.Statements.Add(call);
            return;
        }

        var result = code.Variable(call.Type);
        code.Statements.Add(Expression.Assign(result, call));
        code.Statements.AddRange(used.Select(output => Expression.Assign(_given[(index, output)], Part(result, output, box.Outputs.Length))));
    }

    private void Repeat(int index, CheckedBox box, Expression times, Code code)
    {
        var (round, count) = (code.Variable(typeof(int)), code.Variable(typeof(int)));
        var (head, next, done) = (Expression.Label("round"), Expression.Label("next"), Expression.Label("done"));
        code.Statements.AddRange(
        [
            Expression.Assign(count, times),
            Expression.Assign(round, Expression.Constant(0)),
            Expression.Label(head),
            Expression.IfThen(Expression.GreaterThanOrEqual(round, count), Expression.Goto(done)),
            Expression.PreIncrementAssign(round),
            _given.TryGetValue((index, 0), out var place) ? Expression.Assign(place, round) : Expression.Empty(),
            From(box.Then[0].Box, next),
            Expression.Label(next),
            Expression.Goto(head),
            Expression.Label(done)
        ]);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Values
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Works out the inputs of a box, with everything behind them that only calculates.</summary>
    private Expression[] Evaluate(CheckedBox root, Code code)
    {
        // Boxes that calculate come after those they need, so nothing here has to call itself: from the back, everybody who needs
        // something is known before it, and from the front, everything that is needed is.
        var needed = new SortedDictionary<int, Calculation>();
        var open = new SortedSet<int>();
        Need(root);
        while (open.Count > 0)
        {
            var index = open.Max;
            open.Remove(index);
            Need(_boxes[index]);
        }

        foreach (var (index, calculation) in needed)
        {
            var box = _boxes[index];
            calculation.Depth = 1 + SourcesOf(box).Select(source => needed[source].Depth).DefaultIfEmpty().Max();
            calculation.Value = Calculate(box, [.. box.Inputs.Select(input => Read(input, needed))]);
            if (calculation.Value is not (ParameterExpression or ConstantExpression) && (calculation.Uses > 1 || box.Outputs.Length > 1 || calculation.Depth >= Deepest))
            {
                var result = code.Variable(calculation.Value.Type);
                code.Statements.Add(Expression.Assign(result, calculation.Value));
                (calculation.Value, calculation.Depth) = (result, 0);
            }
        }

        return [.. root.Inputs.Select(input => Read(input, needed))];

        void Need(CheckedBox box)
        {
            foreach (var source in SourcesOf(box))
            {
                if (!needed.TryGetValue(source, out var calculation))
                {
                    needed.Add(source, calculation = new Calculation());
                    open.Add(source);
                }

                calculation.Uses++;
            }
        }

        IEnumerable<int> SourcesOf(CheckedBox box)
        {
            return box.Inputs.Select(input => WireOf(input.Value)).OfType<CheckedValue.Wire>().Select(wire => wire.Box).Where(source => _boxes[source].OnlyCalculates);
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

    private Expression Read(CheckedInput input, IReadOnlyDictionary<int, Calculation> needed)
    {
        var value = Read(input.Value, needed);
        if (input.Value is CheckedValue.Typed || (input.Min ?? input.Max) == null || !input.Value.Type.IsNumber)
        {
            return value;
        }

        return value.Type == typeof(double)
            ? Static(nameof(ScriptMath.Within), value, Expression.Constant(input.Min ?? double.NegativeInfinity), Expression.Constant(input.Max ?? double.PositiveInfinity))
            : Static(nameof(ScriptMath.Within), value, Expression.Constant((int)Math.Ceiling(input.Min ?? int.MinValue)), Expression.Constant((int)Math.Floor(input.Max ?? int.MaxValue)));
    }

    private Expression Read(CheckedValue value, IReadOnlyDictionary<int, Calculation> needed)
    {
        return value switch
        {
            CheckedValue.Typed typed => Constant(typed.Value),
            CheckedValue.Converted converted when converted.Type == ScriptTypes.Whole => Static(nameof(ScriptMath.ToWhole), Read(converted.From, needed)),
            CheckedValue.Converted converted => Expression.Convert(Read(converted.From, needed), typeof(double)),
            CheckedValue.Wire wire when _boxes[wire.Box] is { OnlyCalculates: true } box => Part(needed[wire.Box].Value!, wire.Output, box.Outputs.Length),
            CheckedValue.Wire wire => _given[(wire.Box, wire.Output)],
            _ => throw new InvalidOperationException($"{value} is no value.")
        };
    }

    /// <summary>One of several things that a box has given.</summary>
    private static Expression Part(Expression result, int output, int count)
    {
        return count == 1 ? result : Expression.Field(result, $"Item{output + 1}");
    }

    private Expression Calculate(CheckedBox box, Expression[] inputs)
    {
        return box.Kind switch
        {
            CheckedKind.Operation => Operate(box, inputs),
            CheckedKind.Call => Call(box, inputs),
            CheckedKind.Get => Variable(box.Variable),
            _ => throw new InvalidOperationException($"{box.Label} does not only calculate.")
        };
    }

    private Expression Operate(CheckedBox box, Expression[] inputs)
    {
        var a = inputs.Length > 0 ? inputs[0] : null!;
        var b = inputs.Length > 1 ? inputs[1] : null!;
        return box.Operation switch
        {
            ScriptOperation.Plus => Expression.Add(a, b),
            ScriptOperation.Minus => Expression.Subtract(a, b),
            ScriptOperation.Times => Expression.Multiply(a, b),
            ScriptOperation.DividedBy => Static(nameof(ScriptMath.Divide), inputs),
            ScriptOperation.Remainder => Static(nameof(ScriptMath.Remainder), inputs),
            ScriptOperation.Power => Static(nameof(ScriptMath.Power), inputs),
            ScriptOperation.SmallerOf => Expression.Call(typeof(Math), nameof(Math.Min), null, inputs),
            ScriptOperation.LargerOf => Expression.Call(typeof(Math), nameof(Math.Max), null, inputs),
            ScriptOperation.Limit => Static(nameof(ScriptMath.Within), inputs),
            ScriptOperation.Absolute => Expression.Call(typeof(Math), nameof(Math.Abs), null, inputs),
            ScriptOperation.Round => Static(nameof(ScriptMath.Round), inputs),
            ScriptOperation.RoundDown => Expression.Call(typeof(Math), nameof(Math.Floor), null, inputs),
            ScriptOperation.RoundUp => Expression.Call(typeof(Math), nameof(Math.Ceiling), null, inputs),
            ScriptOperation.SquareRoot => Static(nameof(ScriptMath.SquareRoot), inputs),
            ScriptOperation.Sine => Static(nameof(ScriptMath.Sine), inputs),
            ScriptOperation.Cosine => Static(nameof(ScriptMath.Cosine), inputs),
            ScriptOperation.Equal => Expression.Equal(a, b),
            ScriptOperation.NotEqual => Expression.NotEqual(a, b),
            ScriptOperation.MoreThan => Expression.GreaterThan(a, b),
            ScriptOperation.LessThan => Expression.LessThan(a, b),
            ScriptOperation.AtLeast => Expression.GreaterThanOrEqual(a, b),
            ScriptOperation.AtMost => Expression.LessThanOrEqual(a, b),
            ScriptOperation.AllOf => inputs.Length == 0 ? Expression.Constant(true) : inputs.Aggregate(Expression.AndAlso),
            ScriptOperation.AnyOf => inputs.Length == 0 ? Expression.Constant(false) : inputs.Aggregate(Expression.OrElse),
            ScriptOperation.Not => Expression.Not(a),
            ScriptOperation.Choose => Expression.Condition(a, b, inputs[2]),
            ScriptOperation.Mix => Static(nameof(ScriptMath.Mix), inputs),
            ScriptOperation.Noise => Static(nameof(ScriptMath.Noise), inputs),
            ScriptOperation.Color => Static(nameof(ScriptMath.Color), inputs),
            ScriptOperation.Place => Static(nameof(ScriptMath.Place), inputs),
            ScriptOperation.PartsOfColor or ScriptOperation.PartsOfPlace => Static(nameof(ScriptMath.Parts), inputs),
            ScriptOperation.Distance => Static(nameof(ScriptMath.Distance), inputs),
            ScriptOperation.Image => Static(nameof(ScriptMath.Image), [Image(box), .. inputs[1..]]),
            _ => throw new InvalidOperationException($"{box.Operation} does not only calculate.")
        };
    }

    private ParameterExpression Image(CheckedBox box)
    {
        var path = (string)((CheckedValue.Typed)box.Inputs[0].Value).Value;
        return Hold(("image", path), Expression.Constant(_code.ImageOf(path), typeof(ImagePixels)));
    }

    private Expression Call(CheckedBox box, Expression[] inputs)
    {
        var function = _code.FunctionFor(box.Function);
        return Expression.Invoke(Hold(function, Expression.Constant(function, function.GetType())), [_run, .. inputs]);
    }

    private Expression Variable(int index)
    {
        var variable = _code.Script.Variables[index];
        if (variable.Per == ScriptPer.Script)
        {
            return Constant(_code.Values[index]); // Nobody can change it.
        }

        var type = typeof(StrongBox<>).MakeGenericType(variable.Type.Clr);
        return Expression.Field(Hold(("run", index), Expression.Convert(Expression.ArrayIndex(_run, Expression.Constant(index)), type)), nameof(StrongBox<>.Value));
    }

    private static Expression Sum(Expression a, Expression b)
    {
        return a.Type == typeof(int) ? Static(nameof(ScriptMath.ToWhole), Expression.Add(Expression.Convert(a, typeof(double)), Expression.Convert(b, typeof(double)))) : Expression.Add(a, b);
    }

    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Something that stays the same in the whole function, and so is only looked up once at its beginning.</summary>
    private ParameterExpression Hold(object key, Expression value)
    {
        if (!_held.TryGetValue(key, out var variable))
        {
            _held.Add(key, variable = Expression.Variable(value.Type));
            _hold.Add(Expression.Assign(variable, value));
        }

        return variable;
    }

    private Expression Constant(object value)
    {
        return value is bool or int or double or string ? Expression.Constant(value) : Hold(value, Expression.Constant(value));
    }

    private static MethodCallExpression Static(string method, params Expression[] arguments)
    {
        return Expression.Call(typeof(ScriptMath).GetMethod(method, BindingFlags.Public | BindingFlags.Static, [.. arguments.Select(argument => argument.Type)])!, arguments);
    }

    /// <summary>What belongs to one box that calculates, while the inputs of another one are worked out.</summary>
    private sealed class Calculation
    {
        public int Depth;
        public int Uses;
        public Expression? Value;
    }

    /// <summary>The code of one box that acts.</summary>
    private sealed class Code
    {
        public List<ParameterExpression> Variables
        {
            get;
        } = [];

        public List<Expression> Statements
        {
            get;
        } = [];

        public ParameterExpression Variable(Type type)
        {
            var variable = Expression.Variable(type);
            Variables.Add(variable);
            return variable;
        }
    }
}
