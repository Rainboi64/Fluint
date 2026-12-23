//
// CreateDoor.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.ComponentModel;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Blocks;

public enum DoorHinge
{
    Left,
    Right
}

public sealed record CreateDoorRequest
{
    [Description("Name or id of the wall: a solid, not a group.")]
    public required string Wall
    {
        get;
        init;
    }

    [Description("A point near the middle of the door, in metres as [x, y, z]. It is moved to the middle of the wall; its height does not matter.")]
    public required Vector3 At
    {
        get;
        init;
    }

    [Description("Width of the hole in the wall, in metres. The frame is inside of it.")]
    public float Width
    {
        get;
        init;
    } = 1;

    [Description("Height of the hole in the wall, in metres.")]
    public float Height
    {
        get;
        init;
    } = 2.1f;

    [Description("Height (y) of the floor it stands on. The bottom of the wall when left out.")]
    public float? Floor
    {
        get;
        init;
    }

    [Description("The side the leaf opens to. Away from the middle of the wall's group when left out.")]
    public HorizontalDirection? OpensTo
    {
        get;
        init;
    }

    [Description("How far the leaf stands open, 0 to 170 degrees.")]
    public float Open
    {
        get;
        init;
    }

    [Description("Which edge the leaf turns on, seen from the side it opens to.")]
    public DoorHinge Hinge
    {
        get;
        init;
    }

    [Description("false leaves out the leaf: an open passage with a frame.")]
    public bool Leaf
    {
        get;
        init;
    } = true;

    [Description("Width of the frame's bars in metres. 0 for no frame.")]
    public float FrameWidth
    {
        get;
        init;
    } = 0.05f;

    [Description("Material of the leaf.")]
    public string Material
    {
        get;
        init;
    } = "wood";

    [Description("Material of the frame.")]
    public string FrameMaterial
    {
        get;
        init;
    } = "white wood";

    [Description("The new group's name, unique in the level. Chosen automatically when left out, for example \"house.door\".")]
    public string? Name
    {
        get;
        init;
    }

    [Description("Name or id of the group to put it in. The wall's group when left out.")]
    public string? Group
    {
        get;
        init;
    }
}

public sealed class CreateDoor : LevelOperation<CreateDoorRequest>
{
    private const double LeafThickness = 0.04;

    // The frame stands out of the wall this far on both sides, so that it is seen and does not flicker against the wall.
    internal const double Proud = 0.02;

    public override string Name => "create_door";

    public override string Description =>
        "Puts a door into a wall: cuts the opening and adds a frame and a leaf as a group. The leaf is a solid of class \"door\".";

    protected override void Execute(CreateDoorRequest request, IEditContext context)
    {
        Requirements.Check("width", request.Width, 0.3, 10);
        Requirements.Check("height", request.Height, 0.5, 10);
        Requirements.Check("open", request.Open, 0, 170, " degrees");
        Requirements.Check("frame_width", request.FrameWidth, 0, request.Width / 4);

        var wall = context.Find(request.Wall);
        var place = WallPlace.Find(context, wall, context.Snap(request.At), request.Floor, 0, request.Width, request.Height, request.OpensTo);
        var (half, height, deep) = (request.Width / 2.0, (double)request.Height, place.Thickness / 2);
        place.Cut(new Double3(-half, 0, -deep - 0.01), new Double3(half, height, deep + 0.01), null);

        var block = Block.Start(context, request.Name, request.Group, wall, "door");
        double bar = request.FrameWidth;
        var face = deep;
        if (bar > 0)
        {
            face += Proud;
            place.Box(block, "frame", new Double3(-half, 0, -face), new Double3(half, height, face), request.FrameMaterial);
            place.Cut(new Double3(bar - half, -0.01, -face - 0.01), new Double3(half - bar, height - bar, face + 0.01), null, $"{block.Name}.frame");
        }

        if (request.Leaf)
        {
            // Closed, it is level with the front of the frame. So it can turn about the corner there without hitting it.
            var side = half - bar;
            var leaf = place.Box(block, "leaf", new Double3(-side, 0, face - LeafThickness), new Double3(side, height - bar, face), request.Material);
            context.Set(leaf, new EntityClass("door", PropertyMap.Empty.WithNumber("open", request.Open).WithText("hinge", request.Hinge.ToString().ToLowerInvariant())));
            if (request.Open > 0)
            {
                context.Do("rotate", new
                {
                    Objects = new[] { $"{block.Name}.leaf" }, Axis = LevelAxis.Y,
                    Degrees = request.Hinge == DoorHinge.Left ? -request.Open : request.Open,
                    Pivot = place.ToWorld(new Double3(request.Hinge == DoorHinge.Left ? -side : side, 0, face))
                });
            }
        }

        block.Finish();
    }
}
