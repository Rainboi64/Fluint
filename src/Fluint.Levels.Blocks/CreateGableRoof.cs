//
// CreateGableRoof.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Blocks;

public enum RoofRidge
{
    /// <summary>Along the longer side.</summary>
    Longer,
    EastWest,
    NorthSouth
}

public sealed record CreateGableRoofRequest
{
    [Description("Name or id of what to cover, such as a house: the roof fits the box around its highest solids. Or give min and max.")]
    public string? Over
    {
        get;
        init;
    }

    [Description("Without over: one corner of the rectangle to cover, in metres as [x, y, z]. The roof starts at the higher y of both corners: the top of the walls.")]
    public Vector3? Min
    {
        get;
        init;
    }

    [Description("Without over: the opposite corner.")]
    public Vector3? Max
    {
        get;
        init;
    }

    [Description("How steep it is, 5 to 75 degrees.")]
    public float Pitch
    {
        get;
        init;
    } = 35;

    [Description("How high the ridge is above the top of the walls, in metres, measured on the underside. Instead of pitch.")]
    public float? Rise
    {
        get;
        init;
    }

    [Description("How far it reaches past the walls on all sides, in metres.")]
    public float Overhang
    {
        get;
        init;
    } = 0.4f;

    [Description("Thickness of the roof in metres.")]
    public float Thickness
    {
        get;
        init;
    } = 0.15f;

    [Description("Which way the ridge runs.")]
    public RoofRidge Ridge
    {
        get;
        init;
    }

    [Description("Thickness of the triangular walls under both ends, in metres. 0 leaves them open.")]
    public float GableThickness
    {
        get;
        init;
    } = 0.2f;

    [Description("Material of the roof.")]
    public string Material
    {
        get;
        init;
    } = "roof tiles";

    [Description("Material of the triangular walls.")]
    public string GableMaterial
    {
        get;
        init;
    } = "plaster";

    [Description("The new group's name, unique in the level. Chosen automatically when left out, for example \"house.roof\".")]
    public string? Name
    {
        get;
        init;
    }

    [Description("Name or id of the group to put it in. When left out, the group named with over.")]
    public string? Group
    {
        get;
        init;
    }
}

public sealed class CreateGableRoof : LevelOperation<CreateGableRoofRequest>
{
    public override string Name => "create_gable_roof";

    public override string Description =>
        "Creates a roof with two slopes that meet in a ridge, over a rectangle or on top of a building, with the triangular walls under its ends.";

    protected override void Execute(CreateGableRoofRequest request, IEditContext context)
    {
        Requirements.Check("overhang", request.Overhang, 0, 10);
        Requirements.Check("thickness", request.Thickness, 0.01, 5);

        var (box, covered) = Rectangle(request, context);
        var (x, z, eaves) = ((double)box.Size.X, (double)box.Size.Z, (double)box.Max.Y);
        if (Math.Min(x, z) < 0.1)
        {
            throw new LevelEditException("invalid_size", FormattableString.Invariant($"The rectangle is {x:0.###} by {z:0.###} m."),
                "The two corners must differ in x and in z.");
        }

        var alongX = request.Ridge == RoofRidge.EastWest || (request.Ridge == RoofRidge.Longer && x >= z);
        var (length, half) = alongX ? (x, z / 2) : (z, x / 2);
        Requirements.Check("gable_thickness", request.GableThickness, 0, length / 2);

        var pitch = request.Rise is { } rise ? (float)(Math.Atan2(rise, half) * 180 / Math.PI) : request.Pitch;
        if (request.Rise == null)
        {
            Requirements.Check("pitch", pitch, 5, 75, " degrees");
        }
        else
        {
            Requirements.Check("rise", request.Rise.Value, half * 0.02, half * 5);
        }

        // Seen from an end. The underside starts at the outer edge of the walls' top, so the roof rests on them.
        var (sin, cos) = Math.SinCos(pitch * Math.PI / 180);
        var slope = sin / cos;
        double over = request.Overhang;
        var up = request.Thickness / cos; // How thick it is measured straight up.
        var (low, high) = (eaves - over * slope, eaves + half * slope);
        Double2[] slopes =
        [
            new(-half - over, low), new(0, high), new(half + over, low),
            new(half + over, low + up), new(0, high + up), new(-half - over, low + up)
        ];

        var beside = covered is { } target && context.Document.KindOf(target) != LevelObjectKind.Group ? covered : null;
        var group = request.Group ?? (covered is { } whole && beside == null ? context.Document.NameOf(whole) : null);
        var block = Block.Start(context, request.Name, group, beside, "roof");
        block.Add("slopes", Prism(slopes, -length / 2 - over, length / 2 + over, request.Material));
        if (request.GableThickness > 0)
        {
            Double2[] triangle = [new(-half, eaves), new(half, eaves), new(0, high)];
            block.Add(alongX ? "gable-west" : "gable-north", Prism(triangle, -length / 2, request.GableThickness - length / 2, request.GableMaterial));
            block.Add(alongX ? "gable-east" : "gable-south", Prism(triangle, length / 2 - request.GableThickness, length / 2, request.GableMaterial));
        }

        block.Finish();

        // Pulls an outline along the ridge.
        Solid Prism(Double2[] outline, double from, double to, string material)
        {
            var builder = new SolidBuilder { Material = material };
            var near = outline.Select(point => builder.AddVertex(Place(point, from))).ToArray();
            var far = outline.Select(point => builder.AddVertex(Place(point, to))).ToArray();
            builder.AddFace(near.Reverse().ToArray());
            builder.AddFace(far);
            for (var i = 0; i < outline.Length; i++)
            {
                var next = (i + 1) % outline.Length;
                builder.AddFace(near[i], near[next], far[next], far[i]);
            }

            return builder.Build();
        }

        Double3 Place(Double2 point, double along)
        {
            Double3 middle = box.Center;
            return alongX ? new Double3(middle.X + along, point.Y, middle.Z + point.X) : new Double3(middle.X + point.X, point.Y, middle.Z + along);
        }
    }

    private static (LevelBounds Box, Entity? Covered) Rectangle(CreateGableRoofRequest request, IEditContext context)
    {
        if (request.Over == null)
        {
            return request is { Min: { } min, Max: { } max }
                ? (LevelBounds.FromCorners(context.Snap(min), context.Snap(max)), null)
                : throw new LevelEditException("missing_parameter", "create_gable_roof needs over, or min and max.",
                    "over is the name of what to cover, for example \"house\".");
        }

        // Only what reaches the top. A sill or steps further down should not make the roof wider.
        var solids = context.FindSolids([request.Over]).Select(entity => context.Document.BoundsOf(entity)!.Value).ToList();
        var top = solids.Max(bounds => bounds.Max.Y);
        var box = solids.Where(bounds => bounds.Max.Y > top - 0.01f).Aggregate((a, b) => a.Union(b));
        return (box, context.Find(request.Over));
    }
}
