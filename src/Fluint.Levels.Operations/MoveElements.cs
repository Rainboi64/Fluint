//
// MoveElements.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Levels.Operations.Geometry;

namespace Fluint.Levels.Operations;

public sealed class MoveElements : LevelOperation<MoveElementsRequest>
{
    public override string Name => "move_elements";

    public override string Description =>
        "Moves vertices, edges or faces of one solid. Moving a single corner of a box bends the faces around it. They stay single faces; triangulate_faces cuts them if you want that.";

    protected override void Execute(MoveElementsRequest request, IEditContext context)
    {
        var entity = context.Find(request.Object);
        var solid = context.SolidOf(entity);
        var vertices = new HashSet<int>(request.Vertices);
        foreach (var edge in request.Edges)
        {
            if (!solid.Topology.Edges.Contains(edge))
            {
                throw new LevelEditException("unknown_edge", $"{context.Document.NameOf(entity)} has no edge {edge}.",
                    $"Its edges are {string.Join(", ", solid.Topology.Edges.Take(40))}{(solid.Topology.Edges.Length > 40 ? " …" : "")}.");
            }

            vertices.Add(edge.A);
            vertices.Add(edge.B);
        }

        if (request.Faces != null)
        {
            vertices.UnionWith(context.FindFaces(entity, request.Faces).SelectMany(id => solid.Face(id).Vertices));
        }

        if (vertices.Count == 0)
        {
            throw new LevelEditException("nothing_selected", "No vertices, edges or faces were given.");
        }

        solid.CheckVertices(vertices);
        var by = context.Document.PoseOf(entity).DirectionToLocal(context.Snap(request.By));
        context.Set(entity, new SolidShape(SolidEdits.MoveVertices(solid, vertices, by)
            .CheckNotInsideOut(solid, context.Document.NameOf(entity))));
    }
}

internal static class VertexChecks
{
    public static void CheckVertices(this Solid solid, IEnumerable<int> vertices)
    {
        foreach (var id in vertices)
        {
            if (!solid.HasVertex(id))
            {
                throw new LevelEditException("unknown_vertex", $"The solid has no vertex {id}.",
                    $"Its vertices are {string.Join(", ", solid.Vertices.Take(60).Select(vertex => vertex.Id))}{(solid.Vertices.Length > 60 ? " …" : "")}.");
            }
        }
    }
}
