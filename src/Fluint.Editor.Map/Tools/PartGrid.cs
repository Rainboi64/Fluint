//
// PartGrid.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;

namespace Fluint.Editor.Map.Tools;

/// <summary>The corners and lines on the surface of solids, to show into how many parts it is divided. Only what looks at the viewer is drawn.</summary>
internal sealed class PartGrid
{
    // Nearer to each other on the screen than this, in points, the marks of corners would hide everything.
    private const float LeastBetweenDots = 11;

    private readonly Vector3[] _corners;
    private readonly Side[] _sides;
    private readonly List<(Solid Solid, Pose Pose)> _solids;
    private readonly Line[] _lines;
    private readonly float _usual;

    /// <param name="solids">With their places.</param>
    /// <param name="ways">The three directions that are counted.</param>
    public PartGrid(List<(Solid Solid, Pose Pose)> solids, IReadOnlyList<Vector3> ways)
    {
        _solids = solids;
        List<Vector3> corners = [];
        List<Side> sides = [];
        List<Line> lines = [];
        foreach (var (solid, pose) in solids)
        {
            var index = new Dictionary<int, int>();
            foreach (var vertex in solid.Vertices)
            {
                index.Add(vertex.Id, corners.Count);
                corners.Add(pose.ToWorld(vertex.Position).ToVector3());
            }

            var sideOf = new Dictionary<int, int>();
            foreach (var face in solid.Faces)
            {
                sideOf.Add(face.Id, sides.Count);
                sides.Add(new Side(corners[index[face.Vertices[0]]], pose.DirectionToWorld(solid.Normal(face)).ToVector3()));
            }

            var halves = solid.Topology.HalfEdges;
            for (var i = 0; i < halves.Length; i++)
            {
                var (half, twin) = (halves[i], halves[i].Twin);
                if (twin >= 0 && (twin < i || halves[twin].FaceId == half.FaceId))
                {
                    continue; // Once is enough, and the line to a hole in a face is no edge.
                }

                var (from, to, one) = (index[half.From], index[half.To], sideOf[half.FaceId]);
                var other = twin < 0 ? one : sideOf[halves[twin].FaceId];
                var along = corners[to] - corners[from];
                lines.Add(new Line(from, to, one, other, AxisOf(along, sides[one].Normal), AxisOf(along, sides[other].Normal)));
                _usual += along.Length();
            }
        }

        (_corners, _sides, _lines) = ([.. corners], [.. sides], [.. lines]);
        _usual /= Math.Max(_lines.Length, 1);

        // On its face a line lies between two parts of the direction that crosses it.
        int AxisOf(Vector3 along, Vector3 normal)
        {
            var across = Vector3.Cross(normal, along);
            return Enumerable.Range(0, 3).MaxBy(axis => Math.Abs(Vector3.Dot(across, ways[axis])));
        }
    }

    public int Points => _corners.Length;

    public bool IsOf(List<(Solid Solid, Pose Pose)> solids)
    {
        return solids.Count == _solids.Count && solids.Zip(_solids).All(pair => ReferenceEquals(pair.First.Solid, pair.Second.Solid) && pair.First.Pose == pair.Second.Pose);
    }

    /// <param name="painter">Of one view.</param>
    /// <param name="axis">The direction that is counted, or null for all.</param>
    public void Draw(IMapPainter painter, int? axis)
    {
        var view = painter.View;
        var isSeen = Array.ConvertAll(_sides, side => Vector3.Dot(side.Normal, view.IsFlat ? -view.Forward : view.Camera.Position - side.Corner) > 1e-5f);
        var isMarked = new bool[_corners.Length];
        foreach (var line in _lines)
        {
            var (first, second) = (isSeen[line.First], isSeen[line.Second]);
            if (!first && !second)
            {
                continue;
            }

            var isActive = axis == null || first && line.FirstAxis == axis || second && line.SecondAxis == axis;
            painter.Line(_corners[line.From], _corners[line.To], isActive ? ThemeColor.Accent : ThemeColor.Muted, isActive ? 1.5f : 1);
            (isMarked[line.From], isMarked[line.To]) = (true, true);
        }

        for (var i = 0; i < _corners.Length; i++)
        {
            if (isMarked[i] && _usual / view.MetresPerPoint(_corners[i]) >= LeastBetweenDots && view.TryToScreen(_corners[i], out var at))
            {
                painter.Fill(at - new Vector2(2, 2), at + new Vector2(2, 2), ThemeColor.Text);
            }
        }
    }

    private readonly record struct Side(Vector3 Corner, Vector3 Normal);

    private readonly record struct Line(int From, int To, int First, int Second, int FirstAxis, int SecondAxis);
}
