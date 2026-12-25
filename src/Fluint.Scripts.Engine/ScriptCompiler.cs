//
// ScriptCompiler.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Engine;

/// <summary>Makes machine code of a checked script. Everything it needs to know is in <see cref="CheckedScript" />.</summary>
/// <remarks>
///     <para>
///         Every event becomes one method with the loop over all cells in it, and every function becomes one for each way it is
///         used. <see cref="BodyCompiler" /> writes them, and .NET turns them into code as it does with C#.
///     </para>
///     <para>What a box in C# is, and what an operation does, is not decided here but in the contract.</para>
/// </remarks>
internal sealed class ScriptCompiler
{
    // Boxes can be written into the code more than once. A script in which that gets out of hand could otherwise fill the memory.
    private const long MostCode = 60_000;

    private readonly Dictionary<FunctionUse, int> _functions = [];
    private readonly Dictionary<string, int> _labels = new(StringComparer.Ordinal) { [""] = 0 };
    private readonly bool[] _names;
    private readonly HashSet<int> _shared;
    private readonly List<CheckedValue.AllCells> _views = [];
    private readonly HashSet<int>[] _writes;
    private long _code;

    private ScriptCompiler(CheckedScript script, bool tells)
    {
        (Script, Tells) = (script, tells);
        var functions = script.Functions;
        _names = [.. functions.Select(function => function.Body.Boxes.Any(MakesNames))];
        _writes = [.. functions.Select(function => OwnWrites(function.Body))];
        for (var isNew = true; isNew;)
        {
            isNew = false;
            for (var i = 0; i < functions.Length; i++)
            {
                foreach (var other in functions[i].Body.Boxes.Where(box => box.Kind == CheckedKind.Call).Select(box => box.Function))
                {
                    var before = _writes[i].Count;
                    _writes[i].UnionWith(_writes[other]);
                    isNew |= _writes[i].Count > before || (_names[other] && !_names[i]);
                    _names[i] |= _names[other];
                }
            }
        }

        _shared = [.. functions.SelectMany(function => function.Body.Boxes).Where(box => box.Variable >= 0 && script.Variables[box.Variable].Per == ScriptPer.Run).Select(box => box.Variable)];
    }

    public CheckedScript Script
    {
        get;
    }

    /// <summary>Whether the code writes down what it does, for somebody who looks at it. It is slower, and does the same.</summary>
    public bool Tells
    {
        get;
    }

    /// <param name="script">What to make code of.</param>
    /// <param name="tells">See <see cref="Tells" />.</param>
    /// <exception cref="ScriptException">It would become too much code.</exception>
    public static ScriptProgram Compile(CheckedScript script, bool tells = false)
    {
        var compiler = new ScriptCompiler(script, tells);
        var events = script.Events.Select(compiler.Compile).ToList();
        if (script.Surface >= 0)
        {
            compiler.FunctionFor(new FunctionUse(script.Surface, ScriptEach.Once, false)); // The first one, because there are no events.
        }

        var functions = new List<Delegate>();
        while (functions.Count < compiler._functions.Count)
        {
            var use = compiler._functions.First(pair => pair.Value == functions.Count).Key;
            functions.Add(BodyCompiler.Compile(compiler, use));
        }

        return new ScriptProgram(script, events, [.. functions], compiler._views, [.. compiler._labels.OrderBy(pair => pair.Value).Select(pair => pair.Key)]);
    }

    /// <summary>Whether a variable that every run has for itself is used in a function, so that it cannot be in the code of one event alone.</summary>
    public bool IsShared(int variable)
    {
        return _shared.Contains(variable);
    }

    public IEnumerable<int> Shared => _shared.Order();

    /// <summary>Whether something that is made in a function gets its name from where it was called.</summary>
    public bool NeedsName(int function)
    {
        return _names[function];
    }

    /// <summary>The number of a function in the finished program.</summary>
    public int FunctionFor(FunctionUse use)
    {
        if (!_functions.TryGetValue(use, out var index))
        {
            _functions.Add(use, index = _functions.Count);
        }

        return index;
    }

    public int LabelFor(string label)
    {
        if (!_labels.TryGetValue(label, out var index))
        {
            _labels.Add(label, index = _labels.Count);
        }

        return index;
    }

    public int ViewFor(CheckedValue.AllCells cells)
    {
        var index = _views.IndexOf(cells);
        if (index < 0)
        {
            index = _views.Count;
            _views.Add(cells);
        }

        return index;
    }

    /// <summary>Counts how much code there is.</summary>
    public void Count(CheckedBox box, long size)
    {
        if ((_code += size) > MostCode)
        {
            throw new ScriptException(box.Label, "The script leads to too much code.", "Several ways lead to the same boxes again and again. Put those into a function, or keep a value in a variable.");
        }
    }

    public static bool MakesNames(CheckedBox box)
    {
        return box.Kind == CheckedKind.Method && box.Method!.GetParameters().Any(parameter => parameter.ParameterType == typeof(PieceName));
    }

    private EventCode Compile(CheckedEvent one)
    {
        var writes = new HashSet<int>();
        if (one.Each == ScriptEach.Cell)
        {
            writes.UnionWith(OwnWrites(one.Body));
            foreach (var call in one.Body.Boxes.Where(box => box.Kind == CheckedKind.Call))
            {
                writes.UnionWith(_writes[call.Function]);
            }
        }

        return new EventCode(one, BodyCompiler.Compile(this, one), BodyCompiler.CompileNext(this, one), [.. writes.Order()]);
    }

    /// <summary>The variables of the own cell that are set.</summary>
    private static HashSet<int> OwnWrites(CheckedBody body)
    {
        return [.. body.Boxes.Where(box => box.Kind is CheckedKind.Set or CheckedKind.Increase && box.Inputs.Length > 1 && IsOwnCell(body, box.Inputs[1].Value)).Select(box => box.Variable)];
    }

    /// <summary>Whether this is surely the cell that the event runs for.</summary>
    public static bool IsOwnCell(CheckedBody body, CheckedValue value)
    {
        return value.Type == ScriptTypes.Cell && (value is CheckedValue.Own || (value is CheckedValue.Wire wire && body.Boxes[wire.Box].Kind == CheckedKind.Event));
    }
}

/// <summary>A function for one kind of events: what may be changed at once and what only at the end is another code.</summary>
/// <param name="Function">In <see cref="CheckedScript.Functions" />.</param>
/// <param name="Each">For what the event runs.</param>
/// <param name="Grows">Whether it grows a living thing, whose pieces need names.</param>
internal readonly record struct FunctionUse(int Function, ScriptEach Each, bool Grows);
