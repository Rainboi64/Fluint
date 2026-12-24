//
// Held.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;

namespace Fluint.Editor.Map.Others;

/// <summary>In a shared level, what somebody else is dragging has an outline in their colour: nobody else can take it now.</summary>
internal sealed class Held(MapController map)
{
    private readonly List<(Somebody By, Outline Shape)> _shapes = [];
    private List<LevelHold> _holds = [];
    private (LevelDocument? Document, int Version) _scene;

    public void Update(IReadOnlyList<Somebody> others)
    {
        if (map.Document.Sharing is not { Holds.Count: > 0 } sharing)
        {
            if (_holds.Count > 0)
            {
                _holds = [];
                _shapes.Clear();
            }

            return;
        }

        // Cameras and pointers change all the time and are no reason to look for the lines again.
        var scene = (map.Scene.Document, map.Scene.Version);
        if (scene == _scene && _holds.SequenceEqual(sharing.Holds.Values))
        {
            return;
        }

        (_scene, _holds) = (scene, [.. sharing.Holds.Values]);
        _shapes.Clear();
        foreach (var held in _holds.GroupBy(hold => (hold.Person, hold.IsAgent, hold.Session)))
        {
            var (person, isAgent, session) = held.Key;
            var by = others.FirstOrDefault(other => session != null ? other.Work == session.Work : other.Work == sharing.WorkOf(person, isAgent));
            if (by != null)
            {
                _shapes.AddRange(Outline.Of(map.Scene, held.Select(hold => hold.Object).ToHashSet()).Select(shape => (by, shape)));
            }
        }
    }

    public void Draw(IMapPainter painter)
    {
        foreach (var (by, shape) in _shapes)
        {
            shape.Draw(painter, by.Color, 2);
        }
    }
}
