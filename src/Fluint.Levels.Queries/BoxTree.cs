//
// BoxTree.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Levels.Queries;

/// <summary>A box in double precision.</summary>
internal readonly record struct Box(Double3 Min, Double3 Max)
{
    public static Box Around(IEnumerable<Double3> points)
    {
        var (min, max) = (new Double3(double.MaxValue, double.MaxValue, double.MaxValue), new Double3(double.MinValue, double.MinValue, double.MinValue));
        foreach (var p in points)
        {
            min = new Double3(Math.Min(min.X, p.X), Math.Min(min.Y, p.Y), Math.Min(min.Z, p.Z));
            max = new Double3(Math.Max(max.X, p.X), Math.Max(max.Y, p.Y), Math.Max(max.Z, p.Z));
        }

        return new Box(min, max);
    }

    public static Box Union(Box a, Box b)
    {
        return new Box(new Double3(Math.Min(a.Min.X, b.Min.X), Math.Min(a.Min.Y, b.Min.Y), Math.Min(a.Min.Z, b.Min.Z)),
            new Double3(Math.Max(a.Max.X, b.Max.X), Math.Max(a.Max.Y, b.Max.Y), Math.Max(a.Max.Z, b.Max.Z)));
    }

    public IEnumerable<Double3> Corners()
    {
        for (var i = 0; i < 8; i++)
        {
            yield return new Double3((i & 1) == 0 ? Min.X : Max.X, (i & 2) == 0 ? Min.Y : Max.Y, (i & 4) == 0 ? Min.Z : Max.Z);
        }
    }

    /// <summary>
    ///     How far away it is at least, for a search in this direction from this point (zero: in all directions). Infinite when the
    ///     search does not meet it. Always a little too small, so that rounding never leaves out the answer.
    /// </summary>
    public double DistanceFrom(Double3 point, Double3 along)
    {
        var margin = 1e-6 * (1 + Math.Abs(point.X) + Math.Abs(point.Y) + Math.Abs(point.Z));
        if (along == Double3.Zero)
        {
            var x = Math.Max(0, Math.Max(Min.X - point.X, point.X - Max.X));
            var y = Math.Max(0, Math.Max(Min.Y - point.Y, point.Y - Max.Y));
            var z = Math.Max(0, Math.Max(Min.Z - point.Z, point.Z - Max.Z));
            return Math.Max(0, Math.Sqrt(x * x + y * y + z * z) - margin);
        }

        var (from, to) = (double.NegativeInfinity, double.PositiveInfinity);
        for (var axis = 0; axis < 3; axis++)
        {
            var (min, max) = (Min[axis] - margin - point[axis], Max[axis] + margin - point[axis]);
            if (Math.Abs(along[axis]) < 1e-12)
            {
                if (min > 0 || max < 0)
                {
                    return double.PositiveInfinity;
                }

                continue;
            }

            var (a, b) = (min / along[axis], max / along[axis]);
            (from, to) = (Math.Max(from, Math.Min(a, b)), Math.Min(to, Math.Max(a, b)));
        }

        return from > to ? double.PositiveInfinity : from <= 0 && to >= 0 ? 0 : Math.Max(0, Math.Min(Math.Abs(from), Math.Abs(to)) - margin);
    }
}

/// <summary>
///     Finds the boxes near a point without looking at all of them, by keeping them in larger and larger boxes. (A <i>bounding
///     volume hierarchy</i>.)
/// </summary>
internal sealed class BoxTree
{
    private const int MostInLeaf = 4;

    private readonly Box[] _boxes;
    private readonly int[] _order;
    private readonly List<Node> _nodes = [];

    public BoxTree(Box[] boxes)
    {
        _boxes = boxes;
        _order = new int[boxes.Length];
        for (var i = 0; i < _order.Length; i++)
        {
            _order[i] = i;
        }

        if (boxes.Length > 0)
        {
            Build(0, boxes.Length);
        }
    }

    public Box? Bounds => _nodes.Count > 0 ? _nodes[0].Box : null;

    /// <summary>Visits every box that may be nearer than what was found so far, the near ones first.</summary>
    /// <param name="point">From where.</param>
    /// <param name="along">A direction, or zero for all.</param>
    /// <param name="nearest">How far the best one is so far. Also those that are exactly as far are visited, so that the caller can decide between them.</param>
    /// <param name="visit">Gets the number of the box.</param>
    public void Search(Double3 point, Double3 along, Func<double> nearest, Action<int> visit)
    {
        if (_nodes.Count > 0 && _nodes[0].Box.DistanceFrom(point, along) is var distance && double.IsFinite(distance) && distance <= nearest())
        {
            Search(0, point, along, nearest, visit);
        }
    }

    private void Search(int index, Double3 point, Double3 along, Func<double> nearest, Action<int> visit)
    {
        var node = _nodes[index];
        if (node.Second == 0)
        {
            for (var i = node.Start; i < node.Start + node.Count; i++)
            {
                var distance = _boxes[_order[i]].DistanceFrom(point, along);
                if (double.IsFinite(distance) && distance <= nearest())
                {
                    visit(_order[i]);
                }
            }

            return;
        }

        var (first, second) = (index + 1, node.Second);
        var (a, b) = (_nodes[first].Box.DistanceFrom(point, along), _nodes[second].Box.DistanceFrom(point, along));
        if (b < a)
        {
            (first, second, a, b) = (second, first, b, a);
        }

        if (double.IsFinite(a) && a <= nearest())
        {
            Search(first, point, along, nearest, visit);
        }

        if (double.IsFinite(b) && b <= nearest())
        {
            Search(second, point, along, nearest, visit);
        }
    }

    // The first half is always the next node, so only the place of the second one is kept.
    private void Build(int start, int count)
    {
        var box = _boxes[_order[start]];
        for (var i = start + 1; i < start + count; i++)
        {
            box = Box.Union(box, _boxes[_order[i]]);
        }

        var index = _nodes.Count;
        _nodes.Add(new Node(box, start, count, 0));
        if (count <= MostInLeaf)
        {
            return;
        }

        var size = box.Max - box.Min;
        var axis = size.X >= size.Y && size.X >= size.Z ? 0 : size.Y >= size.Z ? 1 : 2;
        Array.Sort(_order, start, count, Comparer<int>.Create((a, b) =>
            (_boxes[a].Min[axis] + _boxes[a].Max[axis]).CompareTo(_boxes[b].Min[axis] + _boxes[b].Max[axis]) is var order and not 0 ? order : a.CompareTo(b)));
        Build(start, count / 2);
        _nodes[index] = new Node(box, start, count, _nodes.Count);
        Build(start + count / 2, count - count / 2);
    }

    private readonly record struct Node(Box Box, int Start, int Count, int Second);
}
