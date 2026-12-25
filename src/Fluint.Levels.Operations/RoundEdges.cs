//
// RoundEdges.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;

namespace Fluint.Levels.Operations;

public sealed class RoundEdges(ISolidRounder rounder) : LevelOperation<RoundEdgesRequest>
{
    public override string Name => RoundEdgesRequest.Operation;

    public override string Description =>
        "Rounds edges of one solid, or bevels them with steps 1: single edges, all around faces, or all there are. Outer edges get thinner, inner ones are filled up. The faces keep their ids, materials and images; the edges are gone.";

    protected override void Execute(RoundEdgesRequest request, IEditContext context)
    {
        var entity = context.Find(request.Object);
        var solid = context.SolidOf(entity);
        var name = context.Document.NameOf(entity);
        if (!float.IsFinite(request.Size) || request.Size < 0.001f)
        {
            throw new LevelEditException("out_of_range", "size must be at least 0.001.", "It is the radius in metres.");
        }

        OperationHelpers.CheckRange("steps", request.Steps, 1, ISolidRounder.MostSteps);
        foreach (var edge in request.Edges)
        {
            if (!solid.Topology.Edges.Contains(edge))
            {
                throw ElementOperations.UnknownEdge(solid, name, edge);
            }
        }

        var faces = request.Faces == null ? [] : context.FindFaces(entity, request.Faces);
        var result = rounder.Round(solid, RoundEdgesRequest.EdgesOf(solid, request.Edges, faces), request.Size, request.Steps, request.Material);
        if (result.Size < request.Size - 1e-6)
        {
            context.Warn(FormattableString.Invariant($"{request.Size:0.####} m does not fit at {name}. {result.Size:0.####} m is the largest size that does, so the edges have that."));
        }

        context.Set(entity, new SolidShape(result.Solid));
    }
}
