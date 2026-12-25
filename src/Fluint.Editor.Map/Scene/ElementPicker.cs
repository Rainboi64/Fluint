//
// ElementPicker.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Scene;

/// <summary>Finds the corners, edges and faces of one block under the mouse or in a rectangle.</summary>
/// <remarks>
///     <para>
///         <b>In 3D</b> only what can be seen is found, where nothing but the block itself hides anything: the rest of the
///         level is faded and one works through it.
///     </para>
///     <para>
///         <b>In a flat view</b> the depth cannot be seen, so a click on corners or edges that are exactly on top of each other
///         means all of them. The next click at the same place means only the one closest to the viewer, then the next one.
///         Of faces, one that is seen from its edge wins, because that line is what one aims at; then the area that looks at
///         the viewer, then what is under it.
///     </para>
/// </remarks>
internal sealed class ElementPicker
{
    /// <summary>How far from a corner or a line a click may be, in points.</summary>
    public const float CornerReach = 8, EdgeReach = 6;

    // Closer together than this, in metres, is the same place in a flat view.
    private const float SamePlace = 1e-3f;

    // Where an edge is looked at to find out whether any of it can be seen.
    private static readonly float[] Samples = [0.03f, 0.25f, 0.5f, 0.75f, 0.97f];

    private (SceneObject? Block, int Version, LevelCamera Camera, Vector2 Size, ViewSection? Section) _visibleOf;
    private bool[] _visible = [];

    public IReadOnlyList<ElementHit> At(SceneObject block, MapView view, Vector2 point, ElementKind kind)
    {
        return kind switch
        {
            ElementKind.Corners => Corners(block, view, point),
            ElementKind.Edges => Edges(block, view, point),
            _ => view.IsFlat ? FlatFaces(block, view, point) : SpatialFaces(block, view, point)
        };
    }

    public IReadOnlyList<SolidElement> Inside(SceneObject block, MapView view, Vector2 from, Vector2 to, ElementKind kind, bool whole)
    {
        var (min, max) = (Vector2.Min(from, to), Vector2.Max(from, to));
        var screen = new Vector2[block.Points.Length];
        var inFront = new bool[screen.Length];
        for (var i = 0; i < screen.Length; i++)
        {
            inFront[i] = view.TryToScreen(block.Points[i], out screen[i]) && view.Section?.CutsAway(block.Points[i]) != true;
        }

        return kind switch
        {
            ElementKind.Corners => [.. Indices(screen.Length).Where(i => IsIn(i) && IsCornerVisible(block, view, i)).Select(i => CornerOf(block, i))],
            ElementKind.Edges =>
            [
                .. block.Edges.Where(edge => (whole ? IsIn(edge.From) && IsIn(edge.To) : Touches(edge.From, edge.To))
                                             && IsEdgeVisible(block, view, edge)).Select(edge => EdgeOf(block, edge))
            ],
            _ =>
            [
                .. Indices(block.Faces.Length).Where(i => (whole ? block.Faces[i].Corners.All(IsIn) : Sides(block.Faces[i]).Any(side => Touches(side.From, side.To)))
                                                          && IsFaceVisible(block, view, block.Faces[i])).Select(i => FaceOf(block, i))
            ]
        };

        bool IsIn(int i)
        {
            return inFront[i] && screen[i].X >= min.X && screen[i].X <= max.X && screen[i].Y >= min.Y && screen[i].Y <= max.Y;
        }

        bool Touches(int a, int b)
        {
            if (view.Section is { } section)
            {
                var (from, to) = (block.Points[a], block.Points[b]);
                return section.Clip(ref from, ref to) && view.TryToScreen(from, out var first) && view.TryToScreen(to, out var second) && ScenePicker.Crosses(first, second, min, max);
            }

            return inFront[a] && inFront[b] && ScenePicker.Crosses(screen[a], screen[b], min, max);
        }
    }

    /// <summary>Whether nothing of the block itself is in front of a corner. In a flat view every corner counts as visible that is not cut away.</summary>
    public bool IsCornerVisible(SceneObject block, MapView view, int index)
    {
        if (view.Section?.CutsAway(block.Points[index]) == true)
        {
            return false;
        }

        if (view.IsFlat)
        {
            return true;
        }

        // Asked for on every frame to draw the corners, but only a moved camera or a changed block gives new answers.
        var now = (block, block.Version, view.Camera, view.Size, view.Section);
        if (now != _visibleOf || _visible.Length != block.Points.Length)
        {
            _visibleOf = now;
            _visible = [.. block.Points.Select(point => IsVisible(block, view, point))];
        }

        return _visible[index];
    }

    public static SolidElement CornerOf(SceneObject block, int index)
    {
        return SolidElement.Corner(block.Solid!.Vertices[index].Id);
    }

    public static SolidElement EdgeOf(SceneObject block, (int From, int To) edge)
    {
        var vertices = block.Solid!.Vertices;
        return SolidElement.Of(new Layer.Levels.Geometry.SolidEdge(vertices[edge.From].Id, vertices[edge.To].Id));
    }

    public static SolidElement FaceOf(SceneObject block, int index)
    {
        return SolidElement.Face(block.Solid!.Faces[index].Id);
    }

    private List<ElementHit> Corners(SceneObject block, MapView view, Vector2 point)
    {
        var found = new List<Candidate>();
        for (var i = 0; i < block.Points.Length; i++)
        {
            var at = block.Points[i];
            if (view.TryToScreen(at, out var screen) && Vector2.Distance(screen, point) is <= CornerReach and var distance && IsCornerVisible(block, view, i))
            {
                found.Add(new Candidate(CornerOf(block, i), at, at, at, distance));
            }
        }

        return Stacked(view, found);
    }

    private static List<ElementHit> Edges(SceneObject block, MapView view, Vector2 point)
    {
        var found = new List<Candidate>();
        foreach (var edge in block.Edges)
        {
            var (from, to) = (block.Points[edge.From], block.Points[edge.To]);
            if (view.Section?.Clip(ref from, ref to) == false || !view.ClipToFront(ref from, ref to))
            {
                continue;
            }

            var (a, b) = (view.ToScreen(from), view.ToScreen(to));
            var distance = ScenePicker.Distance(point, a, b);
            if (distance > EdgeReach)
            {
                continue;
            }

            var at = view.IsFlat ? view.ToWorld(point) : ClosestTo(view.RayAt(point), from, to);
            if (!IsVisible(block, view, at))
            {
                continue;
            }

            // Seen along its length it is only a point, where other edges end as well. Those can be clicked anywhere else.
            var isPoint = Vector2.Distance(a, b) < 1;
            found.Add(new Candidate(EdgeOf(block, edge), block.Points[edge.From], block.Points[edge.To], at, isPoint ? distance - EdgeReach : distance));
        }

        return Stacked(view, found);
    }

    /// <summary>The closest first. In a flat view, before that, all that are exactly where the closest one is.</summary>
    private static List<ElementHit> Stacked(MapView view, List<Candidate> found)
    {
        // Half a point more or less is not a decision; then the one in front is meant.
        var ordered = found.OrderBy(one => MathF.Round(one.Distance * 2)).ThenBy(one => Depth(view, one.At, one.From, one.To)).ToList();
        var hits = ordered.Select(one => new ElementHit([one.Element], one.At, true)).ToList();
        if (view.IsFlat && ordered.Count > 1)
        {
            var together = ordered.Where(one => IsSame(ordered[0], one)).OrderBy(one => Depth(view, one.At, one.From, one.To)).ToList();
            if (together.Count > 1)
            {
                hits = [new ElementHit([.. together.Select(one => one.Element)], ordered[0].At, true),
                    .. together.Concat(ordered.Except(together)).Select(one => new ElementHit([one.Element], one.At, true))];
            }
        }

        return hits;

        bool IsSame(Candidate a, Candidate b)
        {
            return (IsNear(a.From, b.From) && IsNear(a.To, b.To)) || (IsNear(a.From, b.To) && IsNear(a.To, b.From));
        }

        bool IsNear(Vector3 a, Vector3 b)
        {
            return Math.Abs(a[(int)view.Across] - b[(int)view.Across]) < SamePlace && Math.Abs(a[(int)view.Along] - b[(int)view.Along]) < SamePlace;
        }
    }

    private static List<ElementHit> FlatFaces(SceneObject block, MapView view, Vector2 point)
    {
        var world = view.ToWorld(point);
        var hits = new List<(ElementHit Hit, float Order)>();
        for (var i = 0; i < block.Faces.Length; i++)
        {
            var face = block.Faces[i];
            var corners = face.Corners.Select(corner => view.ToScreen(block.Points[corner])).ToArray();
            var towards = -Vector3.Dot(face.Normal, view.Forward);
            var depth = face.Corners.Average(corner => Vector3.Dot(block.Points[corner], view.Forward));
            if (Math.Abs(towards) < 1e-3f)
            {
                var distance = Sides(face).Min(side =>
                {
                    var (from, to) = (block.Points[side.From], block.Points[side.To]);
                    return view.Section?.Clip(ref from, ref to) == false ? float.PositiveInfinity : ScenePicker.Distance(point, view.ToScreen(from), view.ToScreen(to));
                });
                if (distance <= EdgeReach)
                {
                    hits.Add((new ElementHit([FaceOf(block, i)], world, true), distance));
                }

                continue;
            }

            // Where the face is under the mouse.
            var on = world + view.Forward * (Vector3.Dot(block.Points[face.Corners[0]] - world, face.Normal) / Vector3.Dot(view.Forward, face.Normal));
            if (view.Section?.CutsAway(on) == true)
            {
                continue;
            }

            for (var t = 0; t < face.Triangles.Length; t += 3)
            {
                if (ScenePicker.Contains(corners[face.Triangles[t]], corners[face.Triangles[t + 1]], corners[face.Triangles[t + 2]], point))
                {
                    // After every line. Those that look away come last, however close they are.
                    hits.Add((new ElementHit([FaceOf(block, i)], world, false), (towards > 0 ? 1e6f : 1e7f) + depth));
                    break;
                }
            }
        }

        return [.. hits.OrderBy(hit => hit.Order).Select(hit => hit.Hit)];
    }

    private static ElementHit[] SpatialFaces(SceneObject block, MapView view, Vector2 point)
    {
        var ray = view.RayAt(point);
        if (IsBehindCut(block, view.Section, ray, float.PositiveInfinity))
        {
            return []; // A cut face is no face of the block.
        }

        var (nearest, found) = (float.PositiveInfinity, -1);
        for (var i = 0; i < block.Faces.Length; i++)
        {
            var distance = DistanceTo(block, block.Faces[i], ray, view.Section);
            if (distance < nearest)
            {
                (nearest, found) = (distance, i);
            }
        }

        return found < 0 ? [] : [new ElementHit([FaceOf(block, found)], ray.At(nearest), false)];
    }

    private static bool IsEdgeVisible(SceneObject block, MapView view, (int From, int To) edge)
    {
        return view.IsFlat || Samples.Any(at => IsVisible(block, view, Vector3.Lerp(block.Points[edge.From], block.Points[edge.To], at)));
    }

    private static bool IsFaceVisible(SceneObject block, MapView view, SceneFace face)
    {
        if (view.IsFlat)
        {
            return true;
        }

        for (var i = 0; i < face.Triangles.Length; i += 3)
        {
            var (a, b, c) = Triangle(block, face, i);
            var middle = (a + b + c) / 3;
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), middle - view.Camera.Position) < 0
                && (IsVisible(block, view, middle) || IsVisible(block, view, Vector3.Lerp(middle, a, 0.9f))
                                                   || IsVisible(block, view, Vector3.Lerp(middle, b, 0.9f)) || IsVisible(block, view, Vector3.Lerp(middle, c, 0.9f))))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsVisible(SceneObject block, MapView view, Vector3 point)
    {
        if (view.IsFlat)
        {
            return true;
        }

        var way = point - view.Camera.Position;
        var length = way.Length();
        if (length < 1e-4f)
        {
            return false;
        }

        // The point is on the surface itself, so what is as far away as the point does not hide it.
        var ray = new MapRay(view.Camera.Position, way / length);
        var limit = length - Math.Max(length * 1e-3f, 1e-3f);
        return !block.Faces.Any(face => DistanceTo(block, face, ray, view.Section) < limit) && !IsBehindCut(block, view.Section, ray, limit);
    }

    // Whether a ray goes into the block through its cut face, before it has gone some way.
    private static bool IsBehindCut(SceneObject block, ViewSection? section, MapRay ray, float limit)
    {
        return section is { } plane && ray is var left && plane.Clip(ref left, out _, out var isThrough) && isThrough
               && Vector3.Distance(left.Origin, ray.Origin) < limit && ScenePicker.IsInside(block.Points, block.Faces, left);
    }

    // Like in the picture, the back of a face hides nothing, and neither does what is cut away.
    private static float DistanceTo(SceneObject block, SceneFace face, MapRay ray, ViewSection? section)
    {
        var nearest = float.PositiveInfinity;
        for (var i = 0; i < face.Triangles.Length; i += 3)
        {
            var (a, b, c) = Triangle(block, face, i);
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), ray.Direction) < 0)
            {
                var distance = ScenePicker.Distance(ray, a, b, c);
                nearest = distance < nearest && section?.CutsAway(ray.At(distance)) != true ? distance : nearest;
            }
        }

        return nearest;
    }

    private static (Vector3, Vector3, Vector3) Triangle(SceneObject block, SceneFace face, int first)
    {
        return (block.Points[face.Corners[face.Triangles[first]]], block.Points[face.Corners[face.Triangles[first + 1]]],
            block.Points[face.Corners[face.Triangles[first + 2]]]);
    }

    private static float Depth(MapView view, Vector3 at, Vector3 from, Vector3 to)
    {
        // In a flat view the place under the mouse has no depth of its own.
        return Vector3.Dot(view.IsFlat ? (from + to) * 0.5f : at, view.Forward);
    }

    // The usual formula for the closest points of two lines, kept between the ends of the second one.
    private static Vector3 ClosestTo(MapRay ray, Vector3 from, Vector3 to)
    {
        var line = to - from;
        var between = from - ray.Origin;
        var (along, squared) = (Vector3.Dot(line, ray.Direction), line.LengthSquared());
        var below = squared - along * along;
        var at = below > 1e-9f ? (along * Vector3.Dot(between, ray.Direction) - Vector3.Dot(between, line)) / below : 0.5f;
        return from + line * Math.Clamp(at, 0, 1);
    }

    private static IEnumerable<(int From, int To)> Sides(SceneFace face)
    {
        return Indices(face.Corners.Length).Select(i => (face.Corners[i], face.Corners[(i + 1) % face.Corners.Length]));
    }

    private static IEnumerable<int> Indices(int count)
    {
        return Enumerable.Range(0, count);
    }

    private readonly record struct Candidate(SolidElement Element, Vector3 From, Vector3 To, Vector3 At, float Distance);
}
