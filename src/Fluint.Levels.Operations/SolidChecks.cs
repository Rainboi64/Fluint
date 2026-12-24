//
// SolidChecks.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Levels.Operations.Geometry;

namespace Fluint.Levels.Operations;

/// <summary>What no edit of vertices, edges and faces may do to a solid. All operations on them share it.</summary>
/// <remarks>What was wrong before may stay wrong: moving corners is also how a broken solid is repaired.</remarks>
internal static class SolidChecks
{
    // In cubic metres.
    private const double Flat = 1e-9;

    private const string Less = "Use a smaller amount.";

    /// <returns>The solid.</returns>
    /// <exception cref="LevelEditException">The edit would flatten it, let it cross itself or turn it inside out.</exception>
    public static Solid CheckEdit(this Solid after, Solid before, string name, ILevelQueries queries, ISolidTriangulator triangulator)
    {
        after.CheckNotInsideOut(before, name);
        var (old, now) = (queries.Validate(before), queries.Validate(after));
        if (now.Volume < Flat && !(old.Volume < Flat))
        {
            throw new LevelEditException("collapsed", $"{name} would be flat, without any volume.", Less);
        }

        if (IsWorse(SolidProblemKind.Degenerate))
        {
            throw new LevelEditException("collapsed", $"{name} would collapse: corners would meet, or a face would have no area.", Less);
        }

        if (IsWorse(SolidProblemKind.SelfCrossing))
        {
            throw new LevelEditException("crosses_itself", $"The outline of a face of {name} would cross itself.", Less);
        }

        var changed = SurfaceCrossings.Changed(before, after);
        var crossings = SurfaceCrossings.Count(after, changed, triangulator);
        if (crossings > 0 && crossings > SurfaceCrossings.Count(before, changed, triangulator))
        {
            throw new LevelEditException("crosses_itself", $"{name} would touch or go through itself.", Less);
        }

        return after;

        bool IsWorse(SolidProblemKind kind)
        {
            return FacesWith(now, kind) > FacesWith(old, kind);
        }

        static int FacesWith(SolidReport report, SolidProblemKind kind)
        {
            return report.Problems.Where(problem => problem.Kind == kind).Sum(problem => problem.Faces?.Length ?? 0);
        }
    }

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
