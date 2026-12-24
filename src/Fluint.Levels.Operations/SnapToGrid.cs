//
// SnapToGrid.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.ComponentModel;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Levels.Operations.Geometry;

namespace Fluint.Levels.Operations;

/// <summary>Moves every vertex of solids, and the position of entities, to the nearest grid point.</summary>
public sealed record SnapToGridRequest
{
    [Description("Names or ids of objects. A group stands for everything in it; \"@selection\" for what is selected.")]
    public required IReadOnlyList<string> Objects
    {
        get;
        init;
    }

    [Description("Grid size in metres. The user's own grid when left out.")]
    public float? Size
    {
        get;
        init;
    }
}

public sealed class SnapToGrid : LevelOperation<SnapToGridRequest>
{
    public override string Name => "snap_to_grid";

    public override string Description =>
        "Moves the vertices of solids, and the positions of entities, to the nearest grid points. Repairs shapes that are slightly off.";

    protected override void Execute(SnapToGridRequest request, IEditContext context)
    {
        var size = request.Size ?? context.Session.Grid.Size;
        if (!(size > 0))
        {
            throw new LevelEditException("out_of_range", "size must be more than 0.");
        }

        var grid = new LevelGrid(size, true);
        var objects = context.FindMembers(request.Objects);
        foreach (var entity in objects)
        {
            var pose = context.Document.PoseOf(entity);
            if (!context.Document.TryGetSolid(entity, out var solid))
            {
                context.Place(entity, pose with { Position = grid.SnapPoint(pose.Position) }, objects);
                continue;
            }

            context.Set(entity, new SolidShape(SolidEdits.Rebridge(solid.WithPositions(vertex =>
                pose.ToLocal(grid.SnapPoint(pose.ToWorld(vertex.Position).ToVector3())).ToVector3()))));
        }
    }
}
