//
// Growing.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Linq;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;

namespace Fluint.Flows.Boxes;

[FlowNode("grown-from", "Sends the space that a living object grows from, once. It stands on what the object grows on.")]
[RunsOnce]
[Out<Space>("out", "The ground it covers, as high as it may become. Something that grows from one point has no width yet: give it one with size.")]
public sealed class GrownFromBox : IFlowNode
{
    public void Run(IFlow flow)
    {
        var from = Stroke.Of(flow);
        var (min, max) = (from.Bounds.Min, from.Bounds.Max);
        // As low as the lowest corner is on what it grows on, so that nothing hangs in the air on a slope.
        var low = from.Points.Select(point => flow.On(point, new Vector3(0, 1, 0))?.Position.Y ?? point.Y).DefaultIfEmpty(min.Y).Min();
        flow.Send("out", new Space(Pose.At(new Vector3((min.X + max.X) / 2, low, (min.Z + max.Z) / 2)), max - min, default));
    }
}

[FlowNode("size", "Gives every space another size. It stays where it is.")]
[Reach(0)]
[In<Space>("in", "The spaces.")]
[Out<Space>("out", "The same with the new size.")]
public sealed class Size : FlowNode<Size.Options>
{
    protected override void Run(IFlow flow, Options settings)
    {
        var output = flow.Output("out");
        foreach (var space in flow.Read<Space>("in"))
        {
            var size = space.Size;
            output.Send((settings.Name.Length == 0 ? space : space.Named(settings.Name)).Sized(new Vector3(Of(size.X, settings.Width), Of(size.Y, settings.Height), Of(size.Z, settings.Depth))));
        }

        float Of(float old, double wanted)
        {
            return wanted == 0 ? old : (float)(settings.Times ? old * wanted : wanted);
        }
    }

    public sealed class Options
    {
        [Setting("In metres. 0 leaves it as it is.", Minimum = 0)]
        public double Width { get; init; }

        [Setting("In metres. 0 leaves it as it is.", Minimum = 0)]
        public double Height { get; init; }

        [Setting("In metres. 0 leaves it as it is.", Minimum = 0)]
        public double Depth { get; init; }

        [Setting("One more step in the name, or empty. What sprouts from it is then on it, and goes along when a person moves or removes its piece.")]
        public string Name { get; init; } = "";

        [Setting("The numbers are not metres but how many times as large as before.")]
        public bool Times { get; init; }
    }
}

[FlowNode("split", "Lets several new spaces sprout from every space, along its height, turned and leaning away from it.")]
[Reach(0)]
[In<Space>("in", "Where they sprout from.")]
[Out<Space>("out", "The new ones. Their names are that of the old one with, for example, branch 1, branch 2.")]
public sealed class Split : FlowNode<Split.Options>
{
    protected override void Run(IFlow flow, Options settings)
    {
        var output = flow.Output("out");
        foreach (var space in flow.Read<Space>("in"))
        {
            for (var i = 0; i < settings.Count; i++)
            {
                var along = settings.From + (settings.Count == 1 ? 0 : (settings.To - settings.From) * i / (settings.Count - 1));
                var next = space.Named(settings.Name, i + 1);

                // The number of a space comes from its name, so each keeps its chance when there are more or fewer others.
                next = next.At(new Vector3(0, (float)(space.Size.Y * along), 0))
                    .Turned(settings.Turn + settings.Around * i / settings.Count + Chance(next, 0) * settings.TurnByChance, settings.Lean + Chance(next, 1) * settings.LeanByChance);
                var length = settings.Length * (1 + Chance(next, 2) * settings.LengthByChance);
                output.Send(next.Sized(new Vector3((float)(space.Size.X * settings.Thickness), (float)(space.Size.Y * length), (float)(space.Size.Z * settings.Thickness))));
            }
        }

        double Chance(in Space space, int draw)
        {
            return flow.Random(space.Id, draw) * 2 - 1;
        }
    }

    public sealed class Options
    {
        [Setting("What they are called. It is a part of the names of the pieces.")]
        public string Name { get; init; } = "part";

        [Setting("How many.", Minimum = 0, Maximum = 10000)]
        public int Count { get; init; } = 2;

        [Setting("Where the first one is along the height: 0 is the foot, 1 the top.")]
        public double From { get; init; } = 1;

        [Setting("Where the last one is.")]
        public double To { get; init; } = 1;

        [Setting("To which side the first one leans, in degrees: 0 is north, 90 west, as long as nothing before it was turned.")]
        public double Turn { get; init; }

        [Setting("Over how many degrees they are spread around it.")]
        public double Around { get; init; } = 360;

        [Setting("Up to this many degrees more or less, by chance.", Minimum = 0)]
        public double TurnByChance { get; init; }

        [Setting("How far they lean away from it, in degrees.")]
        public double Lean { get; init; } = 45;

        [Setting("Up to this many degrees more or less, by chance.", Minimum = 0)]
        public double LeanByChance { get; init; }

        [Setting("How long they are, compared with it.", Minimum = 0)]
        public double Length { get; init; } = 0.7;

        [Setting("Up to this part of it longer or shorter, by chance.", Minimum = 0, Maximum = 0.95)]
        public double LengthByChance { get; init; }

        [Setting("How thick they are, compared with it.", Minimum = 0)]
        public double Thickness { get; init; } = 0.7;
    }
}

[FlowNode("piece", "Makes a piece of a living object that fills the space: a block, or a prefab that is stretched to it.")]
[Reach(0)]
[Grows]
[In<Space>("in", "The spaces to fill.")]
public sealed class PieceBox : FlowNode<PieceBox.Options>
{
    protected override void Run(IFlow flow, Options settings)
    {
        foreach (var space in flow.Read<Space>("in"))
        {
            flow.Change.Grow(settings.Name.Length == 0 ? space : space.Named(settings.Name), settings.Material, settings.Prefab);
        }
    }

    public sealed class Options
    {
        [Setting("One more step in the name, or empty when the space already has a name of its own.")]
        public string Name { get; init; } = "";

        [Setting("The material of a block.")]
        public string Material { get; init; } = "";

        [Setting("A prefab instead of a block, for example \"prefabs/leaf.prefab\".")]
        public string Prefab { get; init; } = "";
    }
}
