//
// SceneShape.cs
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

/// <summary>What is in a prefab, in the form that views need and relative to the prefab's origin. All its copies share it.</summary>
/// <param name="Points">All corners, those of the diamonds for entities too.</param>
/// <param name="Core">The same without the diamonds, for which there is only the middle. The size of the prefab goes by these.</param>
/// <param name="Edges">Positions in <paramref name="Points" />.</param>
/// <param name="Faces">With corners that are positions in <paramref name="Points" />.</param>
/// <param name="Parts">The names of what it consists of, each with the first of its <paramref name="Points" />, in the order of these.</param>
internal sealed record SceneShape(Vector3[] Points, Vector3[] Core, (int From, int To)[] Edges, SceneFace[] Faces, (int First, string Name)[] Parts)
{
    public static readonly SceneShape Nothing = new([], [], [], [], []);

    public static SceneShape Of(PrefabContent content, ISolidTriangulator triangulator)
    {
        var (points, core, edges, faces) = (new List<Vector3>(), new List<Vector3>(), new List<(int, int)>(), new List<SceneFace>());
        var parts = new List<(int, string)>();
        var hasMarkers = false;
        foreach (var piece in content.Pieces.Where(piece => !piece.IsHidden))
        {
            var part = new SceneObject { Id = piece.Id, Entity = default };
            part.Update(piece.Solid != null ? LevelObjectKind.Solid : LevelObjectKind.Entity, piece.Solid, piece.Pose, triangulator);
            var first = points.Count;
            parts.Add((first, piece.Name));
            var isMarker = piece.Role != null;
            hasMarkers |= piece.Solid == null;
            points.AddRange(part.Points);
            core.AddRange(piece.Solid != null ? part.Points : [piece.Pose.Position]);
            edges.AddRange(part.Edges.Select(edge => (edge.From + first, edge.To + first)));
            faces.AddRange(part.Faces.Select(face => face with { Corners = Array.ConvertAll(face.Corners, corner => corner + first), IsMarker = isMarker,
                Skin = face.Skin with { Pose = piece.TexturePose } }));
        }

        var all = points.ToArray();
        return new SceneShape(all, hasMarkers ? [.. core] : all, [.. edges], [.. faces], [.. parts]);
    }
}
