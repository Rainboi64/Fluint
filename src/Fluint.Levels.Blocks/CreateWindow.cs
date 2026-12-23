//
// CreateWindow.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.ComponentModel;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Blocks;

public sealed record CreateWindowRequest
{
    [Description("Name or id of the wall: a solid, not a group.")]
    public required string Wall
    {
        get;
        init;
    }

    [Description("A point near the middle of the window, in metres as [x, y, z]. It is moved to the middle of the wall; its height does not matter, see sill_height.")]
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
    } = 1.2f;

    [Description("Height of the hole in the wall, in metres.")]
    public float Height
    {
        get;
        init;
    } = 1.2f;

    [Description("How high above the floor the window starts, in metres.")]
    public float SillHeight
    {
        get;
        init;
    } = 0.9f;

    [Description("Height (y) of the floor. The bottom of the wall when left out.")]
    public float? Floor
    {
        get;
        init;
    }

    [Description("The side the sill is on. Away from the middle of the wall's group when left out.")]
    public HorizontalDirection? Outside
    {
        get;
        init;
    }

    [Description("How far the sill stands out of the wall, in metres. 0 for none.")]
    public float SillDepth
    {
        get;
        init;
    } = 0.12f;

    [Description("Width of the frame's bars in metres. 0 for no frame.")]
    public float FrameWidth
    {
        get;
        init;
    } = 0.05f;

    [Description("Material of the pane. \"\" leaves the pane out.")]
    public string Material
    {
        get;
        init;
    } = "glass";

    [Description("Material of the frame and the sill.")]
    public string FrameMaterial
    {
        get;
        init;
    } = "white wood";

    [Description("The new group's name, unique in the level. Chosen automatically when left out, for example \"house.window\".")]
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

public sealed class CreateWindow : LevelOperation<CreateWindowRequest>
{
    private const double PaneThickness = 0.02;
    private const double SillThickness = 0.04;

    public override string Name => "create_window";

    public override string Description =>
        "Puts a window into a wall: cuts the opening and adds a frame, a pane and a sill outside, as a group.";

    protected override void Execute(CreateWindowRequest request, IEditContext context)
    {
        Requirements.Check("width", request.Width, 0.1, 20);
        Requirements.Check("height", request.Height, 0.1, 20);
        Requirements.Check("sill_height", request.SillHeight, 0, 100);
        Requirements.Check("sill_depth", request.SillDepth, 0, 2);
        Requirements.Check("frame_width", request.FrameWidth, 0, System.Math.Min(request.Width, request.Height) / 4);

        var wall = context.Find(request.Wall);
        var place = WallPlace.Find(context, wall, context.Snap(request.At), request.Floor, request.SillHeight, request.Width, request.Height,
            request.Outside);
        var (half, height, deep) = (request.Width / 2.0, (double)request.Height, place.Thickness / 2);
        place.Cut(new Double3(-half, 0, -deep - 0.01), new Double3(half, height, deep + 0.01), null);

        var block = Block.Start(context, request.Name, request.Group, wall, "window");
        double bar = request.FrameWidth;
        if (bar > 0)
        {
            var face = deep + CreateDoor.Proud;
            place.Box(block, "frame", new Double3(-half, 0, -face), new Double3(half, height, face), request.FrameMaterial);
            place.Cut(new Double3(bar - half, bar, -face - 0.01), new Double3(half - bar, height - bar, face + 0.01), null, $"{block.Name}.frame");
        }

        if (request.Material.Length > 0)
        {
            var pane = System.Math.Min(PaneThickness, place.Thickness) / 2;
            place.Box(block, "pane", new Double3(bar - half, bar, -pane), new Double3(half - bar, height - bar, pane), request.Material);
        }

        // Below the opening and against the wall, a little wider, so that the rain drips off beside the window. There is no
        // room for one when the window starts at the floor.
        if (request.SillDepth > 0 && request.SillHeight >= SillThickness)
        {
            place.Box(block, "sill", new Double3(-half - 0.05, -SillThickness, deep), new Double3(half + 0.05, 0, deep + request.SillDepth),
                request.FrameMaterial);
        }

        block.Finish();
    }
}
