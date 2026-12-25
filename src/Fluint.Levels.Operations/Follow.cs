//
// Follow.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;
using Fluint.Levels.Operations.Geometry;

namespace Fluint.Levels.Operations;

/// <summary>A block that goes along a line: a pipe, or any outline pulled along it.</summary>
public sealed record FollowRequest : OutlineRequest
{
    [Description("The line to go along: points in order, in metres as [x, y, z]. A bend is many short pieces. Taken as they are, without the grid.")]
    public required IReadOnlyList<Vector3> Path
    {
        get;
        init;
    }

    [Description("Whether the line goes on from the last point to the first. Also when both are the same.")]
    public bool Closed
    {
        get;
        init;
    }

    [Description("For a pipe, instead of an outline: how far its corners are from the line, in metres.")]
    public float? Radius
    {
        get;
        init;
    }

    [Description("With radius: how many sides the pipe has, 3 to 128. 4 is a square duct.")]
    public int Sides
    {
        get;
        init;
    } = 16;

    [Description("The outline stays where it is, and the line shows the way from there. When false, it is put at the beginning of the line and square to it, upright as it was drawn.")]
    public bool Stay
    {
        get;
        init;
    }

    [Description("For an outline: its size along the line, 0.01 to 100. 2 is twice as large as given. It grows from the point that is on the line.")]
    public float Scale
    {
        get;
        init;
    } = 1;

    [Description("For an outline that does not stay: the point of its plane that runs on the line. Its middle when left out.")]
    public Vector3? On
    {
        get;
        init;
    }
}

public sealed class Follow(ILevelQueries queries, ISolidTriangulator triangulator) : OutlineOperation<FollowRequest>(queries)
{
    public override string Name => "follow";

    public override string Description =>
        "Creates one block by pulling an outline, a face of a block, or a round pipe of a given radius along a line with corners and bends: pipes, rails, cables, cornices. "
        + "The line can be closed. Corners are mitred, and nothing twists.";

    protected override void Execute(FollowRequest request, IEditContext context)
    {
        var line = FollowedLine.Of(request.Path, request.Closed);
        var profile = ProfileOf(request, context);
        if (request.Radius is { } radius)
        {
            if (profile != null || request.Stay || request.On != null || request.Scale != 1)
            {
                throw new LevelEditException("missing_parameter", "It is not clear what goes along the line.", "Give either a radius, for a pipe, or an outline as points or as object and face. stay, on and scale only go with an outline.");
            }

            if (!(radius is >= 0.001f and <= 1000))
            {
                throw new LevelEditException("out_of_range", FormattableString.Invariant($"radius is {radius}."), "Use metres, 0.001 to 1000.");
            }

            OperationHelpers.CheckRange("sides", request.Sides, 3, 128);
            var (right, up) = line.Frame();
            profile = Profile.Round(line.Start, right, up, radius, request.Sides);
        }
        else if (profile == null)
        {
            throw new LevelEditException("missing_parameter", "There is nothing to pull along the line.", "Give a radius for a pipe, the outline as points, or a face as object and face.");
        }
        else if (!request.Stay)
        {
            Double3 on = request.On ?? profile.Middle.ToVector3();
            if (request.On is { } given && (!PulledOutline.IsPlace(given) || Math.Abs(Double3.Dot(on - profile.Loops[0][0], profile.Normal)) > 2e-3))
            {
                throw new LevelEditException("not_flat", "\"on\" is not in the plane of the outline.", "Give a point of that plane, for example a corner of the outline.");
            }

            profile = line.Stand(profile, on);
        }

        if (!(request.Scale is >= 0.01f and <= 100))
        {
            throw new LevelEditException("out_of_range", FormattableString.Invariant($"scale is {request.Scale}."), "Use 0.01 to 100.");
        }

        profile = request.Scale == 1 ? profile : profile.Scaled(line.Start, request.Scale);
        CheckFaces(profile.Loops.Sum(loop => loop.Length) * request.Path.Count);
        Create(request, context, request.Radius != null ? "pipe" : "follow", line.Pull(profile, request.Material ?? profile.Material ?? "", triangulator, request.Radius));
    }
}
