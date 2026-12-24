//
// ShapePreview.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Tools;

/// <summary>The lines of a shape that is not built yet.</summary>
/// <param name="Lines">In the world.</param>
/// <param name="Problem">Why it cannot be built, or null.</param>
public sealed record ShapePreview(IReadOnlyList<(Vector3 From, Vector3 To)> Lines, string? Problem)
{
    /// <summary>
    ///     Builds it for real, but in an empty document of its own. So the preview is exactly what will come out, also for
    ///     shapes from other modules, and nobody else sees a half-finished block.
    /// </summary>
    public static ShapePreview Of(ILevelDocuments documents, ILevelEditor editor, string request)
    {
        var (document, problem) = Build(documents, editor, request);
        if (problem != null)
        {
            return new ShapePreview([], problem);
        }

        var lines = new List<(Vector3, Vector3)>();
        foreach (var entity in document.Objects())
        {
            if (!document.TryGetSolid(entity, out var solid))
            {
                continue;
            }

            var pose = document.PoseOf(entity);
            foreach (var edge in solid.Topology.Edges)
            {
                lines.Add((pose.ToWorld(solid.Position(edge.A)).ToVector3(), pose.ToWorld(solid.Position(edge.B)).ToVector3()));
            }
        }

        return new ShapePreview(lines, null);
    }

    /// <summary>
    ///     The outline of a shape that is the same all the way in one direction, such as a cylinder, so that a hole of that shape can be
    ///     cut. Null for all others.
    /// </summary>
    public static IReadOnlyList<Vector3>? OutlineOf(ILevelDocuments documents, ILevelEditor editor, string request, Vector3 direction)
    {
        var (document, problem) = Build(documents, editor, request);
        if (problem != null || document.Objects().Where(entity => document.TryGetSolid(entity, out _)).ToList() is not [var only])
        {
            return null;
        }

        document.TryGetSolid(only, out var solid);
        var pose = document.PoseOf(only);
        SolidFace? end = null;
        foreach (var face in solid!.Faces)
        {
            var towards = Double3.Dot(pose.DirectionToWorld(solid.Normal(face)), direction);
            if (towards > 0.9999 && end == null && solid.Loops(face).Length == 1)
            {
                end = face;
            }
            else if (towards > 1e-3 || towards is < -1e-3 and > -0.9999)
            {
                return null;
            }
        }

        return end == null ? null : [.. solid.Corners(end).Select(corner => pose.ToWorld(corner).ToVector3())];
    }

    private static (LevelDocument Document, string? Problem) Build(ILevelDocuments documents, ILevelEditor editor, string request)
    {
        var document = documents.Create();
        var result = editor.ExecuteJson(document.OpenSession("preview", LevelUserKind.Agent), request);
        return (document, result.Ok ? null : result.Error is { } error ? $"{error.Message} {error.Hint}".TrimEnd() : "It cannot be built.");
    }
}
