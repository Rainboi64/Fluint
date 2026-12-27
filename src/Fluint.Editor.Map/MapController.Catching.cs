//
// MapController.Catching.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Map.Catching;
using Fluint.Editor.Map.Scene;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map;

// Corners, edges and the like that the mouse catches.
public sealed partial class MapController
{
    // More than this many different things under one selection, and only the box around it is worth comparing.
    private const int MostPlaces = 4000;

    /// <summary>Finds the circles in blocks. Null when no loaded module does, and then their centres are not caught. Set by the window.</summary>
    public Func<IRoundEdges?>? Rounds
    {
        get;
        set;
    }

    /// <summary>What modules have for the mouse to catch, such as guides. Asked for on every frame, like the tools. Set by the window.</summary>
    public Func<IReadOnlyList<ICatchSource>>? CatchSources
    {
        get;
        set;
    }

    public MapCatch? Caught
    {
        get;
        set;
    }

    /// <summary>Whether anything is caught now: it is switched on, and the person does not hold the key for no snapping.</summary>
    internal bool Catches
    {
        get;
        private set;
    }

    public MapCatch? Catch(Vector2 point, CatchOptions? options = null)
    {
        return CatchIn(View, point, options ?? new CatchOptions());
    }

    /// <summary>The same in a view where the mouse is not, such as one that a file is held over.</summary>
    internal MapCatch? CatchIn(MapView view, Vector2 point, CatchOptions options)
    {
        if (!Catches && !options.Always)
        {
            return null;
        }

        Scene.Update(Document);
        return FinderIn(view, Scene.Shown, options)(point);
    }

    /// <summary>For many places at once that are all close to some points in the world.</summary>
    internal Func<Vector2, MapCatch?> FinderNear(IEnumerable<Vector3> places, CatchOptions options)
    {
        Scene.Update(Document);
        if (LevelBounds.Around(places) is not { } box)
        {
            return _ => null;
        }

        var (middle, radius) = (box.Center, box.Size.Length() * 0.5f);
        return FinderIn(View, [.. Scene.Shown.Where(item => IsNear(item.DrawnBounds))], options);

        bool IsNear(LevelBounds other)
        {
            var (center, own) = (other.Center, other.Size.Length() * 0.5f);
            if (View.IsFlat)
            {
                var between = center - middle;
                between -= View.Forward * Vector3.Dot(between, View.Forward);
                return between.Length() <= own + radius + CatchFinder.PointReach * View.Camera.Zoom * 1.5f;
            }

            // The angle between both as the viewer sees them.
            var (one, two) = (center - View.Camera.Position, middle - View.Camera.Position);
            var (far, near) = (one.Length(), two.Length());
            if (far <= own || near <= radius)
            {
                return true;
            }

            var angle = MathF.Acos(Math.Clamp(Vector3.Dot(one, two) / (far * near), -1, 1));
            return angle <= MathF.Asin(own / far) + MathF.Asin(radius / near) + CatchFinder.PointReach * 2 / View.Size.Y;
        }
    }

    /// <summary>What does not count while the selection moves: itself, and everything that has changed with it.</summary>
    internal CatchOptions OthersThanSelection()
    {
        var selection = Session.Selection;
        var changed = Session.History.Transaction?.Changes.Select(change => change.EntityId) ?? [];
        if (selection.Editing != null && selection.Objects is [var block])
        {
            return new CatchOptions { Except = changed.Where(id => id != block).ToHashSet(), ExceptCorners = (block, Edit.PickedCorners()) };
        }

        return new CatchOptions { Except = changed.Concat(selection.Objects).ToHashSet() };
    }

    /// <summary>The corners, middles and centres of what is selected.</summary>
    internal List<(CatchKind Kind, Vector3 At)> PlacesOfSelection()
    {
        Scene.Update(Document);
        var selection = Session.Selection;
        var into = new Places([]);
        if (selection.Editing != null)
        {
            if (Edit.Block is { Solid: { } solid } block)
            {
                var picked = Edit.PickedCorners();
                for (var i = 0; i < solid.Vertices.Length; i++)
                {
                    if (picked.Contains(solid.Vertices[i].Id))
                    {
                        into.Found.Add((CatchKind.Corner, block.Points[i]));
                    }
                }
            }

            return into.Found;
        }

        var ids = selection.Objects.ToHashSet();
        foreach (var item in Scene.Shown)
        {
            if (item is { HasGeometry: true, IsHidden: false } && Scene.IsIn(item, ids))
            {
                CatchWalk.Visit(item, null, Rounds?.Invoke(), ref into);
                if (into.Found.Count > MostPlaces)
                {
                    break;
                }
            }
        }

        return [.. into.Found.Distinct()];
    }

    private Func<Vector2, MapCatch?> FinderIn(MapView view, IEnumerable<SceneObject> items, CatchOptions options)
    {
        var (rounds, sources) = (Rounds?.Invoke(), CatchSources?.Invoke() ?? []);
        return point => new CatchFinder(Scene, items, view, point, options, GridStep, rounds).Find(this, sources);
    }

    private readonly struct Places(List<(CatchKind Kind, Vector3 At)> found) : ICatchSink
    {
        public List<(CatchKind Kind, Vector3 At)> Found => found;

        public bool Meets(Vector3 center, float radius)
        {
            return found.Count <= MostPlaces;
        }

        public void Point(CatchKind kind, Vector3 at, StableId id, SolidElement? element, float radius, Vector3 direction)
        {
            found.Add((kind, at));
        }

        public void Edge(Vector3 from, Vector3 to, StableId id, SolidElement? element, bool hasMiddle)
        {
            if (hasMiddle)
            {
                found.Add((CatchKind.Middle, (from + to) * 0.5f));
            }
        }
    }
}
