//
// Divide.cs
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

/// <summary>Divides the surface of solids by a grid. Each stays one solid.</summary>
public sealed record DivideRequest
{
    /// <summary>In one direction.</summary>
    public const int Most = 32;

    [Description("Names or ids of objects. A group stands for everything in it; \"@selection\" for what is selected, \"@created\" for what the steps before in the same list have made.")]
    public required IReadOnlyList<string> Objects
    {
        get;
        init;
    }

    [Description("Into how many equal parts, 1 to 32: one number for all directions, or three, such as [4, 1, 2] for the x, y and z axis of the object.")]
    public required IReadOnlyList<int> Parts
    {
        get;
        init;
    }

    [Description("Three other directions in the world to count along, for a block that lies on a slope.")]
    public IReadOnlyList<Vector3>? Along
    {
        get;
        init;
    }
}

public sealed class Divide : LevelOperation<DivideRequest>
{
    public override string Name => "divide";

    public override string Description =>
        "Divides the surface of solids by a grid, so that there are corners in the middle of their sides to move. The shape stays, and each stays one solid. "
        + "A box in 4 parts has 98 corners. To cut a solid into several ones, use clip.";

    protected override void Execute(DivideRequest request, IEditContext context)
    {
        if (request.Parts.Count is not (1 or 3))
        {
            throw new LevelEditException("invalid_parts", $"parts has {request.Parts.Count} numbers.", "Use one number for all directions, or three.");
        }

        foreach (var parts in request.Parts)
        {
            OperationHelpers.CheckRange("parts", parts, 1, DivideRequest.Most);
        }

        if (request.Along is { } along && (along.Count != 3 || along.Any(way => way.Length() < 1e-6f)))
        {
            throw new LevelEditException("no_direction", "along needs three directions.", "For example [[1, 0, 0], [0, 1, 0], [0, 0, 1]].");
        }

        foreach (var entity in context.FindSolids(request.Objects))
        {
            var (solid, name, pose) = (context.SolidOf(entity), context.Document.NameOf(entity), context.Document.PoseOf(entity));
            var divided = SolidDivider.Divide(solid, Enumerable.Range(0, 3).Select(i => (WayOf(pose, i), request.Parts[request.Parts.Count == 1 ? 0 : i])), name);
            if (ReferenceEquals(divided, solid))
            {
                continue;
            }

            if (solid.Topology.IsClosed && !divided.Topology.IsClosed)
            {
                throw new LevelEditException("cannot_divide", $"{name} cannot be divided cleanly; its surface passes through itself.",
                    "Undo the last changes to its faces, or build it from simpler blocks.");
            }

            context.Set(entity, new SolidShape(divided));
        }

        Double3 WayOf(Pose pose, int axis)
        {
            return request.Along == null ? (Double3)((LevelAxis)axis).ToVector() : pose.DirectionToLocal(request.Along[axis]).Normalized();
        }
    }
}
