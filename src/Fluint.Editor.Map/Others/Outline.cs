//
// Outline.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Others;

/// <summary>The lines around an object, to draw over the finished picture of a view.</summary>
/// <param name="Points">Their ends.</param>
/// <param name="Edges">The lines.</param>
/// <param name="Soft">See <see cref="SceneObject.SoftEdges" />.</param>
internal readonly record struct Outline(Vector3[] Points, (int From, int To)[] Edges, (Vector3 Left, Vector3 Right)?[]? Soft = null)
{
    // Somebody took or built a whole house at once: then there is only one box, around all of it.
    private const int MostLines = 1500;

    private static readonly (int From, int To)[] BoxEdges =
        [(0, 1), (2, 3), (4, 5), (6, 7), (0, 2), (1, 3), (4, 6), (5, 7), (0, 4), (1, 5), (2, 6), (3, 7)];

    /// <summary>Around these objects, and around everything in those that are groups.</summary>
    public static IReadOnlyList<Outline> Of(MapScene scene, HashSet<StableId> ids)
    {
        var items = scene.Shown.Where(item => item is { HasGeometry: true, IsHidden: false } && scene.IsIn(item, ids)).ToList();
        if (items.Sum(item => item.Shape == null ? item.Edges.Length : BoxEdges.Length) > MostLines)
        {
            return [new Outline(items.Select(item => item.DrawnBounds).Aggregate((all, one) => all.Union(one)).Corners(), BoxEdges)];
        }

        // The lines of a tree would be thousands, so a copy or something living has a box.
        return [.. items.Select(item => item.Shape == null ? new Outline(item.Points, item.Edges, item.SoftEdges) : new Outline(item.DrawnBounds.Corners(), BoxEdges))];
    }

    /// <summary>Without what the view has cut away.</summary>
    public void Draw(IMapPainter painter, CanvasColor color, float width)
    {
        var section = painter.View.Section;
        for (var i = 0; i < Edges.Length; i++)
        {
            var (from, to) = (Points[Edges[i].From], Points[Edges[i].To]);
            if (Soft?[i] is var (left, right) && Sees(painter.View, from, left) == Sees(painter.View, from, right))
            {
                continue; // Something round goes on here.
            }

            if (section?.Clip(ref from, ref to) != false)
            {
                painter.Line(from, to, color, width);
            }
        }

        static bool Sees(MapView view, Vector3 at, Vector3 normal)
        {
            return Vector3.Dot(normal, view.IsFlat ? -view.Forward : view.Camera.Position - at) > 0;
        }
    }
}
