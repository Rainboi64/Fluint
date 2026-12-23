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

public sealed class MoveElements(ILevelQueries queries) : LevelOperation<MoveElementsRequest>
{
    // In cubic metres.
    private const double Flat = 1e-9;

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
        var name = context.Document.NameOf(entity);
        var moved = SolidEdits.MoveVertices(solid, vertices, by).CheckNotInsideOut(solid, name);
        CheckNotCollapsed(solid, moved, name);
        context.Set(entity, new SolidShape(moved));
    }

    // What was wrong before may stay wrong: moving corners is also how a broken solid is repaired.
    private void CheckNotCollapsed(Solid before, Solid after, string name)
    {
        var (old, now) = (queries.Validate(before), queries.Validate(after));
        if (now.Volume < Flat && !(old.Volume < Flat))
        {
            throw new LevelEditException("collapsed", $"{name} would be flat, without any volume.", "Use a smaller distance.");
        }

        if (IsWorse(SolidProblemKind.Degenerate))
        {
            throw new LevelEditException("collapsed", $"{name} would collapse: corners would meet, or a face would have no area.", "Use a smaller distance.");
        }

        if (IsWorse(SolidProblemKind.SelfCrossing))
        {
            throw new LevelEditException("crosses_itself", $"The outline of a face of {name} would cross itself.", "Use a smaller distance.");
        }

        bool IsWorse(SolidProblemKind kind)
        {
            return FacesWith(now, kind) > FacesWith(old, kind);
        }

        static int FacesWith(SolidReport report, SolidProblemKind kind)
        {
            return report.Problems.Where(problem => problem.Kind == kind).Sum(problem => problem.Faces?.Length ?? 0);
        }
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
