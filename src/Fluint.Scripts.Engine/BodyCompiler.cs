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
using Fluint.Layer.Levels;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Engine;

/// <summary>Writes the code of one event or one function.</summary>
/// <remarks>
///     <para>
///         <b>White wires.</b> Every box that acts becomes a piece of code with a label, and white wires become jumps. The inside
///         of a loop is written like a script of its own: whatever ends there goes on with the next round.
///     </para>
///     <para>
///         <b>Coloured wires.</b> Boxes that only calculate are written where their result is needed. Within one box that acts,
///         every one of them is worked out at most once.
///     </para>
/// </remarks>
internal sealed class BodyCompiler
{
    // Deeper than this, a calculation is cut into several, because .NET goes through it by calling itself.
    private const int Deepest = 24;

    private readonly CheckedBody _body;
    private readonly ScriptCompiler _compiler;
    private readonly ScriptEach _each;
    private readonly bool _grows;
    private readonly Dictionary<object, ParameterExpression> _held = [];
    private readonly List<Expression> _hold = [];
    private readonly ParameterExpression _frame = Expression.Parameter(typeof(ScriptFrame), "frame");
    private readonly Dictionary<(int Box, int Output), Expression> _given = [];
    private readonly Expression _name;
    private readonly ParameterExpression _own = Expression.Parameter(typeof(int), "own");
    private readonly List<(ParameterExpression Variable, Expression Value)> _perRun = [];
    private readonly Dictionary<int, ParameterExpression> _runs = [];
    private readonly LabelTarget _return = Expression.Label("return");
    private readonly ParameterExpression[] _results;
    private int _firstMade = -1;

    private BodyCompiler(ScriptCompiler compiler, CheckedBody body, ScriptEach each, bool grows, Expression name, ImmutableArray<CheckedOutput> gives)
    {
        (_compiler, _body, _each, _grows, _name) = (compiler, body, each, grows, name);
        _results = [.. gives.Select(output => Expression.Variable(output.Type.Clr, output.Name))];
    }

    private ImmutableArray<CheckedVariable> Variables => _compiler.Script.Variables;

    // ---------------------------------------------------------------------------------------------------------
    // Whole methods
    // ---------------------------------------------------------------------------------------------------------

    public static Action<ScriptFrame, int, int> Compile(ScriptCompiler compiler, CheckedEvent one)
    {
        return new BodyCompiler(compiler, one.Body, one.Each, one.Grows.Length > 0, Expression.Default(typeof(PieceName)), []).CompileEvent(one);
    }

    /// <summary>Gives when an event is next. For one that does not wait for a time: 1 when it happens now, and 0 when not.</summary>
    public static Func<ScriptFrame, ScriptClock, double> CompileNext(ScriptCompiler compiler, CheckedEvent one)
    {
        return new BodyCompiler(compiler, one.Body, ScriptEach.Once, false, Expression.Default(typeof(PieceName)), []).CompileWhen(one);
    }

    public static Delegate Compile(ScriptCompiler compiler, FunctionUse use)
    {
        var function = compiler.Script.Functions[use.Function];
        var name = Expression.Parameter(typeof(PieceName), "name");
        return new BodyCompiler(compiler, function.Body, use.Each, use.Grows, name, function.Gives).CompileFunction(function, name);
    }

    private Action<ScriptFrame, int, int> CompileEvent(CheckedEvent one)
    {
        var from = Expression.Parameter(typeof(int), "from");
        var to = Expression.Parameter(typeof(int), "to");
        var index = Expression.Variable(typeof(int), "index");
        var region = new Region(Expression.Variable(typeof(ulong), "chance"), []);
        FindGiven(one);
        var work = Begin(region, one.Way);
        var needsFrame = _compiler.Tells || _body.Boxes.Any(box => box.Kind is CheckedKind.Method or CheckedKind.Call or CheckedKind.Set or CheckedKind.Increase || IsLoop(box));
        var (head, next, end) = (Expression.Label("head"), region.End, Expression.Label("end"));
        var ids = one.Each == ScriptEach.Block ? Hold("ids", Expression.Field(_frame, nameof(ScriptFrame.Ids))) : null;
        var label = Expression.Constant(_compiler.LabelFor(one.Name));
        var run = new List<Expression>
        {
            Expression.Label(head),
            Expression.IfThen(Expression.GreaterThanOrEqual(index, to), Expression.Goto(end)),
            Expression.Assign(_own, one.Each switch
            {
                ScriptEach.Once => Expression.Constant(-1),
                ScriptEach.Block => Expression.ArrayIndex(ids!, index),
                _ => index
            })
        };
        if (needsFrame || one.Gives != null || one.Way != null)
        {
            run.Add(Expression.Assign(Expression.Field(_frame, nameof(ScriptFrame.Box)), label));
            run.Add(Call(_frame, nameof(ScriptFrame.Begin), _own));
        }

        if (region.IsKeyUsed)
        {
            run.Add(Expression.Assign(region.Key, Mix(Hold("seed", Expression.Field(_frame, nameof(ScriptFrame.Seed))), Expression.Convert(_own, typeof(ulong)))));
        }

        run.AddRange(_compiler.Shared.Select(variable => Expression.Assign(SlotValue(variable), Constant(Variables[variable].Default))));
        run.AddRange(_perRun.Select(pair => Expression.Assign(pair.Variable, pair.Value)));
        run.Add(work);
        run.Add(Expression.Label(next));
        run.Add(Expression.PreIncrementAssign(index));
        run.Add(Expression.Goto(head));
        run.Add(Expression.Label(end));
        var body = Expression.Block(typeof(void), [index, _own, region.Key, .. _held.Values, .. _perRun.Select(pair => pair.Variable)], [.. _hold, Expression.Assign(index, from), .. run]);
        return Expression.Lambda<Action<ScriptFrame, int, int>>(body, one.Name, [_frame, from, to]).Compile();
    }

    private Func<ScriptFrame, ScriptClock, double> CompileWhen(CheckedEvent one)
    {
        var clock = Expression.Parameter(typeof(ScriptClock), "clock");
        var region = new Region(Expression.Variable(typeof(ulong), "chance"), []);
        var entry = _body.Boxes[0];
        var code = new Code();
        var inputs = Evaluate(entry, one.Needs, region, code);
        var next = 0;
        var arguments = one.Next.GetParameters().Select(parameter => (Expression)(parameter.ParameterType == typeof(ScriptClock) ? clock
            : parameter.ParameterType == typeof(IScript) ? _frame
            : parameter.ParameterType == typeof(ScriptSignal) ? Expression.Field(_frame, nameof(ScriptFrame.News))
            : BoxMethod.IsInput(parameter) ? inputs[next++] : throw new ScriptException(entry.Label, "The event asks for something that it cannot have before it happens.", "This is a mistake in its module.")));
        var time = Expression.Call(one.Next, arguments);
        Expression result = time.Type == typeof(bool) ? Expression.Condition(time, Expression.Constant(1.0), Expression.Constant(0.0))
            : time.Type == typeof(double) ? time : Expression.Call(time, nameof(Nullable<double>.GetValueOrDefault), null, Expression.Constant(double.NaN));
        var body = Expression.Block([_own, region.Key, .. _held.Values, .. code.Variables],
            [Expression.Assign(_own, Expression.Constant(-1)), Expression.Assign(region.Key, Expression.Field(_frame, nameof(ScriptFrame.Seed))), .. _hold, .. code.Statements, NoteBox(entry), result]);
        return Expression.Lambda<Func<ScriptFrame, ScriptClock, double>>(body, one.Name, [_frame, clock]).Compile();
    }

    private Delegate CompileFunction(CheckedFunction function, ParameterExpression name)
    {
        var path = Expression.Parameter(typeof(ulong), "chance");
        var region = new Region(path, []);
        var inputs = function.Takes.Select(output => Expression.Parameter(output.Type.Clr, output.Name)).ToArray();
        for (var i = 0; i < inputs.Length; i++)
        {
            _given.Add((0, i), inputs[i]);
        }

        var made = _body.Boxes.Select((box, index) => (box, index)).Where(pair => ScriptCompiler.MakesNames(pair.box)).Select(pair => pair.index).ToList();
        _firstMade = made.Count == 0 ? -1 : made[0];
        FindGiven(null);
        var statements = new List<Expression>();
        if (function.OnlyCalculates)
        {
            var code = new Code();
            var values = Evaluate(_body.Boxes[function.Result], _body.Boxes[function.Result].Inputs, region, code);
            statements.Add(Expression.Block(typeof(void), code.Variables, [.. code.Statements, .. values.Select((value, i) => Expression.Assign(_results[i], value))]));
        }
        else
        {
            var work = Begin(region);
            statements.AddRange(_results.Select((result, i) => Expression.Assign(result, Constant(function.Gives[i].Type.Nothing))));
            statements.AddRange(_perRun.Select(pair => Expression.Assign(pair.Variable, pair.Value)));
            statements.Add(work);
            statements.Add(Expression.Label(region.End));
            statements.Add(Expression.Label(_return));
        }

        statements.Add(_results.Length switch
        {
            0 => Expression.Empty(),
            1 => _results[0],
            _ => Expression.New(TupleOf(function).GetConstructor([.. _results.Select(result => result.Type)])!, _results)
        });
        var type = TypeOf(function);
        var body = Expression.Block([.. _held.Values, .. _results, .. _perRun.Select(pair => pair.Variable)], [.. _hold, .. statements]);
        return Expression.Lambda(type, body, function.Name, [_frame, _own, path, name, .. inputs]).Compile();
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
        return Expression.GetDelegateType([typeof(ScriptFrame), typeof(int), typeof(ulong), typeof(PieceName), .. function.Takes.Select(output => output.Type.Clr), TupleOf(function)]);
    }

    /// <summary>Gives what boxes that act give a place, as far as anybody uses it.</summary>
    private void FindGiven(CheckedEvent? one)
    {
        ParameterExpression? gives = null;
        foreach (var wire in _body.Boxes.SelectMany(box => box.Inputs).Select(input => WireOf(input.Value)).OfType<CheckedValue.Wire>())
        {
            var box = _body.Boxes[wire.Box];
            if (box.OnlyCalculates || _given.ContainsKey((wire.Box, wire.Output)))
            {
                continue;
            }

            if (box.Kind != CheckedKind.Event)
            {
                var output = box.Outputs[wire.Output];
                var place = Expression.Variable(output.Type.Clr, $"{box.Name}.{output.Name}");
                _given.Add((wire.Box, wire.Output), place);
                _perRun.Add((place, Constant(output.Type.Nothing)));
            }
            else if (one!.Gives == null)
            {
                _given.Add((wire.Box, wire.Output), OwnAs(wire.Type));
            }
            else
            {
                if (gives == null)
                {
                    gives = Expression.Variable(one.Gives.ReturnType, "gives");
                    _perRun.Add((gives, Expression.Call(one.Gives, one.Gives.GetParameters().Select(_ => (Expression)_frame))));
                }

                _given.Add((wire.Box, wire.Output), Part(gives, wire.Output, box.Outputs.Length, wire.Type));
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Order
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Everything that comes after the beginning of an event or a function.</summary>
    /// <param name="region">Where it is.</param>
    /// <param name="way">For one that can go several ways: what says which one.</param>
    private Expression Begin(Region region, MethodInfo? way = null)
    {
        var (entry, given) = (_body.Boxes[0], _given.Where(pair => pair.Key.Box == 0).OrderBy(pair => pair.Key.Output));
        var work = way == null ? From(entry.Then[0].Box, region) : From([.. entry.Then.Select(step => step.Box)], region, to => Expression.Block(typeof(void),
        [
            .. entry.Then.Select((step, index) => Expression.IfThen(Expression.Equal(Expression.Call(way, _frame), Expression.Constant(index)), Expression.Block(typeof(void), Went(entry, step), to(step.Box)))),
            Expression.Goto(region.End)
        ]));
        return !_compiler.Tells ? work
            : Expression.Block(typeof(void), [.. given.Select(pair => Gave(entry, pair.Key.Output, pair.Value)), way == null ? Went(entry, entry.Then[0]) : Expression.Empty(), work]);
    }

    /// <summary>Everything from this box on. It ends by jumping to the end of the region.</summary>
    private Expression From(int start, Region region)
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        return start < 0 ? Expression.Goto(region.End) : From([start], region, null);
    }

    /// <summary>The same for several beginnings. What several of them lead to is there once.</summary>
    /// <param name="starts">Where it can begin. -1 for the end of the region.</param>
    /// <param name="region">Where it is.</param>
    /// <param name="choose">Makes what comes first, which goes to one of them. Null to begin with the only one.</param>
    private Expression From(IReadOnlyList<int> starts, Region region, Func<Func<int, Expression>, Expression>? choose)
    {
        var order = OrderFrom(starts);
        var labels = order.ToDictionary(box => box, box => Expression.Label(_body.Boxes[box].Name));
        var code = new List<Expression>();
        if (choose != null)
        {
            code.Add(choose(box => Expression.Goto(box < 0 ? region.End : labels[box])));
        }

        foreach (var index in order)
        {
            var box = _body.Boxes[index];
            _compiler.Count(box, 1);
            code.Add(Expression.Label(labels[index]));
            code.Add(Act(index, box, region, step => Expression.Block(typeof(void), Went(box, step), Expression.Goto(step.Box < 0 ? region.End : labels[step.Box]))));
        }

        return Expression.Block(typeof(void), code);
    }

    /// <summary>The boxes that come after this one, without what is inside of loops, so that every box comes before those it leads to.</summary>
    private List<int> OrderFrom(IReadOnlyList<int> starts)
    {
        var order = new List<int>();
        var seen = new HashSet<int>();
        foreach (var start in starts)
        {
            if (start >= 0 && seen.Add(start))
            {
                Follow(start, seen, order);
            }
        }

        order.Reverse();
        return order;
    }

    private void Follow(int start, HashSet<int> seen, List<int> order)
    {
        var way = new Stack<(int Box, int Next)>([(start, 0)]);
        while (way.TryPop(out var at))
        {
            var box = _body.Boxes[at.Box];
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
    }

    private static bool IsLoop(CheckedBox box)
    {
        return box is { Kind: CheckedKind.Operation, Operation: ScriptOperation.Repeat or ScriptOperation.RepeatWhile or ScriptOperation.ForEach };
    }

    private Expression Act(int index, CheckedBox box, Region region, Func<CheckedStep, Expression> to)
    {
        var code = new Code();
        switch (box.Kind)
        {
            case CheckedKind.Operation when box.Operation == ScriptOperation.If:
                var inputs = Evaluate(box, box.Inputs, region, code);
                code.Statements.Add(Expression.IfThenElse(inputs[0], to(box.Then[0]), to(box.Then[1])));
                break;
            case CheckedKind.Operation:
                Loop(index, box, region, code, to(box.Then[1]));
                break;
            case CheckedKind.Return:
                var values = Evaluate(box, box.Inputs, region, code);
                code.Statements.AddRange(values.Select((value, i) => Expression.Assign(_results[i], value)));
                code.Statements.Add(Expression.Goto(_return));
                break;
            case CheckedKind.Set or CheckedKind.Increase:
                Change(box, Evaluate(box, box.Inputs, region, code), code);
                code.Statements.Add(to(box.Then[0]));
                break;
            case CheckedKind.Method or CheckedKind.Call:
                var arguments = Evaluate(box, box.Inputs, region, code);
                var call = box.Kind == CheckedKind.Method ? CallMethod(index, box, arguments, region) : CallFunction(box, arguments, region);
                Keep(index, box, call, code);
                code.Statements.Add(to(box.Then[0]));
                break;
            default:
                throw new InvalidOperationException($"{box.Label} cannot have a white wire.");
        }

        return Expression.Block(typeof(void), code.Variables, code.Statements);
    }

    /// <summary>Puts what a box has given where others find it.</summary>
    private void Keep(int index, CheckedBox box, Expression call, Code code)
    {
        call = Telling(box, call);
        var used = box.Outputs.Select((output, i) => (output, i)).Where(pair => _given.ContainsKey((index, pair.i))).ToList();
        if (used.Count == 0)
        {
            code.Statements.Add(call);
            return;
        }

        var result = code.Variable(call.Type);
        code.Statements.Add(Expression.Assign(result, call));
        code.Statements.AddRange(used.Select(pair => Expression.Assign(_given[(index, pair.i)], Part(result, pair.i, box.Outputs.Length, pair.output.Type))));
    }

    private void Loop(int index, CheckedBox box, Region region, Code code, Expression after)
    {
        var round = code.Variable(typeof(int));
        var (head, done) = (Expression.Label("round"), Expression.Label("done"));
        var called = box.Operation == ScriptOperation.ForEach && box.Inputs[1].Value is not CheckedValue.Typed { Value: "" } ? code.Variable(typeof(string)) : null;
        var inner = new Region(code.Variable(typeof(ulong)), region.Rounds.Add(called ?? round));
        var number = box.Outputs.Length - 1;
        var isWhile = box.Operation == ScriptOperation.RepeatWhile;
        var statements = code.Statements;
        ParameterExpression? list = null;
        Expression? count = null;
        if (!isWhile)
        {
            var input = Evaluate(box, box.Inputs[..1], region, code)[0];
            if (box.Operation == ScriptOperation.ForEach)
            {
                list = code.Variable(input.Type);
                statements.Add(Expression.Assign(list, input));
                input = Expression.Property(list, "Count");
            }

            count = code.Variable(typeof(int));
            statements.Add(Expression.Assign(count, input));
        }

        // What is asked before a round belongs to that round, also its chance.
        var question = new Code();
        var goesOn = isWhile ? Evaluate(box, box.Inputs, inner, question)[0] : null;
        var name = called != null ? Evaluate(box, box.Inputs[1..], inner, question)[0] : null;
        var work = From(box.Then[0].Box, inner);
        statements.Add(Expression.Assign(round, Expression.Constant(0)));
        statements.Add(Expression.Label(head));
        if (!isWhile)
        {
            statements.Add(Expression.IfThen(Expression.GreaterThanOrEqual(round, count!), Expression.Goto(done)));
        }

        statements.Add(Expression.PreIncrementAssign(round));
        statements.Add(Call(_frame, nameof(ScriptFrame.Step), Expression.Constant(_compiler.LabelFor(box.Label))));
        if (inner.IsKeyUsed)
        {
            statements.Add(Expression.Assign(inner.Key, Mix(Mix(region.UseKey(), Expression.Constant(SeedOf(box))), Expression.Convert(round, typeof(ulong)))));
        }

        if (isWhile)
        {
            statements.Add(Expression.Block(typeof(void), question.Variables, [.. question.Statements, Expression.IfThen(Expression.Not(goesOn!), Expression.Goto(done))]));
        }

        if (list != null && _given.TryGetValue((index, 0), out var item))
        {
            statements.Add(Expression.Assign(item, Expression.Property(list, "Item", Expression.Subtract(round, Expression.Constant(1)))));
        }

        if (_given.TryGetValue((index, number), out var place))
        {
            statements.Add(Expression.Assign(place, round));
        }

        if (called != null)
        {
            statements.Add(Expression.Block(typeof(void), question.Variables, [.. question.Statements, Expression.Assign(called, Static(nameof(ScriptMath.Round), name!, round))]));
            if (inner.IsKeyUsed)
            {
                statements.Add(Expression.Assign(inner.Key, Expression.Call(typeof(SeededDice).GetMethod(nameof(SeededDice.Mix), [typeof(ulong), typeof(string)])!, Mix(region.UseKey(), Expression.Constant(SeedOf(box))), called)));
            }
        }

        statements.AddRange(Enumerable.Range(0, box.Outputs.Length).Where(output => _given.ContainsKey((index, output))).Select(output => Gave(box, output, _given[(index, output)])));
        statements.Add(Went(box, box.Then[0]));
        statements.Add(work);
        statements.Add(Expression.Label(inner.End));
        statements.Add(Expression.Goto(head));
        statements.Add(Expression.Label(done));
        statements.Add(after);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Values
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Works out inputs of a box that acts, with everything behind them that only calculates.</summary>
    private Expression[] Evaluate(CheckedBox root, ImmutableArray<CheckedInput> inputs, Region region, Code code)
    {
        // Boxes that calculate come after those they need, so nothing here has to call itself: from the back, everybody who needs
        // something is known before it, and from the front, everything that is needed is.
        var needed = new Dictionary<int, Calculation>();
        var open = new SortedSet<int>();
        foreach (var input in inputs)
        {
            Need(input, true);
        }

        while (open.Count > 0)
        {
            var index = open.Max;
            open.Remove(index);
            var (box, calculation) = (_body.Boxes[index], needed[index]);
            for (var i = 0; i < box.Inputs.Length; i++)
            {
                // The first of several conditions is always looked at.
                var isLazy = box.Inputs[i].IsLazy && !(i == 0 && box.Operation is ScriptOperation.AllOf or ScriptOperation.AnyOf);
                Need(box.Inputs[i], calculation.IsStrict && !isLazy);
            }
        }

        foreach (var (index, calculation) in needed.OrderBy(pair => pair.Key))
        {
            var box = _body.Boxes[index];
            var sources = box.Inputs.Select(input => WireOf(input.Value)).OfType<CheckedValue.Wire>().Select(wire => needed.GetValueOrDefault(wire.Box)).OfType<Calculation>().ToList();
            calculation.Calls = box.Kind == CheckedKind.Call || sources.Exists(source => source.Calls);
            calculation.Depth = 1 + sources.Select(source => source.Depth).DefaultIfEmpty().Max();
            calculation.Size = 1 + sources.Sum(source => source.Size);
            var value = Calculate(index, box, [.. box.Inputs.Select(input => Read(input, needed))], region);
            if (value is ParameterExpression || (calculation.Uses == 1 && box.Outputs.Length == 1 && calculation.Depth < Deepest))
            {
                calculation.Value = value;
                continue;
            }

            var result = code.Variable(value.Type);
            if (calculation.IsStrict || !calculation.Calls)
            {
                _compiler.Count(box, calculation.Size);
                code.Statements.Add(Expression.Assign(result, value));
                (calculation.Value, calculation.Depth, calculation.Size) = (result, 0, 0);
                continue;
            }

            // It may never be asked for, and a function that calls itself relies on that. Whoever asks first works it out.
            _compiler.Count(box, 1);
            var isKnown = code.Variable(typeof(bool));
            code.Statements.Add(Expression.Assign(isKnown, Expression.Constant(false)));
            calculation.Value = Expression.Block(value.Type, Expression.IfThen(Expression.Not(isKnown), Expression.Block(typeof(void), Expression.Assign(result, value), Expression.Assign(isKnown, Expression.Constant(true)))), result);
            if (calculation.Size > 10_000)
            {
                _compiler.Count(box, long.MaxValue / 4);
            }
        }

        _compiler.Count(root, inputs.Select(input => WireOf(input.Value)).OfType<CheckedValue.Wire>().Sum(wire => needed.GetValueOrDefault(wire.Box)?.Size ?? 0));
        return [.. inputs.Select(input => Read(input, needed))];

        void Need(CheckedInput input, bool isStrict)
        {
            if (WireOf(input.Value) is not { } wire || !_body.Boxes[wire.Box].OnlyCalculates)
            {
                return;
            }

            if (!needed.TryGetValue(wire.Box, out var calculation))
            {
                needed.Add(wire.Box, calculation = new Calculation());
                open.Add(wire.Box);
            }

            calculation.Uses++;
            calculation.IsStrict |= isStrict;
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

    private Expression Read(CheckedInput input, Dictionary<int, Calculation> needed)
    {
        var value = Read(input.Value, needed);
        if (input.Value is CheckedValue.Typed || (input.Min ?? input.Max) == null)
        {
            return value;
        }

        if (value.Type == typeof(double))
        {
            return Static(nameof(ScriptMath.Within), value, Expression.Constant(input.Min ?? double.NegativeInfinity), Expression.Constant(input.Max ?? double.PositiveInfinity));
        }

        return value.Type == typeof(int)
            ? Static(nameof(ScriptMath.Within), value, Expression.Constant((int)Math.Ceiling(input.Min ?? int.MinValue)), Expression.Constant((int)Math.Floor(input.Max ?? int.MaxValue)))
            : value;
    }

    private Expression Read(CheckedValue value, Dictionary<int, Calculation> needed)
    {
        switch (value)
        {
            case CheckedValue.Typed typed:
                return Constant(typed.Value);
            case CheckedValue.Choice choice:
                return Expression.Constant(choice.Value);
            case CheckedValue.Own:
                return OwnAs(value.Type);
            case CheckedValue.AllCells cells:
                return Hold(cells, Expression.Convert(Expression.ArrayIndex(Expression.Field(_frame, nameof(ScriptFrame.Views)), Expression.Constant(_compiler.ViewFor(cells))), cells.Clr));
            case CheckedValue.Converted converted:
                return Turn(Read(converted.From, needed), converted.From.Type, converted.Type);
            case CheckedValue.Wire wire:
                var box = _body.Boxes[wire.Box];
                return box.OnlyCalculates ? Part(needed[wire.Box].Value!, wire.Output, box.Outputs.Length, wire.Type) : _given[(wire.Box, wire.Output)];
            default:
                throw new InvalidOperationException($"{value} is no value.");
        }
    }

    private Expression Turn(Expression value, ScriptType from, ScriptType to)
    {
        return to == ScriptTypes.Whole ? Static(nameof(ScriptMath.ToWhole), value)
            : to == ScriptTypes.Number ? Expression.Convert(value, typeof(double))
            : to == ScriptTypes.Place ? Call(_frame, nameof(ScriptFrame.PlaceOf), value)
            : throw new InvalidOperationException($"A {from} is no {to}.");
    }

    /// <summary>One of several things that a method has given. Text and lists from a module can be null, and in a script nothing is.</summary>
    private Expression Part(Expression result, int output, int count, ScriptType type)
    {
        var part = count == 1 ? result : Expression.Field(result, $"Item{output + 1}");
        return part.Type.IsValueType ? part : Expression.Coalesce(part, Constant(type.Nothing));
    }

    private Expression OwnAs(ScriptType type)
    {
        return _each == (type == ScriptTypes.Cell ? ScriptEach.Cell : ScriptEach.Block) ? Expression.New(type.Clr.GetConstructor([typeof(int)])!, _own)
            : type == ScriptTypes.Block ? Expression.Field(_frame, nameof(ScriptFrame.OwnObject))
            : Expression.Constant(type.Nothing, type.Clr);
    }

    private Expression Calculate(int index, CheckedBox box, Expression[] inputs, Region region)
    {
        return Telling(box, box.Kind switch
        {
            CheckedKind.Operation => Operate(box, inputs, region),
            CheckedKind.Method => CallMethod(index, box, inputs, region),
            CheckedKind.Call => CallFunction(box, inputs, region),
            CheckedKind.Get => Get(box, inputs),
            _ => throw new InvalidOperationException($"{box.Label} does not only calculate.")
        });
    }

    private Expression Operate(CheckedBox box, Expression[] inputs, Region region)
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
            ScriptOperation.Equal => Same(a, b),
            ScriptOperation.NotEqual => Expression.Not(Same(a, b)),
            ScriptOperation.MoreThan => Expression.GreaterThan(a, b),
            ScriptOperation.LessThan => Expression.LessThan(a, b),
            ScriptOperation.AtLeast => Expression.GreaterThanOrEqual(a, b),
            ScriptOperation.AtMost => Expression.LessThanOrEqual(a, b),
            ScriptOperation.AllOf => inputs.Length == 0 ? Expression.Constant(true) : inputs.Aggregate(Expression.AndAlso),
            ScriptOperation.AnyOf => inputs.Length == 0 ? Expression.Constant(false) : inputs.Aggregate(Expression.OrElse),
            ScriptOperation.Not => Expression.Not(a),
            ScriptOperation.Choose => Expression.Condition(a, b, inputs[2]),
            ScriptOperation.Mix => Static(nameof(ScriptMath.Mix), inputs),
            ScriptOperation.Chance => Static(nameof(ScriptMath.Chance), DiceOf(box, region), a),
            ScriptOperation.Random => Static(nameof(ScriptMath.Random), DiceOf(box, region), a, b),
            ScriptOperation.Noise => Static(nameof(ScriptMath.Noise), inputs),
            ScriptOperation.Color => Static(nameof(ScriptMath.Color), inputs),
            ScriptOperation.Place => Static(nameof(ScriptMath.Place), inputs),
            ScriptOperation.PartsOfColor or ScriptOperation.PartsOfPlace => Static(nameof(ScriptMath.Parts), inputs),
            ScriptOperation.Distance => Static(nameof(ScriptMath.Distance), inputs),
            ScriptOperation.Image => Call(_frame, nameof(ScriptFrame.ImageAt), inputs),
            _ => throw new InvalidOperationException($"{box.Operation} does not only calculate.")
        };
    }

    private static Expression Same(Expression a, Expression b)
    {
        return a.Type.IsPrimitive || a.Type.GetMethod("op_Equality") is not null && a.Type != typeof(string) && a.Type != typeof(Pose) ? Expression.Equal(a, b) : Static(nameof(ScriptMath.Same), a, b);
    }

    // ---------------------------------------------------------------------------------------------------------
    // For whoever looks. Without them, nothing of this is in the code
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>The same value, which is also written down.</summary>
    private Expression Telling(CheckedBox box, Expression value)
    {
        if (!_compiler.Tells || value.Type == typeof(void) || box.Outputs.Length == 0)
        {
            return value;
        }

        var result = Expression.Variable(value.Type);
        return Expression.Block(value.Type, [result],
            [Expression.Assign(result, value), .. box.Outputs.Select((output, i) => Gave(box, i, Part(result, i, box.Outputs.Length, output.Type))), result]);
    }

    private Expression Gave(CheckedBox box, int output, Expression value)
    {
        return !_compiler.Tells ? Expression.Empty()
            : Call(_frame, nameof(ScriptFrame.Gave), Expression.Constant(box.Label), Expression.Constant(box.Outputs[output].Name), Expression.Convert(value, typeof(object)));
    }

    private Expression Went(CheckedBox box, CheckedStep step)
    {
        return !_compiler.Tells || step.Box < 0 ? Expression.Empty() : Call(_frame, nameof(ScriptFrame.Went), Expression.Constant(box.Label), Expression.Constant(step.Output));
    }

    // ---------------------------------------------------------------------------------------------------------
    // Methods and functions
    // ---------------------------------------------------------------------------------------------------------

    private Expression CallMethod(int index, CheckedBox box, Expression[] inputs, Region region)
    {
        var next = 0;
        var arguments = box.Method!.GetParameters().Select(parameter => parameter.ParameterType == typeof(IScript) ? _frame
            : parameter.ParameterType == typeof(ScriptDice) ? Expression.New(typeof(ScriptDice).GetConstructor([typeof(ulong)])!, DiceOf(box, region))
            : parameter.ParameterType == typeof(PieceName) ? !_grows ? Expression.Default(typeof(PieceName)) : index == _firstMade && region.Rounds.IsEmpty ? _name : NameOf(box, region)
            : inputs[next++]).ToArray();
        if (box.OnlyCalculates)
        {
            return Expression.Block(NoteBox(box), Expression.Call(box.Method, arguments));
        }

        // What works out an input notes itself. A box that acts gives its name to what it makes, so it is noted when all of them are there.
        var ready = arguments.Select(argument => argument is ConstantExpression or DefaultExpression or ParameterExpression ? null : Expression.Variable(argument.Type)).ToArray();
        return Expression.Block(ready.OfType<ParameterExpression>(),
            [.. arguments.Select((argument, i) => ready[i] is { } variable ? Expression.Assign(variable, argument) : null).OfType<Expression>(), NoteBox(box), Expression.Call(box.Method, arguments.Select((argument, i) => ready[i] ?? argument))]);
    }

    private Expression CallFunction(CheckedBox box, Expression[] inputs, Region region)
    {
        var function = _compiler.Script.Functions[box.Function];
        var type = TypeOf(function);
        var code = Expression.Convert(Expression.ArrayIndex(Expression.Field(_frame, nameof(ScriptFrame.Functions)), Expression.Constant(_compiler.FunctionFor(new FunctionUse(box.Function, _each, _grows)))), type);
        var name = _grows && _compiler.NeedsName(box.Function) ? NameOf(box, region) : Expression.Default(typeof(PieceName));

        // The inputs first: they can call functions too, and those are not inside of this one.
        var given = inputs.Select(input => Expression.Variable(input.Type)).ToArray();
        var enter = Call(_frame, nameof(ScriptFrame.Enter), Expression.Constant(_compiler.LabelFor(box.Label)));
        var call = Expression.Invoke(code, [_frame, _own, DiceOf(box, region), name, .. given]);
        var leave = Expression.PreDecrementAssign(Expression.Field(_frame, nameof(ScriptFrame.Depth)));
        IEnumerable<Expression> before = [.. given.Select((variable, i) => Expression.Assign(variable, inputs[i])), enter];
        if (function.Gives.Length == 0)
        {
            return Expression.Block(typeof(void), given, [.. before, call, leave]);
        }

        var result = Expression.Variable(call.Type);
        return Expression.Block(call.Type, [.. given, result], [.. before, Expression.Assign(result, call), leave, result]);
    }

    private Expression NameOf(CheckedBox box, Region region)
    {
        return Static(nameof(ScriptMath.Child), _name, Expression.Constant(box.Name), Expression.NewArrayInit(typeof(string), region.Rounds.Select(round => round.Type == typeof(string) ? round : Static(nameof(ScriptMath.Round), Expression.Constant(""), round))));
    }

    private BinaryExpression NoteBox(CheckedBox box)
    {
        return Expression.Assign(Expression.Field(_frame, nameof(ScriptFrame.Box)), Expression.Constant(_compiler.LabelFor(box.Label)));
    }

    private static ulong SeedOf(CheckedBox box)
    {
        return SeededDice.Mix(0, box.Label);
    }

    private static Expression DiceOf(CheckedBox box, Region region)
    {
        return Mix(region.UseKey(), Expression.Constant(SeedOf(box)));
    }

    // ---------------------------------------------------------------------------------------------------------
    // Variables
    // ---------------------------------------------------------------------------------------------------------

    private Expression Get(CheckedBox box, Expression[] inputs)
    {
        var variable = Variables[box.Variable];
        if (variable.Per != ScriptPer.Cell)
        {
            return Place(box.Variable);
        }

        if (variable.IsShared && _compiler.Script.Surface >= 0)
        {
            var there = Call(_frame, nameof(ScriptFrame.ReadAtPoint), Expression.Constant(box.Variable));
            return variable.Type == ScriptTypes.Truth ? Expression.GreaterThanOrEqual(there, Expression.Constant(0.5)) : variable.Type == ScriptTypes.Whole ? Static(nameof(ScriptMath.ToWhole), there) : there;
        }

        var cells = CellsOf(nameof(ScriptFrame.Cells), box.Variable);
        Expression value = IsOwn(box, 0) ? Expression.ArrayIndex(cells, _own) : Static(nameof(ScriptMath.ReadCell), cells, Expression.Property(inputs[0], nameof(ScriptCell.Number)));
        return variable.Type == ScriptTypes.Truth ? Expression.NotEqual(value, Expression.Constant((byte)0)) : variable.Type == ScriptTypes.Number ? Expression.Convert(value, typeof(double)) : value;
    }

    private void Change(CheckedBox box, Expression[] inputs, Code code)
    {
        var variable = Variables[box.Variable];
        var isIncrease = box.Kind == CheckedKind.Increase;
        if (variable.Per != ScriptPer.Cell)
        {
            if (isIncrease && _each != ScriptEach.Once && variable.Per == ScriptPer.Script)
            {
                // Everybody at the same time: every part of the work has a sum of its own, and those are added in their order.
                var sums = Expression.Field(Expression.Field(_frame, nameof(ScriptFrame.Part)), nameof(ScriptPart.Adds));
                code.Statements.Add(Expression.AddAssign(Expression.ArrayAccess(sums, Expression.Constant(box.Variable)), Expression.Convert(inputs[0], typeof(double))));
                return;
            }

            if (variable is { IsShared: true, Per: ScriptPer.Script })
            {
                var slot = SlotOf(box.Variable);
                code.Statements.Add(isIncrease ? Call(slot, nameof(Slot.Raise), Expression.Convert(inputs[0], typeof(double))) : Call(slot, nameof(Slot<int>.Put), inputs[0]));
                return;
            }

            var place = Place(box.Variable);
            code.Statements.Add(Expression.Assign(place, isIncrease ? Sum(place, inputs[0]) : inputs[0]));
            return;
        }

        if (variable.IsShared && _each == ScriptEach.Cell && IsOwn(box, 1))
        {
            ShareOwn(box.Variable, inputs[0], isIncrease, code);
            return;
        }

        if (_each == ScriptEach.Cell && IsOwn(box, 1))
        {
            var next = Expression.ArrayAccess(CellsOf(nameof(ScriptFrame.Next), box.Variable), _own);
            var number = variable.Type == ScriptTypes.Number;
            Expression value = !isIncrease ? inputs[0] : Sum(number ? Expression.Convert(next, typeof(double)) : next, inputs[0]);
            code.Statements.Add(Expression.Assign(next, variable.Type == ScriptTypes.Truth ? Expression.Condition(value, Expression.Constant((byte)1), Expression.Constant((byte)0))
                : number ? Static(nameof(ScriptMath.ToCell), value) : value));
            return;
        }

        code.Statements.Add(NoteBox(box));
        Expression amount = inputs[0].Type == typeof(bool) ? Expression.Condition(inputs[0], Expression.Constant(1.0), Expression.Constant(0.0)) : Expression.Convert(inputs[0], typeof(double));
        if (variable.IsShared)
        {
            code.Statements.Add(Call(_frame, nameof(ScriptFrame.Share), Expression.Constant(box.Variable), Expression.Property(inputs[1], nameof(ScriptCell.Number)), amount, Expression.Constant(isIncrease)));
            return;
        }

        code.Statements.Add(Call(_frame, isIncrease ? nameof(ScriptFrame.AddTo) : nameof(ScriptFrame.Send), Expression.Constant(box.Variable), Expression.Property(inputs[1], nameof(ScriptCell.Number)), amount));
    }

    /// <summary>Writes down what should happen to the own cell. It happens when all scripts are done.</summary>
    private void ShareOwn(int variable, Expression input, bool isIncrease, Code code)
    {
        var type = Variables[variable].Type;
        var adds = type == ScriptTypes.Truth ? null : Expression.ArrayAccess(CellsOf(nameof(ScriptFrame.Adds), variable), _own);
        if (isIncrease)
        {
            var sum = Expression.Add(Expression.Convert(adds!, typeof(double)), Expression.Convert(input, typeof(double)));
            code.Statements.Add(Expression.Assign(adds!, Static(type == ScriptTypes.Whole ? nameof(ScriptMath.ToWhole) : nameof(ScriptMath.ToCell), sum)));
            return;
        }

        var marks = Hold(("marks", variable), Expression.ArrayIndex(Expression.Field(_frame, nameof(ScriptFrame.Marks)), Expression.Constant(variable)));
        code.Statements.Add(Expression.Assign(Expression.ArrayAccess(marks, _own), Expression.Constant((byte)1)));
        code.Statements.Add(Expression.Assign(Expression.ArrayAccess(CellsOf(nameof(ScriptFrame.Next), variable), _own),
            type == ScriptTypes.Truth ? Expression.Condition(input, Expression.Constant((byte)1), Expression.Constant((byte)0)) : type == ScriptTypes.Number ? Static(nameof(ScriptMath.ToCell), input) : input));
        if (adds != null)
        {
            code.Statements.Add(Expression.Assign(adds, Expression.Default(adds.Type))); // What the same run has added before is over.
        }
    }

    private bool IsOwn(CheckedBox box, int input)
    {
        return ScriptCompiler.IsOwnCell(_body, box.Inputs[input].Value);
    }

    private static Expression Sum(Expression a, Expression b)
    {
        return a.Type == typeof(int) ? Static(nameof(ScriptMath.ToWhole), Expression.Add(Expression.Convert(a, typeof(double)), Expression.Convert(b, typeof(double)))) : Expression.Add(a, b);
    }

    private ParameterExpression CellsOf(string field, int variable)
    {
        var type = Variables[variable].Type;
        var cells = type == ScriptTypes.Truth ? typeof(byte[]) : type == ScriptTypes.Whole ? typeof(int[]) : typeof(float[]);
        return Hold((field, variable), Expression.Convert(Expression.ArrayIndex(Expression.Field(_frame, field), Expression.Constant(variable)), cells));
    }

    /// <summary>Where a variable is that no cell has.</summary>
    private Expression Place(int index)
    {
        var variable = Variables[index];
        if (variable.Per == ScriptPer.Run && !_compiler.IsShared(index))
        {
            if (!_runs.TryGetValue(index, out var place))
            {
                _runs.Add(index, place = Expression.Variable(variable.Type.Clr, variable.Name));
                _perRun.Add((place, Constant(variable.Default)));
            }

            return place;
        }

        // Where many run at the same time nobody sets it, so it can be read once for all of them.
        return variable.Per == ScriptPer.Script && _each != ScriptEach.Once ? Hold(index, SlotValue(index)) : SlotValue(index);
    }

    private MemberExpression SlotValue(int variable)
    {
        return Expression.Field(SlotOf(variable), nameof(Slot<int>.Value));
    }

    private ParameterExpression SlotOf(int variable)
    {
        var type = typeof(Slot<>).MakeGenericType(Variables[variable].Type.Clr);
        return Hold(("slot", variable), Expression.Convert(Expression.ArrayIndex(Expression.Field(_frame, nameof(ScriptFrame.Slots)), Expression.Constant(variable)), type));
    }

    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Something that stays the same in the whole method, and so is only looked up once at its beginning.</summary>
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
        return value is bool or int or double or string ? Expression.Constant(value) : Hold(("constant", value), Expression.Constant(value));
    }

    private static MethodCallExpression Static(string method, params Expression[] arguments)
    {
        var found = typeof(ScriptMath).GetMethods().FirstOrDefault(candidate => candidate.Name == method && !candidate.IsGenericMethodDefinition && candidate.GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual(arguments.Select(argument => argument.Type)));
        return found != null ? Expression.Call(found, arguments) : Expression.Call(typeof(ScriptMath), method, [arguments[0].Type.GetElementType()!], arguments);
    }

    private static MethodCallExpression Call(Expression on, string method, params Expression[] arguments)
    {
        return Expression.Call(on, on.Type.GetMethod(method, BindingFlags.Public | BindingFlags.Instance, [.. arguments.Select(argument => argument.Type)])!, arguments);
    }

    private static MethodCallExpression Mix(Expression state, Expression value)
    {
        return Expression.Call(typeof(SeededDice).GetMethod(nameof(SeededDice.Mix), [typeof(ulong), typeof(ulong)])!, state, value);
    }

    /// <summary>What belongs to one box that calculates, while the inputs of one that acts are worked out.</summary>
    private sealed class Calculation
    {
        /// <summary>Whether a function is called for it.</summary>
        public bool Calls;

        public int Depth;

        /// <summary>Whether it is needed in any case.</summary>
        public bool IsStrict;

        public long Size;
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

/// <summary>What is run in one go: an event, a function, or the inside of a loop.</summary>
/// <param name="key">Where chance starts in it.</param>
/// <param name="rounds">The rounds of all loops around it: their numbers, or the texts that they are called.</param>
internal sealed class Region(ParameterExpression key, ImmutableList<Expression> rounds)
{
    public LabelTarget End
    {
        get;
    } = Expression.Label("next");

    public ParameterExpression Key => key;

    public ImmutableList<Expression> Rounds => rounds;

    public bool IsKeyUsed
    {
        get;
        private set;
    }

    public ParameterExpression UseKey()
    {
        IsKeyUsed = true;
        return key;
    }
}
