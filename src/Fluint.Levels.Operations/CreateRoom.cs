//
// CreateRoom.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;
using Fluint.Levels.Operations.Geometry;

namespace Fluint.Levels.Operations;

/// <summary>A hollow room: a group of separate floor, ceiling and wall slabs.</summary>
public sealed record CreateRoomRequest
{
    [Description("One outer corner of the room in metres as [x, y, z]. Walls are inside the box.")]
    public required Vector3 Min
    {
        get;
        init;
    }

    [Description("The opposite outer corner, in metres.")]
    public required Vector3 Max
    {
        get;
        init;
    }

    [Description("Thickness of every slab in metres.")]
    public float WallThickness
    {
        get;
        init;
    } = 0.2f;

    [Description("Sides to leave out, for example [\"east\", \"west\"] for a corridor or [\"up\"] for a roofless yard.")]
    public IReadOnlyList<LevelDirection> Open
    {
        get;
        init;
    } = [];

    [Description("The group's name; the parts are called name.floor, name.ceiling, name.north and so on.")]
    public string? Name
    {
        get;
        init;
    }

    [Description("Material of the walls.")]
    public string Material
    {
        get;
        init;
    } = "";

    [Description("Material of the floor. The walls' when left out.")]
    public string? FloorMaterial
    {
        get;
        init;
    }

    [Description("Material of the ceiling. The walls' when left out.")]
    public string? CeilingMaterial
    {
        get;
        init;
    }

    [Description("Name or id of the group to put it in. Created when there is none with that name.")]
    public string? Group
    {
        get;
        init;
    }
}

public sealed class CreateRoom : LevelOperation<CreateRoomRequest>
{
    public override string Name => "create_room";

    public override string Description =>
        "Creates a hollow room or corridor as a group of slabs: floor, ceiling and four walls. The two corners are the outside of the room. Cut doorways with subtract.";

    protected override void Execute(CreateRoomRequest request, IEditContext context)
    {
        var box = context.SnapBox(request.Min, request.Max);
        var wall = request.WallThickness;
        var smallest = Math.Min(box.Size.X, Math.Min(box.Size.Y, box.Size.Z));
        if (!(wall > 0.001f) || wall * 2 > smallest - 0.001f)
        {
            throw new LevelEditException("out_of_range",
                FormattableString.Invariant($"wall_thickness is {wall} m, which leaves no space inside."),
                FormattableString.Invariant($"Use more than 0 and less than {smallest / 2:0.####}, half the smallest side of the room."));
        }

        var room = context.Create(request.Name, "room");
        context.Set(room, new GroupMarker());
        context.PutInGroup(room, request.Group);
        var document = context.Document;

        // Floor and ceiling cover the whole room, north and south walls stand between them, and east and west walls
        // between those. So no two slabs overlap, and each is a plain box that can be cut and moved on its own.
        float Inside(LevelDirection side)
        {
            return request.Open.Contains(side) ? 0 : wall;
        }

        var (min, max) = (box.Min, box.Max);
        var (low, high) = (min.Y + Inside(LevelDirection.Down), max.Y - Inside(LevelDirection.Up));
        var (north, south) = (min.Z + Inside(LevelDirection.North), max.Z - Inside(LevelDirection.South));
        Slab(LevelDirection.Down, "floor", request.FloorMaterial, min, new Vector3(max.X, min.Y + wall, max.Z));
        Slab(LevelDirection.Up, "ceiling", request.CeilingMaterial, new Vector3(min.X, max.Y - wall, min.Z), max);
        Slab(LevelDirection.North, "north", null, new Vector3(min.X, low, min.Z), new Vector3(max.X, high, min.Z + wall));
        Slab(LevelDirection.South, "south", null, new Vector3(min.X, low, max.Z - wall), new Vector3(max.X, high, max.Z));
        Slab(LevelDirection.West, "west", null, new Vector3(min.X, low, north), new Vector3(min.X + wall, high, south));
        Slab(LevelDirection.East, "east", null, new Vector3(max.X - wall, low, north), new Vector3(max.X, high, south));

        if (document.MembersOf(room).Count == 0)
        {
            throw new LevelEditException("out_of_range", "Every side is open, so nothing is left of the room.");
        }

        void Slab(LevelDirection side, string part, string? material, Vector3 from, Vector3 to)
        {
            if (request.Open.Contains(side))
            {
                return;
            }

            var shape = SolidShapes.Box(new LevelBounds(from, to), material ?? request.Material);
            var slab = context.CreateSolid($"{document.NameOf(room)}.{part}", part, shape);
            context.Set(slab, new GroupMember(document.IdOf(room)));
        }
    }
}
