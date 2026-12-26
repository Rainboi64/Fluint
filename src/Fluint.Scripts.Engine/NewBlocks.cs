//
// NewBlocks.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.Properties;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Engine;

/// <summary>Numbers for objects that a script makes in this moment. The world only gives them their own at its end, and then these are replaced in everything that stays.</summary>
internal static class NewBlocks
{
    private const int First = 1 << 30;
    private const int BitsOfIndex = 18;
    private const int MostParts = 1 << 12;

    /// <summary>For the request at this place, or null when there are too many.</summary>
    public static ScriptBlock? Of(int part, int index)
    {
        return part < MostParts && index < 1 << BitsOfIndex ? new ScriptBlock(First | (part << BitsOfIndex) | index) : null;
    }

    /// <summary>Which request makes it. Null for an object that is there already.</summary>
    public static (int Part, int Index)? PlaceOf(ScriptBlock block)
    {
        return block.Number < First ? null : ((block.Number - First) >> BitsOfIndex, (block.Number - First) & ((1 << BitsOfIndex) - 1));
    }

    private static WorldShape With(in WorldShape shape, in WorldRequest change)
    {
        var place = new Pose(shape.Pose.Position, shape.Turn ?? Pose.About(LevelAxis.Y, shape.Pose.Direction));
        var item = new WorldObject { Number = 0, Name = "", Pose = shape.Pose, Turn = place.Rotation, Shape = new LevelBounds(shape.Size * -0.5f, shape.Size * 0.5f), Material = shape.Material, Class = shape.Class, Properties = shape.Properties, Prefab = shape.Prefab };
        return change.Property!.Change(item, change.Value) switch
        {
            ItemChange.Put put => shape with { Pose = new UprightPose(put.Place.Position, UprightPose.DirectionOf(put.Place.Rotation)), Turn = put.Place.Rotation is { X: 0, Z: 0 } ? null : put.Place.Rotation },
            ItemChange.Paint paint => shape with { Material = paint.Material },
            ItemChange.Act act => shape with { Class = act.Class, Properties = act.Properties },
            ItemChange.Grow grow => shape with { Size = grow.Size },
            ItemChange.Have { Value: var value } have when have.Type == typeof(Loose) => shape with { Loose = new WorldLoose(value != null, value is Loose { Apart: true }) },
            _ => shape
        };
    }

    /// <summary>What to make when something else is wanted for it in the same moment.</summary>
    public static WorldRequest With(in WorldRequest making, in WorldRequest change)
    {
        if (making.Kind != WorldRequestKind.Place)
        {
            return making; // It has been taken away again.
        }

        var shape = making.Shape;
        return change.Kind switch
        {
            WorldRequestKind.Remove => new WorldRequest(WorldRequestKind.Remove, change.Box, -1),
            WorldRequestKind.Move => making with { Shape = shape with { Pose = change.Pose, Turn = change.Turn is { X: 0, Z: 0 } ? null : change.Turn, NeedsRoom = shape.NeedsRoom || change.NeedsRoom } },
            WorldRequestKind.Material => making with { Shape = shape with { Material = change.Text } },
            WorldRequestKind.Class => making with { Shape = shape with { Class = change.Text } },
            WorldRequestKind.Property => making with { Shape = shape with { Class = shape.Class.Length == 0 ? "thing" : shape.Class, Properties = shape.Properties.WithNumber(change.Text, change.Number) } },
            WorldRequestKind.Value => making with { Shape = With(shape, change) },
            WorldRequestKind.Loose => making with { Shape = shape with { Loose = change.Loose } },
            WorldRequestKind.Push => making with { Shape = shape with { Push = shape.Push + change.Push } },
            _ => making
        };
    }
}
