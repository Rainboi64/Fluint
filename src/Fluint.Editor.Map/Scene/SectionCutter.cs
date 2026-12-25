//
// SectionCutter.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Scene;

/// <summary>What a section leaves of one part of an object in its plane.</summary>
/// <param name="Part">See <see cref="SceneShape" />; 0 for a block.</param>
/// <param name="Material">What is inside of it: the material that most of its faces have.</param>
/// <param name="Triangles">The cut face, three corners each. Empty for a ground, which has no inside.</param>
/// <param name="Lines">Its outline with that of its holes, two ends each.</param>
internal sealed record CutFace(int Part, string Material, Vector3[] Triangles, Vector3[] Lines);

/// <summary>Closes what a <see cref="ViewSection" /> has cut open, and says what is left of its lines.</summary>
/// <remarks>
///     Every triangle that goes through the plane gives one short line in it. All of a closed shape together are its outline, with the inside always
///     on the same side of them. An outline without dents is filled as a fan, and everything else in strips from line to line, which also
///     gets along with holes and with several pieces.
/// </remarks>
internal static class SectionCutter
{
    /// <summary>The cut faces of an object. None when the section does not go through it, or when it is only a mark.</summary>
    public static CutFace[] Cut(SceneObject item, ViewSection section)
    {
        if (item.IsMark || !section.Cuts(item.DrawnBounds))
        {
            return [];
        }

        if (item.Surface is { } ground)
        {
            return Lines(ground, section) is { Length: > 0 } lines ? [new CutFace(0, item.SurfaceMaterial, [], lines)] : [];
        }

        var found = new List<CutFace>();
        if (item.Shape is not { } shape)
        {
            Add(found, 0, item.Points, item.Faces, section);
            return [.. found];
        }

        Span<Vector3> corners = stackalloc Vector3[8];
        for (var i = 0; i < shape.BoxBlocks.Length; i++)
        {
            if (!section.Cuts(AroundAt(item.Pose, shape.BoxBlocks[i])))
            {
                continue;
            }

            foreach (ref readonly var box in shape.Boxes.AsSpan(i * SceneShape.BoxesInBlock, Math.Min(SceneShape.BoxesInBlock, shape.Boxes.Length - i * SceneShape.BoxesInBlock)))
            {
                box.At(item.Pose, out var center, out var x, out var y, out var z);
                var reach = Math.Abs(Vector3.Dot(x, section.Normal)) + Math.Abs(Vector3.Dot(y, section.Normal)) + Math.Abs(Vector3.Dot(z, section.Normal));
                if (section.To(center) is var middle && (middle - reach >= -ViewSection.Slack || middle + reach < -ViewSection.Slack))
                {
                    continue;
                }

                CornersOf(center, x, y, z, corners);
                if (Around(corners, section) is { Length: >= 3 } around)
                {
                    found.Add(new CutFace((int)box.Part, shape.Materials[box.Material], Fan(around), Closed(around)));
                }
            }
        }

        foreach (var mesh in shape.Meshes)
        {
            if (mesh.Middle == null && !Array.Exists(mesh.Faces, face => face.IsMarker))
            {
                Add(found, mesh.Part, Array.ConvertAll(mesh.Points, point => item.Pose.ToWorld(point).ToVector3()), mesh.Faces, section);
            }
        }

        return [.. found];
    }

    /// <summary>All lines that one can still see of an object: its edges as far as they are not cut away, and those around its cut faces.</summary>
    public static IEnumerable<(int Part, Vector3 From, Vector3 To)> LinesLeft(SceneObject item, ViewSection section)
    {
        foreach (var (part, from, to) in EdgesOf(item))
        {
            var (a, b) = (from, to);
            if (section.Clip(ref a, ref b))
            {
                yield return (part, a, b);
            }
        }

        foreach (var face in Cut(item, section))
        {
            for (var i = 0; i < face.Lines.Length; i += 2)
            {
                yield return (face.Part, face.Lines[i], face.Lines[i + 1]);
            }
        }
    }

    private static IEnumerable<(int Part, Vector3 From, Vector3 To)> EdgesOf(SceneObject item)
    {
        if (item.Shape is not { } shape)
        {
            foreach (var (from, to) in item.Edges)
            {
                yield return (0, item.Points[from], item.Points[to]);
            }

            yield break;
        }

        var corners = new Vector3[8];
        foreach (var box in shape.Boxes)
        {
            box.At(item.Pose, out var center, out var x, out var y, out var z);
            CornersOf(center, x, y, z, corners);
            for (var axis = 1; axis < 8; axis <<= 1)
            {
                for (var corner = 0; corner < 8; corner++)
                {
                    if ((corner & axis) == 0)
                    {
                        yield return ((int)box.Part, corners[corner], corners[corner | axis]);
                    }
                }
            }
        }

        foreach (var mesh in shape.Meshes)
        {
            foreach (var (from, to) in mesh.Edges)
            {
                yield return (mesh.Part, item.Pose.ToWorld(mesh.Points[from]).ToVector3(), item.Pose.ToWorld(mesh.Points[to]).ToVector3());
            }
        }
    }

    // Around something that is turned, as in SceneObject.
    private static LevelBounds AroundAt(Pose pose, in SceneBlock block)
    {
        var half = (block.Max - block.Min) * 0.5f;
        var middle = pose.Position + Turned.By(pose.Rotation, block.Min + half);
        var (x, y, z) = (Turned.By(pose.Rotation, new Vector3(half.X, 0, 0)), Turned.By(pose.Rotation, new Vector3(0, half.Y, 0)), Turned.By(pose.Rotation, new Vector3(0, 0, half.Z)));
        var reach = new Vector3(Math.Abs(x.X) + Math.Abs(y.X) + Math.Abs(z.X), Math.Abs(x.Y) + Math.Abs(y.Y) + Math.Abs(z.Y), Math.Abs(x.Z) + Math.Abs(y.Z) + Math.Abs(z.Z)) + new Vector3(ViewSection.Slack);
        return new LevelBounds(middle - reach, middle + reach);
    }

    private static void CornersOf(Vector3 center, Vector3 x, Vector3 y, Vector3 z, Span<Vector3> corners)
    {
        for (var i = 0; i < 8; i++)
        {
            corners[i] = center + ((i & 1) == 0 ? -x : x) + ((i & 2) == 0 ? -y : y) + ((i & 4) == 0 ? -z : z);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Boxes
    // ---------------------------------------------------------------------------------------------------------

    // Where the plane goes through its edges, one after the other around the middle.
    private static Vector3[] Around(ReadOnlySpan<Vector3> corners, ViewSection section)
    {
        Span<Vector3> points = stackalloc Vector3[12];
        var count = 0;
        for (var axis = 1; axis < 8; axis <<= 1)
        {
            for (var corner = 0; corner < 8; corner++)
            {
                if ((corner & axis) == 0 && section.CutsAway(corners[corner]) != section.CutsAway(corners[corner | axis]))
                {
                    points[count++] = Between(corners[corner], corners[corner | axis], section);
                }
            }
        }

        if (count < 3)
        {
            return [];
        }

        var middle = Vector3.Zero;
        foreach (var point in points[..count])
        {
            middle += point / count;
        }

        var (across, along) = section.Directions();
        var around = points[..count].ToArray();
        var angles = Array.ConvertAll(around, point => MathF.Atan2(Vector3.Dot(point - middle, along), Vector3.Dot(point - middle, across)));
        Array.Sort(angles, around);
        return around;
    }

    private static Vector3 Between(Vector3 from, Vector3 to, ViewSection section)
    {
        var (a, b) = (section.To(from), section.To(to));
        return Vector3.Lerp(from, to, Math.Clamp(a / (a - b), 0, 1));
    }

    private static Vector3[] Fan(IReadOnlyList<Vector3> around)
    {
        var triangles = new Vector3[(around.Count - 2) * 3];
        for (var i = 2; i < around.Count; i++)
        {
            (triangles[i * 3 - 6], triangles[i * 3 - 5], triangles[i * 3 - 4]) = (around[0], around[i - 1], around[i]);
        }

        return triangles;
    }

    private static Vector3[] Closed(IReadOnlyList<Vector3> around)
    {
        var lines = new Vector3[around.Count * 2];
        for (var i = 0; i < around.Count; i++)
        {
            (lines[i * 2], lines[i * 2 + 1]) = (around[i], around[(i + 1) % around.Count]);
        }

        return lines;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Any other shape
    // ---------------------------------------------------------------------------------------------------------

    private static void Add(List<CutFace> found, int part, Vector3[] points, SceneFace[] faces, ViewSection section)
    {
        var isCut = Array.ConvertAll(points, section.CutsAway);
        if (Array.TrueForAll(isCut, cut => cut) || !Array.Exists(isCut, cut => cut))
        {
            return;
        }

        // A corner of the outline is where the plane goes through an edge of a triangle. That edge names it, so both triangles have the very same corner.
        var corners = new Dictionary<(int, int), Vector3>();
        var next = new Dictionary<(int, int), (int, int)>();
        var lines = new List<Vector3>();
        foreach (var face in faces)
        {
            for (var i = 0; i < face.Triangles.Length; i += 3)
            {
                (int, int)? leaves = null, enters = null;
                for (var side = 0; side < 3; side++)
                {
                    var (from, to) = (face.Corners[face.Triangles[i + side]], face.Corners[face.Triangles[i + (side + 1) % 3]]);
                    if (isCut[from] == isCut[to])
                    {
                        continue;
                    }

                    var edge = (Math.Min(from, to), Math.Max(from, to));
                    if (!corners.ContainsKey(edge))
                    {
                        corners.Add(edge, Between(points[edge.Item1], points[edge.Item2], section));
                    }

                    if (isCut[to])
                    {
                        leaves = edge;
                    }
                    else
                    {
                        enters = edge;
                    }
                }

                if (leaves is { } start && enters is { } end)
                {
                    next[start] = end;
                    lines.Add(corners[start]);
                    lines.Add(corners[end]);
                }
            }
        }

        if (lines.Count < 6)
        {
            return;
        }

        var outline = lines.ToArray();
        var material = faces.GroupBy(face => face.Material).MaxBy(group => group.Count())!.Key;
        if (OneAround(corners, next) is not { } around)
        {
            found.Add(new CutFace(part, material, Strips(outline, section), outline));
            return;
        }

        around = WithoutStraight(around);
        found.Add(around.Count < 3 ? new CutFace(part, material, [], outline)
            : new CutFace(part, material, IsConvex(around, section) ? Fan(around) : Strips(Closed(around), section), Closed(around)));
    }

    // All corners one after the other, or null when that is not one line that comes back to its beginning.
    private static List<Vector3>? OneAround(Dictionary<(int, int), Vector3> corners, Dictionary<(int, int), (int, int)> next)
    {
        var first = next.Keys.First();
        var around = new List<Vector3>();
        var at = first;
        do
        {
            around.Add(corners[at]);
            if (around.Count > corners.Count || !next.TryGetValue(at, out at))
            {
                return null;
            }
        } while (at != first);

        return around.Count == corners.Count ? around : null;
    }

    // Sides of blocks are divided into triangles, so many corners are in the middle of a straight line.
    private static List<Vector3> WithoutStraight(List<Vector3> around)
    {
        var left = new List<Vector3>();
        for (var i = 0; i < around.Count; i++)
        {
            var (before, at, after) = (left.Count > 0 ? left[^1] : around[^1], around[i], around[(i + 1) % around.Count]);
            var (along, on) = (after - before, at - before);
            var length = along.Length();
            var isStraight = length > 1e-6f ? Vector3.Cross(on, along).Length() / length < 1e-5f && Vector3.Dot(on, along) >= 0 && on.Length() <= length : on.Length() < 1e-6f;
            if (!isStraight)
            {
                left.Add(at);
            }
        }

        return left;
    }

    private static bool IsConvex(List<Vector3> around, ViewSection section)
    {
        var (left, right) = (false, false);
        var size = around.Max(point => (point - around[0]).Length());
        for (var i = 0; i < around.Count; i++)
        {
            var (a, b, c) = (around[i], around[(i + 1) % around.Count], around[(i + 2) % around.Count]);
            var turn = Vector3.Dot(Vector3.Cross(b - a, c - b), section.Normal);
            left |= turn > size * size * 1e-6f;
            right |= turn < -size * size * 1e-6f;
        }

        return !(left && right);
    }

    // From one height of a corner to the next, no line begins or ends. There the inside is between every other two lines.
    private static Vector3[] Strips(Vector3[] lines, ViewSection section)
    {
        var (across, along) = section.Directions();
        var origin = section.Normal * section.Distance;
        var flat = Array.ConvertAll(lines, point => (U: (double)Vector3.Dot(point - origin, across), V: (double)Vector3.Dot(point - origin, along)));
        var heights = flat.Select(point => point.V).Distinct().Order().ToArray();
        var triangles = new List<Vector3>();
        var crossed = new List<(double Middle, double Low, double High, int Way)>();
        for (var i = 1; i < heights.Length; i++)
        {
            var (low, high) = (heights[i - 1], heights[i]);
            if (high - low < 1e-6)
            {
                continue;
            }

            var middle = (low + high) / 2;
            crossed.Clear();
            for (var line = 0; line < flat.Length; line += 2)
            {
                var (a, b) = (flat[line], flat[line + 1]);
                if (a.V > middle != b.V > middle)
                {
                    crossed.Add((At(a, b, middle), At(a, b, low), At(a, b, high), a.V < b.V ? 1 : -1));
                }
            }

            crossed.Sort((a, b) => a.Middle.CompareTo(b.Middle));
            var inside = 0;
            for (var j = 0; j < crossed.Count - 1; j++)
            {
                inside += crossed[j].Way;
                if (inside != 0)
                {
                    var (a, b, c, d) = (World(crossed[j].Low, low), World(crossed[j + 1].Low, low), World(crossed[j + 1].High, high), World(crossed[j].High, high));
                    triangles.AddRange([a, b, c, a, c, d]);
                }
            }
        }

        return [.. triangles];

        static double At((double U, double V) a, (double U, double V) b, double v)
        {
            return a.U + (b.U - a.U) * Math.Clamp((v - a.V) / (b.V - a.V), 0, 1);
        }

        Vector3 World(double u, double v)
        {
            return origin + across * (float)u + along * (float)v;
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // The ground
    // ---------------------------------------------------------------------------------------------------------

    private static Vector3[] Lines(HeightField ground, ViewSection section)
    {
        const int part = 32;
        var lines = new List<Vector3>();
        var bounds = ground.Bounds;
        for (var south = 0; south < ground.South; south += part)
        {
            for (var east = 0; east < ground.East; east += part)
            {
                var (right, below) = (Math.Min(east + part, ground.East), Math.Min(south + part, ground.South));
                if (!section.Cuts(new LevelBounds(new Vector3(ground.XOf(east), bounds.Min.Y, ground.ZOf(south)), new Vector3(ground.XOf(right), bounds.Max.Y, ground.ZOf(below)))))
                {
                    continue;
                }

                for (var z = south; z < below; z++)
                {
                    for (var x = east; x < right; x++)
                    {
                        // Divided as everywhere else, see HeightField.
                        var (a, b, c, d) = (ground.CornerAt(x, z), ground.CornerAt(x + 1, z), ground.CornerAt(x, z + 1), ground.CornerAt(x + 1, z + 1));
                        Through(a, c, d);
                        Through(a, d, b);
                    }
                }
            }
        }

        return [.. lines];

        void Through(Vector3 a, Vector3 b, Vector3 c)
        {
            var (one, two, three) = (section.CutsAway(a), section.CutsAway(b), section.CutsAway(c));
            if (one == two && two == three)
            {
                return;
            }

            // The corner that is alone on its side.
            var (alone, first, second) = one == two ? (c, a, b) : one == three ? (b, c, a) : (a, b, c);
            lines.Add(Between(alone, first, section));
            lines.Add(Between(alone, second, section));
        }
    }
}
