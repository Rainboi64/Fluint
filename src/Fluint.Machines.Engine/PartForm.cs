//
// PartForm.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Engine;

/// <summary>A line through round things, and where along it they are.</summary>
/// <param name="Point">On the line. Everything along it is counted from here.</param>
/// <param name="Axis">With length 1.</param>
internal sealed record AxisLine(Double3 Point, Double3 Axis)
{
    /// <summary>The round edges on it.</summary>
    public List<RoundEdge> Edges
    {
        get;
    } = [];

    /// <summary>Of the largest one.</summary>
    public double Radius => Edges.Count > 0 ? Edges.Max(edge => edge.Radius) : 0;

    public double Along(Double3 point)
    {
        return Double3.Dot(point - Point, Axis);
    }

    public bool Has(Double3 center, Double3 axis)
    {
        return Double3.Cross(Axis, axis).Length < 1e-3 && Double3.Cross(center - Point, Axis).Length < 2e-3;
    }
}

/// <summary>From where to where, along a line.</summary>
internal readonly record struct Stretch(double From, double To)
{
    public double Length => To - From;

    public double Middle => (From + To) / 2;

    /// <summary>What both have. Its length is below 0 when there is a gap, and that is the gap.</summary>
    public Stretch Shared(Stretch other)
    {
        return new Stretch(Math.Max(From, other.From), Math.Min(To, other.To));
    }
}

/// <summary>A box in some directions, as the distances from the origin along each.</summary>
internal readonly record struct TurnedBox(Stretch A, Stretch B, Stretch C)
{
    public Stretch this[int axis] => axis switch { 0 => A, 1 => B, _ => C };

    public TurnedBox Union(TurnedBox other)
    {
        return new TurnedBox(Both(A, other.A), Both(B, other.B), Both(C, other.C));

        static Stretch Both(Stretch one, Stretch two)
        {
            return new Stretch(Math.Min(one.From, two.From), Math.Max(one.To, two.To));
        }
    }

    public TurnedBox Shared(TurnedBox other)
    {
        return new TurnedBox(A.Shared(other.A), B.Shared(other.B), C.Shared(other.C));
    }
}

/// <summary>Measures blocks along lines. What it finds out about a solid it keeps as long as the solid lives.</summary>
internal sealed class PartForm(IRoundEdges edges, ILevelQueries queries)
{
    private const int MostLines = 64, FewestToothCorners = 20;

    // How much of a side has to be flat for something to lie on it.
    private const double LeastFlat = 0.25;

    private readonly ConditionalWeakTable<Solid, IReadOnlyList<RoundEdge>> _round = [];
    private readonly ConditionalWeakTable<Solid, SolidSurface> _surfaces = [];

    /// <summary>Everything round on a piece, gears too. A gear is as large as its teeth reach.</summary>
    public IEnumerable<RoundEdge> RoundOf(LevelPiece piece)
    {
        return piece.Box != null || piece.Solid is not { } solid ? []
            : _round.GetValue(solid, FindRound).Select(edge => edge with { Center = piece.Pose.ToWorld(edge.Center), Axis = piece.Pose.DirectionToWorld(edge.Axis).Normalized() });
    }

    private IReadOnlyList<RoundEdge> FindRound(Solid solid)
    {
        var found = edges.Of(solid, Pose.Identity).ToList();
        foreach (var face in solid.Faces.Where(face => face.Vertices.Length >= FewestToothCorners).OrderByDescending(face => face.Vertices.Length).Take(2))
        {
            var normal = solid.Normal(face);
            var outline = solid.Loops(face).MaxBy(loop => loop.Length);
            var center = PolygonMath.Center(outline.Select(id => (Double3)solid.Position(id)).ToArray());
            if (edges.TeethOf(solid, Pose.Identity, center, normal) is { } teeth)
            {
                // The corners of the teeth may be uneven, so what is exactly round says better where the middle is.
                var middle = found.Where(edge => Double3.Cross(edge.Axis, normal).Length < 1e-3 && Double3.Cross(edge.Center - center, normal).Length < teeth.Most * 0.01)
                    .Select(edge => (Double3?)edge.Center).FirstOrDefault() ?? center;
                found.Add(new RoundEdge(middle, normal, teeth.Most, teeth.IsInside, true));
            }
        }

        return found;
    }

    public List<AxisLine> LinesOf(IEnumerable<LevelPiece> pieces)
    {
        var lines = new List<AxisLine>();
        foreach (var edge in pieces.SelectMany(RoundOf).OrderByDescending(edge => edge.Radius))
        {
            var line = lines.Find(line => line.Has(edge.Center, edge.Axis));
            if (line == null)
            {
                if (lines.Count == MostLines)
                {
                    continue;
                }

                lines.Add(line = new AxisLine(edge.Center, edge.Axis));
            }

            line.Edges.Add(edge);
        }

        return lines;
    }

    /// <summary>Where a line is inside of a piece.</summary>
    public List<Stretch> Inside(LevelPiece piece, Double3 point, Double3 axis)
    {
        if (piece.Bounds() is not { } bounds || Double3.Cross((Double3)bounds.Center - point, axis).Length > bounds.Size.Length() / 2 + 1e-3)
        {
            return [];
        }

        // A little beside it, because many edges of a round thing meet exactly in its middle.
        var (u, v) = PolygonMath.PlaneAxes(axis);
        var (from, along) = (piece.Pose.ToLocal(point + u * 3.7e-4 + v * 6.1e-4), piece.Pose.DirectionToLocal(axis));
        var hits = new List<double>();
        foreach (var triangle in SurfaceOf(piece).Triangles)
        {
            // Möller and Trumbore: where the line goes through the plane, in the coordinates of the triangle.
            var (ab, ac) = (triangle.B - triangle.A, triangle.C - triangle.A);
            var cross = Double3.Cross(along, ac);
            var determinant = Double3.Dot(ab, cross);
            if (Math.Abs(determinant) < 1e-14)
            {
                continue;
            }

            var offset = from - triangle.A;
            var a = Double3.Dot(offset, cross) / determinant;
            var other = Double3.Cross(offset, ab);
            var b = Double3.Dot(along, other) / determinant;
            if (a >= 0 && b >= 0 && a + b <= 1)
            {
                hits.Add(Double3.Dot(ac, other) / determinant);
            }
        }

        hits.Sort();
        var found = new List<Stretch>();
        for (var i = 0; hits.Count % 2 == 0 && i < hits.Count; i += 2)
        {
            if (hits[i + 1] - hits[i] > 1e-6)
            {
                found.Add(new Stretch(hits[i], hits[i + 1]));
            }
        }

        return found;
    }

    /// <summary>The box around some pieces, in three directions at right angles.</summary>
    public static TurnedBox BoxOf(IEnumerable<LevelPiece> pieces, Double3[] axes)
    {
        TurnedBox? found = null;
        foreach (var piece in pieces)
        {
            var corners = piece.Box is { } box ? box.Bounds.Corners().Select(corner => piece.Pose.ToWorld(corner)) : piece.Solid!.Vertices.Select(vertex => piece.Pose.ToWorld(vertex.Position));
            var (least, most) = (new[] { double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity }, new[] { double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity });
            foreach (var corner in corners)
            {
                for (var i = 0; i < 3; i++)
                {
                    var along = Double3.Dot(corner, axes[i]);
                    (least[i], most[i]) = (Math.Min(least[i], along), Math.Max(most[i], along));
                }
            }

            var own = new TurnedBox(new Stretch(least[0], most[0]), new Stretch(least[1], most[1]), new Stretch(least[2], most[2]));
            found = found?.Union(own) ?? own;
        }

        return found ?? default;
    }

    /// <summary>Whether two pieces are as near as this, after their boxes have shown that they may be.</summary>
    public bool Touches(LevelPiece one, LevelPiece other, double gap)
    {
        var relation = queries.Compare(one.Solid!, one.Pose, other.Solid!, other.Pose);
        return relation.Relation != SolidRelation.Apart || relation.Gap <= gap;
    }

    /// <summary>Whether a piece is curved where it is touched along a direction, like the side of a wheel or a cam. What lies there is pushed and rolled away, and not held.</summary>
    public static bool IsCurvedAlong(LevelPiece piece, Double3 normal)
    {
        if (piece.Box != null || piece.Solid is not { } solid)
        {
            return false;
        }

        var own = piece.Pose.DirectionToLocal(normal).Normalized();
        var cap = solid.Faces.Where(face => face.Vertices.Length >= FewestToothCorners).MaxBy(face => face.Vertices.Length);
        if (cap == null || solid.Normal(cap) is var axis && Math.Abs(Double3.Dot(axis, own)) > 0.1)
        {
            return false;
        }

        // Along it and across: a plate with round corners is flat for most of its side.
        var across = Double3.Cross(axis, own).Normalized();
        var flat = solid.Faces.Where(face => Math.Abs(Double3.Dot(solid.Normal(face), own)) > 0.999).Select(face => WidthOf(solid.Corners(face))).DefaultIfEmpty(0).Max();
        return flat < WidthOf(solid.Corners(cap)) * LeastFlat;

        double WidthOf(Double3[] corners)
        {
            return corners.Max(corner => Double3.Dot(corner, across)) - corners.Min(corner => Double3.Dot(corner, across));
        }
    }

    private SolidSurface SurfaceOf(LevelPiece piece)
    {
        return _surfaces.GetValue(piece.Solid!, queries.SurfaceOf);
    }
}
