//
// Time.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Playing;
using Fluint.Layer.Values;

namespace Fluint.Flows.Boxes;

[FlowNode("start", "Sends one signal when the flow starts.")]
[RunsOnce]
[Out<Number>("out", "The signal.")]
public sealed class Start : FlowNode<Start.Options>
{
    protected override void Run(IFlow flow, Options settings)
    {
        flow.Send("out", new Number(settings.Value));
    }

    public sealed class Options
    {
        [Value("The number that goes along.")]
        public double Value { get; init; }
    }
}

[FlowNode("clock", "Sends a signal again and again, on a clock of its own.")]
[RunsOnce]
[Out<Number>("out", "The signal. Its value is the time in seconds.")]
public sealed class Clock : FlowNode<Clock.Options>
{
    protected override void Run(IFlow flow, Options settings)
    {
        flow.Send("out", new Number(flow.Time));
        flow.WakeAfter(settings.Seconds);
    }

    public sealed class Options
    {
        [Value("The time between two signals, in seconds.", Min = 0.000001)]
        public double Seconds { get; init; } = 1;
    }
}

[FlowNode("wait", "Holds everything back for a time. That is how a thing gets a clock of its own, and how wires may lead in a circle.")]
[Reach(0)]
[In<Thing>("in", "What to hold back.")]
[Out<Thing>("out", "The same, later. Blocks come out where they are by then.", Later = true)]
public sealed class Wait : FlowNode<Wait.Options>
{
    protected override void Run(IFlow flow, Options settings)
    {
        foreach (var thing in flow.Read<Thing>("in"))
        {
            var chance = settings.Spread > 0 ? flow.Random(thing.Id) * settings.Spread : 0;
            flow.After(settings.Seconds + chance).Send("out", thing);
        }
    }

    public sealed class Options
    {
        [Value("How long, in seconds.", Min = 0)]
        public double Seconds { get; init; } = 1;

        [Value("Up to this much longer, by chance, for each thing.", Min = 0)]
        public double Spread { get; init; }
    }
}
