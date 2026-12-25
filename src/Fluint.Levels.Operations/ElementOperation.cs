//
// ElementOperation.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Levels.Operations.Geometry;

namespace Fluint.Levels.Operations;

/// <summary>Where every chosen vertex goes.</summary>
/// <param name="Map">From a position in the world to another one.</param>
/// <param name="Mirrors">Whether left becomes right.</param>
public readonly record struct ElementMap(Func<Double3, Double3> Map, bool Mirrors = false);

/// <summary>
///     An operation that puts vertices, edges or faces of one solid somewhere else: which vertices are meant, the way from
///     world to solid and back, and what is refused are the same for all of them.
/// </summary>
public abstract class ElementOperation<TRequest>(ILevelQueries queries, ISolidTriangulator triangulator)
    : LevelOperation<TRequest> where TRequest : ElementsRequest
{
    /// <param name="request">What was asked for.</param>
    /// <param name="context">The edit.</param>
    /// <param name="box">The box around the chosen vertices in the world. Its middle is the usual pivot.</param>
    protected abstract ElementMap MapOf(TRequest request, IEditContext context, LevelBounds box);

    protected sealed override void Execute(TRequest request, IEditContext context)
    {
        var entity = context.Find(request.Object);
        var solid = context.SolidOf(entity);
        var vertices = VerticesOf(request, context, entity, solid);
        var pose = context.Document.PoseOf(entity);
        var box = LevelBounds.Around(vertices.Select(id => pose.ToWorld(solid.Position(id)).ToVector3()))!.Value;
        var (map, mirrors) = MapOf(request, context, box);
        var moved = SolidEdits.MapVertices(solid, vertices, point => pose.ToLocal(map(pose.ToWorld(point))));
        if (mirrors && vertices.Count == solid.Vertices.Length)
        {
            moved = moved.Reversed(solid.Orientation); // A mirrored solid as a whole has its faces the wrong way round.
        }

        context.Set(entity, new SolidShape(moved.CheckEdit(solid, context.Document.NameOf(entity), queries, triangulator)));
    }

    private static HashSet<int> VerticesOf(TRequest request, IEditContext context, Entity entity, Solid solid)
    {
        var vertices = new HashSet<int>(request.Vertices);
        foreach (var edge in request.Edges)
        {
            if (!solid.Topology.Edges.Contains(edge))
            {
                throw ElementOperations.UnknownEdge(solid, context.Document.NameOf(entity), edge);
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
        return vertices;
    }
}

internal static class ElementOperations
{
    /// <summary>What to say when somebody names an edge that is not there.</summary>
    public static LevelEditException UnknownEdge(Solid solid, string name, SolidEdge edge)
    {
        return new LevelEditException("unknown_edge", $"{name} has no edge {edge}.",
            $"Its edges are {string.Join(", ", solid.Topology.Edges.Take(40))}{(solid.Topology.Edges.Length > 40 ? " …" : "")}.");
    }
}
