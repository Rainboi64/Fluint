//
// Marks.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Others;

/// <summary>What somebody else has just changed glows for a moment in their colour.</summary>
/// <remarks>As lines over the picture, so the level is not drawn again in every frame while a glow fades.</remarks>
internal sealed class Marks(MapController map)
{
    // Somebody built a whole house at once: then only one box glows, around all of it.
    private const int MostLines = 1500;

    private static readonly (int From, int To)[] BoxEdges =
        [(0, 1), (2, 3), (4, 5), (6, 7), (0, 2), (1, 3), (4, 6), (5, 7), (0, 4), (1, 5), (2, 6), (3, 7)];

    // Who changed it last, and when.
    private readonly Dictionary<StableId, (Somebody By, long Time)> _changed = [];
    private readonly List<(Somebody By, long Time, Vector3[] Points, (int From, int To)[] Edges)> _shapes = [];
    private bool _isNew;
    private (LevelDocument? Document, int Version) _scene;

    /// <summary>How many things glow. For tests.</summary>
    internal int Count => _shapes.Count;

    /// <summary>Takes over what somebody has changed.</summary>
    public void Add(Somebody by)
    {
        foreach (var touch in by.Session.Work.Changed)
        {
            if (!_changed.TryGetValue(touch.Object, out var known) || touch.Time > known.Time)
            {
                _changed[touch.Object] = (by, touch.Time);
                _isNew = true;
            }
        }
    }

    public void Update(long now)
    {
        if (_changed.Count == 0)
        {
            return;
        }

        foreach (var (id, change) in _changed)
        {
            if (now - change.Time >= OthersHere.Glow)
            {
                _changed.Remove(id);
                _isNew = true;
            }
        }

        var scene = (map.Scene.Document, map.Scene.Version);
        if (!_isNew && scene == _scene)
        {
            return;
        }

        (_isNew, _scene) = (false, scene);
        _shapes.Clear();
        foreach (var change in _changed.GroupBy(change => change.Value))
        {
            var ids = change.Select(entry => entry.Key).ToHashSet();
            var items = map.Scene.Objects.Where(item => item is { HasGeometry: true, IsHidden: false } && map.Scene.IsIn(item, ids)).ToList();
            var lines = items.Sum(item => item.Shape == null ? item.Edges.Length : BoxEdges.Length);
            if (lines > MostLines)
            {
                var around = items.Select(item => item.DrawnBounds).Aggregate((all, one) => all.Union(one));
                _shapes.Add((change.Key.By, change.Key.Time, around.Corners(), BoxEdges));
                continue;
            }

            // The lines of a tree would be thousands, so a copy or something living has a box.
            _shapes.AddRange(items.Select(item => (change.Key.By, change.Key.Time,
                item.Shape == null ? item.Points : item.DrawnBounds.Corners(), item.Shape == null ? item.Edges : BoxEdges)));
        }
    }

    public void Draw(IMapPainter painter, long now)
    {
        foreach (var (by, time, points, edges) in _shapes)
        {
            var strength = 1 - Math.Clamp((now - time) / (float)OthersHere.Glow, 0, 1);
            var (wide, thin) = (by.Color with { Opacity = strength * 0.25f }, by.Color with { Opacity = strength });
            foreach (var (from, to) in edges)
            {
                painter.Line(points[from], points[to], wide, 6);
                painter.Line(points[from], points[to], thin, 1.6f);
            }
        }
    }
}
