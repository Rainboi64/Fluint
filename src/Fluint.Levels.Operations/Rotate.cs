//
// Rotate.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Operations;

public sealed class Rotate : LevelOperation<RotateRequest>
{
    public override string Name => "rotate";

    public override string Description =>
        "Turns objects about an axis through a point.";

    protected override void Execute(RotateRequest request, IEditContext context)
    {
        if (!float.IsFinite(request.Degrees))
        {
            throw new LevelEditException("out_of_range", "degrees is not a number.");
        }

        var objects = context.FindMembers(request.Objects);
        Double3 pivot = request.Pivot ?? context.MiddleOf(objects);
        var turn = Pose.About(request.Axis, request.Degrees);
        var ends = new JointEnds(context, objects, point => Pose.Rotate(turn, point - pivot) + pivot);
        foreach (var entity in objects)
        {
            var pose = context.Document.PoseOf(entity);
            context.Place(entity, new Pose((Pose.Rotate(turn, pose.Position - pivot) + pivot).ToVector3(),
                Quaternion.Normalize(turn * pose.Rotation)), objects);
        }

        ends.Keep();
    }
}
