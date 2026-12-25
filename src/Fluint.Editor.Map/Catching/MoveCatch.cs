//
// MoveCatch.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Editor.Map.Scene;
using Fluint.Editor.Map.Tools;

namespace Fluint.Editor.Map.Catching;

/// <summary>Lets what is moved catch what is there: one of its own places goes exactly to one of something else.</summary>
/// <remarks>
///     Whoever grabs a corner means that corner, and only it is compared then. Otherwise its corners go to anything that can be caught,
///     and its middles and centres only to other middles and centres, because more would hold it everywhere.
/// </remarks>
internal sealed class MoveCatch
{
    // A few places are enough to put something exactly, and each has to be looked up on every frame.
    private const int MostOwn = 24;

    private readonly List<(CatchKind Kind, Vector3 At)> _own = [];
    private Vector2 _from;
    private bool _isHeld;

    /// <summary>Remembers the places of the selection as it is now, before it moves.</summary>
    /// <param name="map">The editor.</param>
    /// <param name="pointer">Where the mouse is.</param>
    /// <param name="holds">Whether a place that is under the mouse is what the person holds. Not when an arrow is dragged.</param>
    public void Begin(MapController map, Vector2 pointer, bool holds)
    {
        _own.Clear();
        (_from, _isHeld) = (pointer, false);
        var view = map.View;
        var found = map.PlacesOfSelection();
        var held = found.Select(place => (place.Kind, place.At, Away: view.TryToScreen(place.At, out var at) ? Vector2.Distance(at, pointer) : float.PositiveInfinity))
            .Where(place => place.Away <= CatchFinder.PointReach).ToList();
        if (holds && held.Count > 0)
        {
            var nearest = held.Min(place => place.Away) + 1;
            var (kind, best, _) = held.Where(place => place.Away <= nearest).MinBy(place => (place.Kind == CatchKind.Corner ? 0 : 1, Vector3.Dot(place.At, view.Forward)));
            _own.Add((kind, best));
            _isHeld = true;
            return;
        }

        if (found.Count > MostOwn && LevelBounds.Around(found.Select(place => place.At)) is { } box)
        {
            // Those that stick out the furthest, and those next to the mouse.
            var most = new HashSet<(CatchKind, Vector3)>();
            for (var corner = 0; corner < 8; corner++)
            {
                var at = new Vector3((corner & 1) == 0 ? box.Min.X : box.Max.X, (corner & 2) == 0 ? box.Min.Y : box.Max.Y, (corner & 4) == 0 ? box.Min.Z : box.Max.Z);
                most.Add(found.MinBy(place => Vector3.DistanceSquared(place.At, at)));
            }

            most.UnionWith(found.OrderBy(place => view.TryToScreen(place.At, out var at) ? Vector2.Distance(at, pointer) : float.PositiveInfinity).Take(MostOwn - most.Count));
            found = [.. most];
        }

        _own.AddRange(found);
    }

    /// <summary>The mouse counts from here on. It has to move a little before anything is caught, or what somebody has just scrolled to would jump away.</summary>
    public void CountFrom(Vector2 pointer)
    {
        _from = pointer;
    }

    /// <summary>How far to move instead, or null when nothing is near.</summary>
    /// <param name="map">The editor. It is told what was caught.</param>
    /// <param name="pointer">Where the mouse is.</param>
    /// <param name="by">How far the mouse has moved it, without the grid.</param>
    /// <param name="snapped">The same on the grid. Along a line that is caught this goes on counting.</param>
    /// <param name="free">1 for each axis it can move along, otherwise 0.</param>
    public Vector3? Find(MapController map, Vector2 pointer, Vector3 by, Vector3 snapped, Vector3 free)
    {
        if (_own.Count == 0 || !map.Catches || Vector2.Distance(pointer, _from) < SelectTool.DragThreshold)
        {
            return null;
        }

        var view = map.View;
        var options = map.OthersThanSelection();
        var isAxis = free.X + free.Y + free.Z == 1;
        free = _isHeld && !isAxis && !view.IsFlat ? Vector3.One : free;
        (MapCatch Found, Vector3 By, (int Order, float Away) Rank)? best = null;
        var finder = map.FinderNear(_own.Select(place => place.At + by), options);
        foreach (var (kind, own) in _own)
        {
            var place = own + by;
            if (!view.TryToScreen(place, out var at) || finder(at) is not { } found)
            {
                continue;
            }

            if (!_isHeld && (kind == CatchKind.Corner ? !found.IsPoint && WayOf(found) == null : found.Kind != kind))
            {
                continue;
            }

            var result = by + (found.Point - place) * free;
            if (!found.IsPoint && WayOf(found) is { } along)
            {
                result[along] = snapped[along]; // The line says nothing about how far along it.
                if (free[along] == 1 && free.X + free.Y + free.Z == 1)
                {
                    continue;
                }
            }

            // In 3D what is near on the screen can be far away, and then only the way that is left open would jump there.
            var there = own + result;
            if (!view.TryToScreen(there, out var after) || Vector2.Distance(after, at) > CatchFinder.PointReach * 1.5f
                || (!view.IsFlat && !isAxis && found.IsPoint && Vector3.Distance(there, found.Point) > 1e-3f))
            {
                continue;
            }

            var rank = (found.IsPoint ? 0 : 1, Vector2.Distance(after, at));
            if (best == null || rank.CompareTo(best.Value.Rank) < 0)
            {
                best = (found, result, rank);
            }
        }

        if (best is not var (caught, moved, _))
        {
            return null;
        }

        map.Caught = caught;
        return moved;
    }

    /// <summary>The axis a line is along, or null when it is askew.</summary>
    private static int? WayOf(MapCatch found)
    {
        if (found.Line is not var (from, to))
        {
            return null;
        }

        var way = Vector3.Normalize(to - from);
        for (var axis = 0; axis < 3; axis++)
        {
            if (Math.Abs(way[axis]) > 0.99999f)
            {
                return axis;
            }
        }

        return null;
    }
}
