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
    // Who changed it last, and when.
    private readonly Dictionary<StableId, (Somebody By, long Time)> _changed = [];
    private readonly List<(Somebody By, long Time, Outline Shape)> _shapes = [];
    private bool _isNew;
    private (LevelDocument? Document, int Version) _scene;

    /// <summary>How many things glow. For tests.</summary>
    internal int Count => _shapes.Count;

    /// <summary>Takes over what somebody has changed.</summary>
    public void Add(Somebody by)
    {
        foreach (var touch in by.Work.Changed)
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
            _shapes.AddRange(Outline.Of(map.Scene, change.Select(entry => entry.Key).ToHashSet()).Select(shape => (change.Key.By, change.Key.Time, shape)));
        }
    }

    public void Draw(IMapPainter painter, long now)
    {
        foreach (var (by, time, shape) in _shapes)
        {
            var strength = 1 - Math.Clamp((now - time) / (float)OthersHere.Glow, 0, 1);
            shape.Draw(painter, by.Color with { Opacity = strength }, 1.6f); // Without a wider, weaker one below it: where those overlap, each step can be seen.
        }
    }
}
