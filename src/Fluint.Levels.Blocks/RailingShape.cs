//
// RailingShape.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Levels.Blocks;

/// <summary>A handrail that follows a line, and posts that reach exactly up to it. All rails are one solid and all posts another.</summary>
/// <remarks>
///     A solid may consist of several pieces, so a railing with fifty posts is two objects, not fifty-one.
/// </remarks>
internal sealed class RailingShape(string material)
{
    public const double RailWidth = 0.06;
    public const double RailHeight = 0.05;
    public const double PostWidth = 0.04;

    private readonly SolidBuilder _posts = new() { Material = material };
    private readonly SolidBuilder _rails = new() { Material = material };
    private readonly List<(Double3 A, Double3 B, Double3 C)> _underside = [];

    public Solid Posts => _posts.Build();

    public Solid Rails => _rails.Build();

    /// <summary>Adds a rail as one smooth piece.</summary>
    /// <param name="line">The middle of its underside.</param>
    /// <param name="sideways">
    ///     For each point, the horizontal way from the middle to the right edge. In a corner that is longer than half the
    ///     width, so that the rail is equally wide on both sides of it (a <i>mitre</i>).
    /// </param>
    public void AddRail(IReadOnlyList<Double3> line, IReadOnlyList<Double3> sideways)
    {
        var up = new Double3(0, RailHeight, 0);
        var rings = line.Zip(sideways, (point, side) => new[]
        {
            _rails.AddVertex(point - side), _rails.AddVertex(point + side), _rails.AddVertex(point + side + up), _rails.AddVertex(point - side + up)
        }).ToList();
        _rails.AddFace(rings[0].Reverse().ToArray());
        _rails.AddFace(rings[^1]);
        for (var i = 0; i + 1 < rings.Count; i++)
        {
            for (var side = 0; side < 4; side++)
            {
                var next = (side + 1) % 4;
                var quad = new[] { rings[i][side], rings[i][next], rings[i + 1][next], rings[i + 1][side] };
                AddFlat(_rails, quad);
                if (side == 0)
                {
                    var p = quad.Select(id => (Double3)_rails.GetPosition(id)).ToArray();
                    _underside.Add((p[0], p[1], p[2]));
                    _underside.Add((p[0], p[2], p[3]));
                }
            }
        }
    }

    /// <summary>Adds a square post under the rail that was added before.</summary>
    /// <param name="foot">Where its middle stands.</param>
    /// <param name="along">The horizontal direction of the rail there.</param>
    /// <param name="ground">The height of the floor at a point, when it is not flat.</param>
    public void AddPost(Double3 foot, Double3 along, Func<Double3, double>? ground = null)
    {
        along = along.Normalized() * (PostWidth / 2);
        var across = new Double3(-along.Z, 0, along.X);
        Double3[] square = [foot - along - across, foot + along - across, foot + along + across, foot - along + across];
        var low = square.Select(corner => _posts.AddVertex(corner with { Y = ground?.Invoke(corner) ?? foot.Y })).ToArray();
        var high = square.Select(corner => _posts.AddVertex(corner with { Y = Underside(corner) })).ToArray();
        AddFlat(_posts, low.Reverse().ToArray());
        AddFlat(_posts, high);
        for (var i = 0; i < 4; i++)
        {
            var next = (i + 1) % 4;
            _posts.AddFace(low[i], low[next], high[next], high[i]);
        }
    }

    // The top of a rail that turns and climbs at the same time is twisted; two triangles are always flat.
    private static void AddFlat(SolidBuilder builder, int[] quad)
    {
        if (PolygonMath.Unevenness(quad.Select(id => (Double3)builder.GetPosition(id)).ToArray()) < Solid.Tolerance / 4)
        {
            builder.AddFace(quad);
            return;
        }

        builder.AddFace(quad[0], quad[1], quad[2]);
        builder.AddFace(quad[0], quad[2], quad[3]);
    }

    // The lowest part of the rail above the point.
    private double Underside(Double3 point)
    {
        var best = double.PositiveInfinity;
        foreach (var (a, b, c) in _underside)
        {
            var normal = Double3.Cross(b - a, c - a);
            if (Math.Abs(normal.Y) < 1e-12 || !(Covers(a, b) && Covers(b, c) && Covers(c, a)))
            {
                continue;
            }

            var y = a.Y - (normal.X * (point.X - a.X) + normal.Z * (point.Z - a.Z)) / normal.Y;
            if (y > point.Y)
            {
                best = Math.Min(best, y);
            }

            bool Covers(Double3 from, Double3 to)
            {
                var turn = (to.X - from.X) * (point.Z - from.Z) - (to.Z - from.Z) * (point.X - from.X);
                return turn * Math.Sign(-normal.Y) >= -1e-7;
            }
        }

        return double.IsFinite(best) ? best : throw new InvalidOperationException("A post is not under its rail.");
    }
}
