//
// CreateArch.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.ComponentModel;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;
using Fluint.Levels.Operations.Geometry;

namespace Fluint.Levels.Operations;

/// <summary>A half-round arch standing on its two feet.</summary>
public sealed record CreateArchRequest
{
    [Description("One corner of the box to fill, in metres as [x, y, z]. X is east, Y up, Z south.")]
    public required Vector3 Min
    {
        get;
        init;
    }

    [Description("The opposite corner, in metres.")]
    public required Vector3 Max
    {
        get;
        init;
    }

    [Description("Width of the band in metres, measured from the outside towards the opening.")]
    public required float Thickness
    {
        get;
        init;
    }

    [Count(2, 128)]
    [Description("Number of straight pieces the curve is made of, 2 to 128.")]
    public int Segments
    {
        get;
        init;
    } = 12;

    [Description("The axis you walk along to pass through it: \"x\" or \"z\".")]
    public LevelAxis Axis
    {
        get;
        init;
    } = LevelAxis.Z;

    [Description("The new object's name, unique in the level. Chosen automatically when left out.")]
    public string? Name
    {
        get;
        init;
    }

    [Description("Material name for all faces, for example \"brick\".")]
    public string Material
    {
        get;
        init;
    } = "";

    [Description("Name or id of the group to put it in. Created when there is none with that name.")]
    public string? Group
    {
        get;
        init;
    }
}

public sealed class CreateArch : LevelOperation<CreateArchRequest>
{
    public override string Name => "create_arch";

    public override string Description =>
        "Creates a half-round arch that fills the box between two corners and stands on its two feet.";

    protected override void Execute(CreateArchRequest request, IEditContext context)
    {
        OperationHelpers.CheckRange("segments", request.Segments, 2, 128);
        if (request.Axis == LevelAxis.Y)
        {
            throw new LevelEditException("out_of_range", "axis is y, but an arch stands upright.",
                "Use x or z: the direction you walk through it.");
        }

        var box = context.SnapBox(request.Min, request.Max);
        var widest = Math.Min((request.Axis == LevelAxis.Z ? box.Size.X : box.Size.Z) / 2, box.Size.Y);
        if (!(request.Thickness > 0.001f) || request.Thickness > widest - 0.001f)
        {
            throw new LevelEditException("out_of_range",
                FormattableString.Invariant($"thickness is {request.Thickness} m, which leaves no opening."),
                FormattableString.Invariant($"Use more than 0 and less than {widest:0.####}: half the width and the height are the limits."));
        }

        var shape = SolidShapes.Arch(box, request.Axis, request.Thickness, request.Segments, request.Material);
        context.PutInGroup(context.CreateSolid(request.Name, "arch", shape), request.Group);
    }
}
