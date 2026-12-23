//
// ShapePreview.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using Fluint.Layer.Levels;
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
        var document = documents.Create();
        var session = document.OpenSession("preview", LevelUserKind.Agent);
        var result = editor.ExecuteJson(session, request);
        if (!result.Ok)
        {
            return new ShapePreview([], result.Error is { } error ? $"{error.Message} {error.Hint}".TrimEnd() : "It cannot be built.");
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
}
