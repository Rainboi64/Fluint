//
// Spin.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;
using Fluint.Levels.Operations.Geometry;

namespace Fluint.Levels.Operations;

/// <summary>A block that is round about a line: an outline turned around it.</summary>
public sealed record SpinRequest : OutlineRequest
{
    [Description("One point of the axis, in metres. The axis lies in the plane of the outline, beside it or on one of its outer lines.")]
    public required Vector3 From
    {
        get;
        init;
    }

    [Description("Another point of the axis. Seen from here, looking back at from, a positive angle turns counter-clockwise.")]
    public required Vector3 To
    {
        get;
        init;
    }

    [Description("How far to turn, in degrees, -360 to 360. 360 is all the way around, with no beginning and no end.")]
    public float Angle
    {
        get;
        init;
    } = 360;

    [Description("In how many steps, 1 to 128, each at most 120 degrees. Chosen for steps of about 15 degrees when left out.")]
    public int? Steps
    {
        get;
        init;
    }
}

public sealed class Spin(ILevelQueries queries) : OutlineOperation<SpinRequest>(queries)
{
    private const float UsualStep = 15;

    public override string Name => "spin";

    public override string Description =>
        "Creates one block by turning an outline, or a face of a block, around an axis: a vase, a wheel, a dome, a ring, or with a smaller angle a bend.";

    protected override void Execute(SpinRequest request, IEditContext context)
    {
        if (!(Math.Abs(request.Angle) is >= 0.1f and <= 360))
        {
            throw new LevelEditException("out_of_range", FormattableString.Invariant($"angle is {request.Angle}."), "Use -360 to 360 degrees, and at least 0.1.");
        }

        if (!PulledOutline.IsPlace(request.From) || !PulledOutline.IsPlace(request.To))
        {
            throw new LevelEditException("out_of_range", "A point of the axis is not a place.", "Use metres as [x, y, z].");
        }

        var steps = request.Steps ?? Math.Max((int)Math.Ceiling(Math.Abs(request.Angle) / UsualStep - 1e-3), 1);
        OperationHelpers.CheckRange("steps", steps, 1, 128);
        if (Math.Abs(request.Angle) / steps > SpunProfile.WidestStep + 1e-3)
        {
            throw new LevelEditException("too_few_steps", FormattableString.Invariant($"{steps} steps are too few to turn by {Math.Abs(request.Angle):0.##} degrees."),
                $"Use at least {(int)Math.Ceiling(Math.Abs(request.Angle) / SpunProfile.WidestStep - 1e-3)}.");
        }

        var profile = ProfileOf(request, context)
            ?? throw new LevelEditException("missing_parameter", "There is nothing to turn.", "Give the outline as points, or a face as object and face.");
        CheckFaces(profile.Loops.Sum(loop => loop.Length) * steps);
        Create(request, context, "spin", SpunProfile.Of(profile, request.From, request.To, request.Angle, steps, request.Material ?? profile.Material ?? ""));
    }
}
