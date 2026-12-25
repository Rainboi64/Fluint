//
// SceneDetails.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Scene;

/// <summary>Every corner, line and face of a <see cref="SceneShape" />. That is a lot for something with thousands of boxes, so it is only made when somebody asks.</summary>
/// <param name="Points">All corners, those of the diamonds for entities too.</param>
/// <param name="Edges">Positions in <paramref name="Points" />.</param>
/// <param name="Faces">With corners that are positions in <paramref name="Points" />.</param>
/// <param name="SoftEdges">See <see cref="SceneObject.SoftEdges" />.</param>
/// <param name="Parts">The names of what it consists of, each with the first of its <paramref name="Points" />, in the order of these.</param>
internal sealed record SceneDetails(Vector3[] Points, (int From, int To)[] Edges, SceneFace[] Faces, (Vector3 Left, Vector3 Right)?[]? SoftEdges, (int First, string Name)[] Parts)
{
    public static SceneDetails Of(IReadOnlyList<LevelPiece> pieces, ISolidTriangulator triangulator)
    {
        var (points, edges, faces) = (new List<Vector3>(), new List<(int, int)>(), new List<SceneFace>());
        var parts = new List<(int, string)>();
        List<(Vector3, Vector3)?>? soft = null;
        foreach (var piece in pieces)
        {
            var first = points.Count;
            var part = SceneMesh.Of(piece, 0, triangulator);
            parts.Add((first, piece.Name));
            points.AddRange(part.Points);
            if (part.SoftEdges != null || soft != null)
            {
                soft ??= [.. new (Vector3, Vector3)?[edges.Count]];
                soft.AddRange(part.SoftEdges ?? new (Vector3, Vector3)?[part.Edges.Length]);
            }

            edges.AddRange(part.Edges.Select(edge => (edge.From + first, edge.To + first)));
            faces.AddRange(part.Faces.Select(face => face with { Corners = Array.ConvertAll(face.Corners, corner => corner + first) }));
        }

        return new SceneDetails([.. points], [.. edges], [.. faces], soft?.ToArray(), [.. parts]);
    }
}
