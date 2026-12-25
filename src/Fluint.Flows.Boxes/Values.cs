//
// Values.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using Fluint.Layer.Playing;
using Fluint.Layer.Values;

namespace Fluint.Flows.Boxes;

public enum Comparison
{
    Equal,
    NotEqual,
    Less,
    AtMost,
    More,
    AtLeast
}

public enum Calculation
{
    Add,
    Subtract,
    Multiply,
    Divide,
    Remainder,
    Power,
    Smaller,
    Larger
}

internal static class Sums
{
    public static bool Holds(Comparison comparison, double value, double other)
    {
        return comparison switch
        {
            Comparison.Equal => value == other,
            Comparison.NotEqual => value != other,
            Comparison.Less => value < other,
            Comparison.AtMost => value <= other,
            Comparison.More => value > other,
            _ => value >= other
        };
    }

    public static double Of(Calculation calculation, double value, double other)
    {
        return calculation switch
        {
            Calculation.Add => value + other,
            Calculation.Subtract => value - other,
            Calculation.Multiply => value * other,
            Calculation.Divide => value / other,
            Calculation.Remainder => value - other * Math.Floor(value / other), // Never below zero, so angles and grids go around.
            Calculation.Power => Math.Pow(value, other),
            Calculation.Smaller => Math.Min(value, other),
            _ => Math.Max(value, other)
        };
    }
}

[FlowNode("if", "Sends things one way or the other, depending on their value.")]
[Reach(0)]
[In<Thing>("in", "What to sort.")]
[Out<Thing>("yes", "Those for which it is true.")]
[Out<Thing>("no", "The others.")]
public sealed class If : FlowNode<If.Options>
{
    protected override void Run(IFlow flow, Options settings)
    {
        var things = flow.Input("in");
        var (yes, no) = (flow.Output("yes"), flow.Output("no"));
        if (things.Kind is FlowKind.Cell or FlowKind.Number)
        {
            Sort(things, settings, yes, no);
            return;
        }

        foreach (var thing in flow.Read<Thing>("in"))
        {
            (Sums.Holds(settings.Is, thing.Value, settings.Than) ? yes : no).Send(thing);
        }
    }

    // The same for whole ranges, without a branch for every cell. It is only here because millions of cells come through.
    private static void Sort(in FlowBatch things, Options settings, FlowOutput yes, FlowOutput no)
    {
        yes.Reserve(things.Count, out var yesIds, out var yesValues);
        no.Reserve(things.Count, out var noIds, out var noValues);
        var values = things.Values;
        var ids = things.Ids;
        var (yesCount, noCount) = (0, 0);
        for (var i = 0; i < things.Count; i++)
        {
            var id = ids.IsEmpty ? things.First + i : ids[i];
            var value = values.IsEmpty ? 0 : values[i];
            yesIds[yesCount] = noIds[noCount] = id;
            yesValues[yesCount] = noValues[noCount] = value;
            var holds = Sums.Holds(settings.Is, value, settings.Than) ? 1 : 0;
            yesCount += holds;
            noCount += 1 - holds;
        }

        yes.Advance(yesCount);
        no.Advance(noCount);
    }

    public sealed class Options
    {
        [Value("How to compare the value.")]
        public Comparison Is { get; init; } = Comparison.More;

        [Value("What to compare it with.")]
        public double Than { get; init; }
    }
}

[FlowNode("compare", "Gives every thing the value 1 if its value compares like this, and 0 if not.")]
[Reach(0)]
[In<Thing>("in", "What to compare.")]
[Out<Thing>("out", "The same with 1 or 0.")]
public sealed class Compare : FlowNode<If.Options>
{
    protected override void Run(IFlow flow, If.Options settings)
    {
        foreach (ref var value in flow.Output("out").SendAll(flow.Input("in")))
        {
            value = Sums.Holds(settings.Is, value, settings.Than) ? 1 : 0;
        }
    }
}

[FlowNode("calculate", "Calculates with the value of every thing and a fixed number.")]
[Reach(0)]
[In<Thing>("in", "The things with the first number.")]
[Out<Thing>("out", "The same things with the result.")]
public sealed class Calculate : FlowNode<Calculate.Options>
{
    protected override void Run(IFlow flow, Options settings)
    {
        foreach (ref var value in flow.Output("out").SendAll(flow.Input("in")))
        {
            value = Sums.Of(settings.Do, value, settings.By);
        }
    }

    public sealed class Options
    {
        [Value("What to do.")]
        public Calculation Do { get; init; } = Calculation.Add;

        [Value("The second number.")]
        public double By { get; init; } = 1;
    }
}

[FlowNode("combine", "Calculates with the values of the same thing from two wires. A thing that comes only from one of them is left out.")]
[In<Thing>("a", "The things with the first number.")]
[In<Thing>("b", "The same things with the second number.")]
[Out<Thing>("out", "The things from a with the result.")]
public sealed class Combine : FlowNode<Combine.Options>
{
    protected override void Run(IFlow flow, Options settings)
    {
        var others = new Dictionary<int, double>();
        foreach (var other in flow.Read<Thing>("b"))
        {
            others[other.Id] = other.Value;
        }

        var output = flow.Output("out");
        foreach (var thing in flow.Read<Thing>("a"))
        {
            if (others.TryGetValue(thing.Id, out var other))
            {
                output.Send(thing, Sums.Of(settings.Do, thing.Value, other));
            }
        }
    }

    public sealed class Options
    {
        [Value("What to do with the two.")]
        public Calculation Do { get; init; } = Calculation.Add;
    }
}

public enum Summary
{
    Count,
    Sum,
    Average,
    Smallest,
    Largest
}

[FlowNode("count", "Counts everything that arrives in one moment, or adds up the values.")]
[In<Thing>("in", "What to count.")]
[In<Number>("when", "Counts now, even if nothing has arrived. Without it, nothing is sent when there is nothing.", When = true)]
[Out<Number>("out", "One number.")]
public sealed class Count : FlowNode<Count.Options>
{
    protected override void Run(IFlow flow, Options settings)
    {
        var things = flow.Read<Thing>("in");
        double sum = 0, smallest = double.PositiveInfinity, largest = double.NegativeInfinity;
        foreach (var thing in things)
        {
            sum += thing.Value;
            smallest = Math.Min(smallest, thing.Value);
            largest = Math.Max(largest, thing.Value);
        }

        flow.Send("out", new Number(things.Count == 0 ? 0 : settings.What switch
        {
            Summary.Count => things.Count,
            Summary.Sum => sum,
            Summary.Average => sum / things.Count,
            Summary.Smallest => smallest,
            _ => largest
        }));
    }

    public sealed class Options
    {
        [Value("What to find out.")]
        public Summary What { get; init; } = Summary.Count;
    }
}

[FlowNode("chance", "Lets things through by chance.")]
[Reach(0)]
[In<Thing>("in", "The things that take their chance.")]
[Out<Thing>("yes", "Those that were lucky.")]
[Out<Thing>("no", "The others.")]
public sealed class Chance : FlowNode<Chance.Options>
{
    protected override void Run(IFlow flow, Options settings)
    {
        var (yes, no) = (flow.Output("yes"), flow.Output("no"));
        foreach (var thing in flow.Read<Thing>("in"))
        {
            (flow.Random(thing.Id) < settings.Of ? yes : no).Send(thing);
        }
    }

    public sealed class Options
    {
        [Value("How likely it is: 0 is never, 1 always.", Min = 0, Max = 1)]
        public double Of { get; init; } = 0.5;
    }
}

[FlowNode("random", "Gives every thing a value by chance.")]
[Reach(0)]
[In<Thing>("in", "The things.")]
[Out<Thing>("out", "The same with a value between the two numbers.")]
public sealed class RandomValue : FlowNode<RandomValue.Options>
{
    protected override void Run(IFlow flow, Options settings)
    {
        var things = flow.Input("in");
        var values = flow.Output("out").SendAll(things);
        for (var i = 0; i < values.Length; i++)
        {
            var value = settings.From + flow.Random(things.IdOf(i)) * (settings.To - settings.From + (settings.Whole ? 1 : 0));
            values[i] = settings.Whole ? Math.Floor(value) : value;
        }
    }

    public sealed class Options
    {
        [Value("The smallest value.")]
        public double From { get; init; }

        [Value("The largest value.")]
        public double To { get; init; } = 1;

        [Value("Only whole numbers, the largest one included.")]
        public bool Whole { get; init; }
    }
}

[FlowNode("input", "Lets things into a flow that is used as a box. Its name is the name of the port.")]
[Reach(0)]
[In<Thing>("in", "What comes from outside.")]
[Out<Thing>("out", "The same.")]
public sealed class Input : IFlowNode
{
    public void Run(IFlow flow)
    {
        flow.Output("out").SendAll(flow.Input("in"));
    }
}

[FlowNode("output", "Lets things out of a flow that is used as a box. Its name is the name of the port.")]
[Reach(0)]
[In<Thing>("in", "What goes outside.")]
[Out<Thing>("out", "The same.")]
public sealed class Output : IFlowNode
{
    public void Run(IFlow flow)
    {
        flow.Output("out").SendAll(flow.Input("in"));
    }
}
