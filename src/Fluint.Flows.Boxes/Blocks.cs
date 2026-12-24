//
// Blocks.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Flows;
using Fluint.Layer.Mathematics;

namespace Fluint.Flows.Boxes;

[FlowNode("find", "Finds objects of the level: blocks and entities. What is left empty does not matter.")]
[Reach(0)]
[In<Block>("all", "Every object.", Everything = true)]
[In<Number>("when", "When to look. Without a wire on every beat.", When = true)]
[Out<Block>("out", "Those that fit, each with the value of the property, or 0.")]
public sealed class Find : FlowNode<Find.Options>
{
    protected override void Run(IFlow flow, Options settings)
    {
        var output = flow.Output("out");
        foreach (var block in flow.Read<Block>("all"))
        {
            var item = block.Object;
            if (Fits(item.Class, settings.Class) && Fits(item.Material, settings.Material) && Fits(item.Name, settings.Name) && Fits(item.Group, settings.Group))
            {
                output.Send(block, settings.Property.Length == 0 ? 0 : item.NumberOf(settings.Property));
            }
        }
    }

    /// <summary>A star at the end stands for any rest: <c>tree-*</c>.</summary>
    private static bool Fits(string text, string wanted)
    {
        return wanted.Length == 0 || (wanted[^1] == '*' ? text.AsSpan().StartsWith(wanted.AsSpan(0, wanted.Length - 1)) : text == wanted);
    }

    public sealed class Options
    {
        [Setting("The class, such as \"light\". A * at the end stands for any rest, here and below.")]
        public string Class { get; init; } = "";

        [Setting("The material.")]
        public string Material { get; init; } = "";

        [Setting("The name.")]
        public string Name { get; init; } = "";

        [Setting("The group it is in.")]
        public string Group { get; init; } = "";

        [Setting("The property whose number becomes the value.")]
        public string Property { get; init; } = "";
    }
}

[FlowNode("neighbours", "Looks for objects around each block.")]
[Reach(nameof(Options.Distance))]
[In<Block>("in", "The blocks in the middle.")]
[Out<Block>("out", "The same blocks. The value is how many objects are around.")]
[Out<Block>("near", "The objects around, once for each block that they are near to.")]
public sealed class Neighbours : FlowNode<Neighbours.Options>
{
    protected override void Run(IFlow flow, Options settings)
    {
        foreach (var block in flow.Read<Block>("in"))
        {
            var count = 0;
            foreach (var other in block.Around(settings.Distance).Blocks)
            {
                if (settings.Material.Length == 0 || other.Object.Material == settings.Material)
                {
                    count++;
                    flow.Send("near", other);
                }
            }

            flow.Output("out").Send(block, count);
        }
    }

    public sealed class Options
    {
        [Setting("How far from the block, in metres.", Minimum = 0.001)]
        public double Distance { get; init; } = 1;

        [Setting("Only those with this material.")]
        public string Material { get; init; } = "";
    }
}

[FlowNode("property", "Reads a number that an object of the level carries.")]
[Reach(0)]
[In<Block>("in", "The objects.")]
[Out<Block>("out", "The same with the number as their value.")]
public sealed class ReadProperty : FlowNode<ReadProperty.Options>
{
    protected override void Run(IFlow flow, Options settings)
    {
        foreach (var block in flow.Read<Block>("in"))
        {
            flow.Output("out").Send(block, block.Object.NumberOf(settings.Name, settings.Otherwise));
        }
    }

    public sealed class Options
    {
        [Setting("The name of the property.")]
        public string Name { get; init; } = "";

        [Setting("The value for objects that do not have it.")]
        public double Otherwise { get; init; }
    }
}

[FlowNode("turn", "Turns things about the vertical axis. A block turns in the level when it goes into \"move\".")]
[Reach(0)]
[In<Thing>("in", "Blocks or places.")]
[Out<Thing>("out", "The same, looking another way.")]
public sealed class Turn : FlowNode<Turn.Options>
{
    protected override void Run(IFlow flow, Options settings)
    {
        foreach (var thing in flow.Read<Thing>("in"))
        {
            var chance = settings.Spread > 0 ? (flow.Random(thing.Id) * 2 - 1) * settings.Spread : 0;
            var turned = (thing.Pose.Direction + settings.Degrees + chance) % 360;
            flow.Output("out").Send(thing, thing.Pose with { Direction = (float)turned });
        }
    }

    public sealed class Options
    {
        [Setting("How far: 90 is a quarter turn to the left, -90 to the right.")]
        public double Degrees { get; init; } = 90;

        [Setting("Up to this much more or less, by chance.", Minimum = 0)]
        public double Spread { get; init; }
    }
}

[FlowNode("forward", "Takes things ahead, the way they look. A block moves in the level when it goes into \"move\".")]
[Reach(0)]
[In<Thing>("in", "Blocks or places.")]
[Out<Thing>("out", "The same, further on.")]
public sealed class Forward : FlowNode<Forward.Options>
{
    protected override void Run(IFlow flow, Options settings)
    {
        foreach (var thing in flow.Read<Thing>("in"))
        {
            var ahead = thing.Pose.Forward(settings.Distance);
            flow.Output("out").Send(thing, ahead with { Position = ahead.Position + new Vector3(0, (float)settings.Up, 0) });
        }
    }

    public sealed class Options
    {
        [Setting("How far, in metres. Less than 0 is backwards.")]
        public double Distance { get; init; } = 1;

        [Setting("And how far up, in metres.")]
        public double Up { get; init; }
    }
}

[FlowNode("move", "Moves and turns blocks in the level to where they are on the wire.")]
[Reach(0)]
[ChangesLevel]
[In<Block>("in", "The blocks.")]
public sealed class Move : FlowNode<Move.Options>
{
    protected override void Run(IFlow flow, Options settings)
    {
        foreach (var block in flow.Read<Block>("in"))
        {
            flow.Change.Move(block.Id, block.Pose, settings.NeedsRoom);
        }
    }

    public sealed class Options
    {
        [Setting("Only if nothing is there. Of several that want the same place, the seed picks one.")]
        public bool NeedsRoom { get; init; }
    }
}

[FlowNode("remove", "Removes blocks from the level.")]
[Reach(0)]
[ChangesLevel]
[In<Block>("in", "The blocks.")]
public sealed class Remove : IFlowNode
{
    public void Run(IFlow flow)
    {
        foreach (var block in flow.Read<Block>("in"))
        {
            flow.Change.Remove(block.Id);
        }
    }
}

[FlowNode("change", "Changes blocks of the level. What is left empty stays.")]
[Reach(0)]
[ChangesLevel]
[In<Block>("in", "The blocks.")]
public sealed class Change : FlowNode<Change.Options>
{
    protected override void Run(IFlow flow, Options settings)
    {
        foreach (var block in flow.Read<Block>("in"))
        {
            if (settings.Material.Length > 0)
            {
                flow.Change.SetMaterial(block.Id, settings.Material);
            }

            if (settings.Class.Length > 0)
            {
                flow.Change.SetClass(block.Id, settings.Class);
            }

            if (settings.Property.Length > 0)
            {
                flow.Change.SetProperty(block.Id, settings.Property, block.Value);
            }
        }
    }

    public sealed class Options
    {
        [Setting("The new material.")]
        public string Material { get; init; } = "";

        [Setting("The new class.")]
        public string Class { get; init; } = "";

        [Setting("The property that gets the value of the block.")]
        public string Property { get; init; } = "";
    }
}

[FlowNode("place", "Makes a block at every place that arrives.")]
[Reach(0)]
[ChangesLevel]
[In<Place>("in", "Where, and which way it looks. Cells and blocks are places too.")]
public sealed class PlaceBlock : FlowNode<PlaceBlock.Options>
{
    protected override void Run(IFlow flow, Options settings)
    {
        var size = settings.Point ? default : new Vector3((float)settings.Width, (float)settings.Height, (float)settings.Depth);
        foreach (var place in flow.Read<Place>("in"))
        {
            var pose = place.Pose with { Position = place.Pose.Position + new Vector3(0, (float)settings.Up, 0) };
            flow.Change.Place(new FlowShape(pose, size, settings.Material, settings.Class, settings.NeedsRoom));
        }
    }

    public sealed class Options
    {
        [Setting("The size from west to east, in metres.", Minimum = 0.001)]
        public double Width { get; init; } = 1;

        [Setting("The size from bottom to top, in metres.", Minimum = 0.001)]
        public double Height { get; init; } = 1;

        [Setting("The size from north to south, in metres.", Minimum = 0.001)]
        public double Depth { get; init; } = 1;

        [Setting("How far above the place its middle is, in metres.")]
        public double Up { get; init; }

        [Setting("The material.")]
        public string Material { get; init; } = "";

        [Setting("A class, such as \"light\", or empty.")]
        public string Class { get; init; } = "";

        [Setting("Makes an entity without a shape. It needs a class.")]
        public bool Point { get; init; }

        [Setting("Only if nothing is there. Of several that want the same place, the seed picks one.")]
        public bool NeedsRoom { get; init; } = true;
    }
}
