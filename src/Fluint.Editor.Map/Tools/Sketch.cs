//
// Sketch.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Tools;

/// <summary>Lines that are drawn one after the other until they close. It does the geometry and knows nothing of the level.</summary>
internal sealed class Sketch(SketchPlane plane, Vector2 begin, string view)
{
    /// <summary>How near to the first point a click closes the shape, in points of the screen.</summary>
    public const float CloseReach = 12;

    // How near to being in line with an earlier point the mouse has to be.
    private const float GuideReach = 8;

    // An arc is made of straight lines that turn by this much, in degrees.
    private const float ArcStep = 15;

    // Closer together than this, in metres, two points are one.
    private const float Same = 1e-4f;

    private readonly List<(Vector2 End, float Bend)> _lines = [];
    private readonly List<Vector2> _guides = [];

    public SketchPlane Plane => plane;

    /// <summary>The view it was begun in. Its points are set there, and in another one only when that is closed.</summary>
    public string View
    {
        get;
        set;
    } = view;

    public Vector2 Start
    {
        get;
    } = begin;

    public int Lines => _lines.Count;

    public Vector2 Last => _lines.Count > 0 ? _lines[^1].End : Start;

    /// <summary>Where the line that is being drawn ends.</summary>
    public Vector2 Aim
    {
        get;
        private set;
    } = begin;

    /// <summary>Whether that is the first point, so that the shape would be closed.</summary>
    public bool Closes
    {
        get;
        private set;
    }

    /// <summary>The earlier points that <see cref="Aim" /> is in line with.</summary>
    public IReadOnlyList<Vector2> Guides => _guides;

    /// <summary>How far the middle of the line that is being drawn is pushed aside, in metres, positive to the left. At most half its length, which is a half circle.</summary>
    public float Bend
    {
        get
        {
            var most = Vector2.Distance(Last, Aim) / 2;
            return Math.Clamp(field, -most, most);
        }
        set;
    }

    /// <summary>Follows the mouse.</summary>
    /// <param name="shown">The view as it is now.</param>
    /// <param name="pointer">In the view.</param>
    /// <param name="step">Of the grid, or 0.</param>
    /// <param name="isFree">Without the grid and without guides.</param>
    /// <param name="length">What was typed, or null.</param>
    /// <param name="caught">What the mouse has caught in the plane, or null.</param>
    /// <returns>The same when the point went there, otherwise null.</returns>
    public MapCatch? Follow(MapView shown, Vector2 pointer, float step, bool isFree, float? length, MapCatch? caught = null)
    {
        if (plane.At(shown, pointer) is not { } at)
        {
            return null;
        }

        _guides.Clear();
        Closes = false;
        if (length == null && _lines.Count > 0 && Outline(true).Count >= 3 && shown.TryToScreen(plane.ToWorld(Start), out var first)
            && Vector2.Distance(first, pointer) <= CloseReach)
        {
            (Aim, Closes) = (Start, true);
            return null;
        }

        var aim = SketchPlane.Snap(at, step);
        if (caught is { } place)
        {
            aim = place.IsPoint ? plane.ToPlane(place.Point) : AlongLine(place, InLine(shown, at, aim));
        }
        else if (!isFree)
        {
            aim = InLine(shown, at, aim);
        }

        if (length is { } typed)
        {
            var way = aim - Last;
            way = way.Length() < Same ? at - Last : way;
            Aim = Last + (way.Length() < Same ? Vector2.UnitX : Vector2.Normalize(way)) * typed;
            _guides.RemoveAll(guide => Math.Abs(guide.X - Aim.X) > Same && Math.Abs(guide.Y - Aim.Y) > Same);
        }
        else
        {
            Aim = aim;
        }

        Closes = _lines.Count > 0 && Vector2.Distance(Aim, Start) < Same && Outline(true).Count >= 3;
        return caught is { } used && Vector2.Distance(plane.ToPlane(used.Point), Aim) < Same ? used : caught is { IsPoint: false } on ? on with { At = plane.ToWorld(Aim), Point = plane.ToWorld(Aim) } : null;
    }

    // The place on a line that was caught. Where it is in line with an earlier point too, both are kept.
    private Vector2 AlongLine(MapCatch caught, Vector2 inLine)
    {
        var on = plane.ToPlane(caught.Point);
        if (caught.Line is not var (from, to))
        {
            _guides.Clear();
            return on;
        }

        var way = plane.ToPlane(to) - plane.ToPlane(from);
        for (var i = 0; i < 2 && _guides.Count > 0; i++)
        {
            var guided = _guides.Exists(guide => Math.Abs(guide[i] - inLine[i]) < Same);
            if (guided && Math.Abs(way[i]) > Same * way.Length())
            {
                var there = on + way * ((inLine[i] - on[i]) / way[i]);
                _guides.RemoveAll(guide => Math.Abs(guide[i] - inLine[i]) >= Same);
                return there;
            }
        }

        _guides.Clear();
        return on;
    }

    /// <summary>Sets the point. False when the line has no length.</summary>
    public bool Add()
    {
        if (Vector2.Distance(Aim, Last) < Same)
        {
            return false;
        }

        _lines.Add((Aim, Bend));
        Bend = 0;
        return true;
    }

    /// <summary>Goes one point back. False when only the first one is left.</summary>
    public bool Back()
    {
        if (_lines.Count == 0)
        {
            return false;
        }

        _lines.RemoveAt(_lines.Count - 1);
        Bend = 0;
        Closes = false;
        return true;
    }

    /// <summary>The closed shape, each corner once.</summary>
    /// <param name="bends">Whether the line that closes it has the bend that is being drawn. Otherwise it is straight.</param>
    public List<Vector2> Outline(bool bends)
    {
        var points = Drawn();
        if (Vector2.Distance(points[^1], Start) >= Same)
        {
            var most = Vector2.Distance(Last, Start) / 2;
            points.AddRange(Arc(Last, Start, bends ? Math.Clamp(Bend, -most, most) : 0));
        }

        points.RemoveAt(points.Count - 1);
        return points;
    }

    /// <summary>All points that were set, with those of the arcs between them.</summary>
    public List<Vector2> Drawn()
    {
        List<Vector2> points = [Start];
        foreach (var (end, bend) in _lines)
        {
            points.AddRange(Arc(points[^1], end, bend));
        }

        return points;
    }

    /// <summary>The points that were set, without those of the arcs.</summary>
    public IEnumerable<Vector2> Points => _lines.Select(line => line.End).Prepend(Start);

    /// <summary>The line that is being drawn, without its beginning.</summary>
    public IEnumerable<Vector2> Next()
    {
        return Arc(Last, Aim, Bend);
    }

    /// <summary>A part of a circle through two points as straight lines, without the first point. The middle is <paramref name="bend" /> to the left of the straight line.</summary>
    public static IEnumerable<Vector2> Arc(Vector2 from, Vector2 to, float bend)
    {
        var length = Vector2.Distance(from, to);
        if (Math.Abs(bend) < 1e-3f || length < Same)
        {
            return [to];
        }

        var along = (to - from) / length;
        var aside = new Vector2(-along.Y, along.X) * MathF.Sign(bend);
        var height = Math.Min(Math.Abs(bend), length / 2);
        var radius = (length * length / 4 + height * height) / (2 * height);
        var angle = 4 * MathF.Atan(2 * height / length);
        var parts = Math.Max(2, (int)MathF.Ceiling(angle * 180 / MathF.PI / ArcStep - 1e-3f));
        return Enumerable.Range(1, parts).Select(part =>
        {
            if (part == parts)
            {
                return to;
            }

            var (sin, cos) = MathF.SinCos(angle * part / parts - angle / 2);
            return (from + to) / 2 + along * (radius * sin) + aside * (radius * cos - (radius - height));
        });
    }

    // Each coordinate by itself takes over that of an earlier point when that is nearer than the grid.
    private Vector2 InLine(MapView shown, Vector2 at, Vector2 aim)
    {
        var reach = shown.MetresPerPoint(plane.ToWorld(at)) * GuideReach;
        Vector2?[] found = [null, null];
        var earlier = Points.ToList();
        for (var i = 0; i < 2; i++)
        {
            var nearest = Math.Min(reach, Math.Abs(aim[i] - at[i]) + Same);
            foreach (var point in earlier.Concat(plane.Corners))
            {
                var away = Math.Abs(point[i] - at[i]);
                if (away < nearest || (found[i] == null && Math.Abs(point[i] - aim[i]) < Same))
                {
                    (nearest, found[i]) = (Math.Min(nearest, away), point);
                }
            }
        }

        for (var i = 0; i < 2; i++)
        {
            // In line with the last point says nothing new: that is the line itself.
            if (found[i] is { } point)
            {
                aim[i] = point[i];
            }
        }

        foreach (var point in found.OfType<Vector2>())
        {
            if (Vector2.Distance(point, Last) >= Same && Vector2.Distance(point, aim) >= Same && !_guides.Contains(point))
            {
                _guides.Add(point);
            }
        }

        return aim;
    }
}
