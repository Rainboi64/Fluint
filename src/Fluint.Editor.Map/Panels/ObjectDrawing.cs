//
// ObjectDrawing.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Panels;

/// <summary>A small technical drawing of objects, seen from above a corner. It never changes: something that moved gets another one.</summary>
/// <remarks>
///     Sides that face away are left out and the others are painted from the back to the front, so that what is behind something cannot
///     be seen. Of something with thousands of parts it only has the largest ones, because the others are smaller than a point here.
/// </remarks>
internal sealed class ObjectDrawing
{
    // Enough to recognise a tree by, and few enough to draw them again on every frame.
    private const int MostParts = 300, SidesPerPart = 4;

    // How long the dashes of a line behind the object are, in points.
    private const float Dash = 3;

    private static readonly int[][] BoxSides = [[1, 3, 7, 5], [2, 6, 7, 3], [4, 5, 7, 6], [0, 4, 6, 2], [0, 1, 5, 4], [0, 2, 3, 1]];

    private readonly List<(Vector2 From, Vector2 To)> _hidden = [];
    private readonly LevelBounds _box;
    private readonly List<Side> _sides = [];

    private readonly int _most;

    private ObjectDrawing(LevelBounds box, int most)
    {
        (_box, _most) = (box, most);
    }

    /// <summary>Where a place in the world is on the drawing, before it is made to fit.</summary>
    public static Vector2 Flat(Vector3 point)
    {
        return new Vector2((point.X - point.Z) * 0.87f, (point.X + point.Z) * 0.42f - point.Y);
    }

    /// <param name="objects">What is on it. Those without a form are left out.</param>
    /// <param name="box">What the sizes are measured on.</param>
    /// <param name="most">How many parts it has at most.</param>
    public static ObjectDrawing Of(IReadOnlyList<SceneObject> objects, LevelBounds box, int most = MostParts)
    {
        var drawing = new ObjectDrawing(box, most);
        foreach (var item in objects.Count <= most ? objects : [.. Largest(objects, most)])
        {
            drawing.Add(item);
        }

        // Only a single block has lines behind it that say something. In a house they would be a tangle.
        if (objects is [{ Shape: null, Solid: not null } block])
        {
            drawing.AddHidden(block);
        }

        drawing._sides.Sort((a, b) => a.Depth.CompareTo(b.Depth));
        return drawing;
    }

    /// <summary>Draws it into a part of a canvas, and says where the corners of its box are there.</summary>
    /// <returns>From a place in the world to one on the canvas.</returns>
    public Func<Vector3, Vector2> Draw(ICanvas canvas, Vector2 from, Vector2 to)
    {
        var (low, high) = (new Vector2(float.MaxValue), new Vector2(float.MinValue));
        foreach (var corner in _box.Corners().Select(Flat).Concat(_box.Size.Length() > 0 ? [] : _sides.SelectMany(side => side.Corners)))
        {
            (low, high) = (Vector2.Min(low, corner), Vector2.Max(high, corner));
        }

        var room = to - from;
        var scale = Math.Min(room.X / Math.Max(high.X - low.X, 1e-4f), room.Y / Math.Max(high.Y - low.Y, 1e-4f));
        var offset = from + (room - (high - low) * scale) * 0.5f - low * scale;
        foreach (var side in _sides)
        {
            side.Draw(canvas, scale, offset, _sides.Count > 60 ? ThemeColor.Muted : ThemeColor.Text);
        }

        foreach (var (start, end) in _hidden)
        {
            Dashed(canvas, start * scale + offset, end * scale + offset, ThemeColor.Faint);
        }

        return place => Flat(place) * scale + offset;
    }

    private static void Dashed(ICanvas canvas, Vector2 from, Vector2 to, ThemeColor color)
    {
        var (way, length) = (to - from, (to - from).Length());
        for (var at = 0f; at < length; at += Dash * 2)
        {
            canvas.Line(from + way * (at / length), from + way * (Math.Min(at + Dash, length) / length), color, 1);
        }
    }

    private static IEnumerable<SceneObject> Largest(IReadOnlyList<SceneObject> objects, int most)
    {
        // A short list of the largest ones and not a sorted list of all, because a group can have fifty thousand.
        var kept = new PriorityQueue<SceneObject, float>();
        foreach (var item in objects)
        {
            var size = item.Bounds.Size.LengthSquared();
            if (kept.Count < most)
            {
                kept.Enqueue(item, size);
            }
            else
            {
                kept.EnqueueDequeue(item, size);
            }
        }

        return kept.UnorderedItems.Select(pair => pair.Element);
    }

    private void Add(SceneObject item)
    {
        if (item.Shape is not { } shape)
        {
            AddFaces(item.Points, item.Faces, item.Bounds);
            return;
        }

        foreach (var box in shape.BoxLines.Take(_most))
        {
            box.At(item.Pose, out var center, out var x, out var y, out var z);
            AddBox(center, x, y, z);
        }

        foreach (var mesh in shape.Meshes.Take(_most))
        {
            var points = Array.ConvertAll(mesh.Points, point => item.Pose.ToWorld(point).ToVector3());
            AddFaces(points, Array.ConvertAll(mesh.Faces, face => face with { Normal = item.Pose.DirectionToWorld(face.Normal).ToVector3() }), LevelBounds.Around(points) ?? item.Bounds);
        }
    }

    // What has very many sides is only a box here when there is much already.
    private void AddFaces(Vector3[] points, IReadOnlyList<SceneFace> faces, LevelBounds box)
    {
        if (_sides.Count + faces.Count > _most * SidesPerPart)
        {
            var half = box.Size * 0.5f;
            AddBox(box.Center, new Vector3(half.X, 0, 0), new Vector3(0, half.Y, 0), new Vector3(0, 0, half.Z));
            return;
        }

        foreach (var face in faces)
        {
            AddSide(face.Normal, Array.ConvertAll(face.Corners, corner => points[corner]), face.Triangles);
        }
    }

    private void AddBox(Vector3 center, Vector3 x, Vector3 y, Vector3 z)
    {
        var corners = new Vector3[8];
        for (var i = 0; i < 8; i++)
        {
            corners[i] = center + x * ((i & 1) == 0 ? -1 : 1) + y * ((i & 2) == 0 ? -1 : 1) + z * ((i & 4) == 0 ? -1 : 1);
        }

        Vector3[] normals = [x, y, z, x * -1, y * -1, z * -1];
        for (var i = 0; i < 6; i++)
        {
            AddSide(normals[i], Array.ConvertAll(BoxSides[i], corner => corners[corner]), null);
        }
    }

    private void AddSide(Vector3 normal, Vector3[] corners, int[]? triangles)
    {
        if (!IsSeen(normal))
        {
            return;
        }

        var middle = corners.Aggregate(Vector3.Zero, (sum, corner) => sum + corner) * (1f / corners.Length);
        var (x, y, z) = (Math.Abs(normal.X), Math.Abs(normal.Y), Math.Abs(normal.Z));
        // Light from above, and one side darker than the other.
        var color = y >= x && y >= z ? ThemeColor.Pressed : x >= z ? ThemeColor.Hover : ThemeColor.Field;
        // Four corners or three are cut in one way only, and then the whole side can be filled at once.
        _sides.Add(new Side(Vector3.Dot(middle, Towards), Array.ConvertAll(corners, Flat), corners.Length <= 4 ? null : triangles, color));
    }

    private void AddHidden(SceneObject block)
    {
        var seen = new HashSet<(int, int)>();
        foreach (var face in block.Faces.Where(face => IsSeen(face.Normal)))
        {
            for (var i = 0; i < face.Corners.Length; i++)
            {
                var (a, b) = (face.Corners[i], face.Corners[(i + 1) % face.Corners.Length]);
                seen.Add((Math.Min(a, b), Math.Max(a, b)));
            }
        }

        _hidden.AddRange(block.Edges.Where(edge => !seen.Contains((Math.Min(edge.From, edge.To), Math.Max(edge.From, edge.To))))
            .Select(edge => (Flat(block.Points[edge.From]), Flat(block.Points[edge.To]))));
    }

    // Where one looks from. Everything on a line in this direction is at the same place on the drawing, see Flat.
    private static Vector3 Towards => new(1, 0.84f, 1);

    private static bool IsSeen(Vector3 normal)
    {
        return Vector3.Dot(normal, Towards) > 1e-5f;
    }

    private sealed record Side(float Depth, Vector2[] Corners, int[]? Triangles, ThemeColor Color)
    {
        public void Draw(ICanvas canvas, float scale, Vector2 offset, ThemeColor lines)
        {
            var corners = Array.ConvertAll(Corners, corner => corner * scale + offset);
            if (Triangles == null)
            {
                canvas.Area(corners, Color);
            }
            else
            {
                for (var i = 0; i + 2 < Triangles.Length; i += 3)
                {
                    canvas.Triangle(corners[Triangles[i]], corners[Triangles[i + 1]], corners[Triangles[i + 2]], Color);
                }
            }

            for (var i = 0; i < corners.Length; i++)
            {
                canvas.Line(corners[i], corners[(i + 1) % corners.Length], lines, 1);
            }
        }
    }
}
