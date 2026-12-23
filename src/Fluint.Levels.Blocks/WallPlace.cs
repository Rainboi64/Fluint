//
// WallPlace.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Blocks;

/// <summary>
///     A place on a wall, with directions of its own: x along the wall, y up and z through the wall towards its front.
///     The origin is in the middle of the wall's thickness, at the height the opening stands on.
/// </summary>
/// <remarks>Doors and windows are described in these coordinates, so they do not care which way the wall runs.</remarks>
internal sealed class WallPlace
{
    private readonly IEditContext _context;
    private readonly Entity _wall;
    private readonly Double3 _origin;
    private readonly Double3 _along;
    private readonly Double3 _front;

    private WallPlace(IEditContext context, Entity wall, Double3 origin, Double3 front, double thickness)
    {
        _context = context;
        _wall = wall;
        _origin = origin;
        _front = front;
        _along = Double3.Cross(new Double3(0, 1, 0), front);
        Thickness = thickness;
        Degrees = Math.Atan2(-_along.Z, _along.X) * 180 / Math.PI;
    }

    public double Thickness
    {
        get;
    }

    /// <summary>How far the wall is turned from running west to east with its front to the south.</summary>
    private double Degrees
    {
        get;
    }

    private bool IsAlongAnAxis => Math.Abs(Degrees / 90 - Math.Round(Degrees / 90)) < 1e-5;

    /// <summary>Finds the wall under a point and makes sure that an opening fits there.</summary>
    /// <param name="context">The edit.</param>
    /// <param name="wall">The solid.</param>
    /// <param name="at">A point near the middle of the opening. Its height does not matter.</param>
    /// <param name="floor">The height of the floor, or null for the bottom of the wall.</param>
    /// <param name="sill">How high above the floor the opening starts.</param>
    /// <param name="width">Of the opening.</param>
    /// <param name="height">Of the opening.</param>
    /// <param name="front">Which side to call the front. Null chooses the one that looks away from the middle of the wall's group.</param>
    /// <exception cref="LevelEditException">It does not fit, or there is no wall.</exception>
    public static WallPlace Find(IEditContext context, Entity wall, Vector3 at, float? floor, double sill, double width, double height,
        HorizontalDirection? front)
    {
        var document = context.Document;
        var name = document.NameOf(wall);
        if (!document.TryGetSolid(wall, out var solid) || document.BoundsOf(wall) is not { } bounds)
        {
            throw new LevelEditException("not_a_solid", $"{name} is not a solid.", "Name the wall itself, for example \"house.south\".");
        }

        var pose = document.PoseOf(wall);
        var bottom = (floor ?? bounds.Min.Y) + sill;
        if (bottom < bounds.Min.Y - Solid.Tolerance || bottom + height > bounds.Max.Y + Solid.Tolerance)
        {
            throw new LevelEditException("does_not_fit",
                FormattableString.Invariant($"The opening would reach from {bottom:0.###} to {bottom + height:0.###} m, but {name} from {bounds.Min.Y:0.###} to {bounds.Max.Y:0.###} m."),
                "Make it lower, or move it up or down.");
        }

        // The directions the upright sides face, those with the most area first: a wall is longer than it is thick.
        var sides = solid.Faces.Select(face => (Corners: solid.Corners(face).Select(pose.ToWorld).ToArray(), Normal: pose.DirectionToWorld(solid.Normal(face))))
            .Where(side => Math.Abs(side.Normal.Y) < 1e-3).ToList();
        var middle = new Double3(at.X, bottom + height / 2, at.Z);
        (Double3 Across, double From, double To)? found = null;
        foreach (var across in Directions(sides))
        {
            // The closest stretch of wall on a line through the point.
            var spans = Spans(sides, middle, across);
            if (spans.Count > 0)
            {
                var (from, to) = spans.MinBy(span => Math.Max(0, Math.Max(span.From, -span.To)));
                if (found == null || to - from < found.Value.To - found.Value.From - 1e-3)
                {
                    found = (across, from, to);
                }

                break; // The side with the most area decides, unless there is no wall in that direction here.
            }
        }

        if (found is not { } hit)
        {
            throw new LevelEditException("no_wall_here",
                FormattableString.Invariant($"{name} has no wall at [{at.X:0.###}, {at.Z:0.###}] at the height of the opening ({middle.Y:0.###} m): it is beside the wall, or there is an opening already."),
                FormattableString.Invariant($"{name} reaches from [{bounds.Min.X:0.###}, {bounds.Min.Z:0.###}] to [{bounds.Max.X:0.###}, {bounds.Max.Z:0.###}] (x, z)."));
        }

        var towards = front is { } side ? (Double3)side.ToDirection().ToVector() : AwayFromTheGroup(document, wall, middle);
        var outwards = Double3.Dot(hit.Across, towards) < -1e-9 ? -hit.Across : hit.Across;
        var origin = middle + hit.Across * ((hit.From + hit.To) / 2);
        var place = new WallPlace(context, wall, origin with { Y = bottom }, outwards, hit.To - hit.From);
        place.CheckFits(sides, name, bounds, width, height);
        return place;
    }

    public Entity Box(Block block, string part, Double3 min, Double3 max, string material)
    {
        var name = $"{block.Name}.{part}";
        var (low, high) = Corners(min, max);
        _context.Do("create_box", new { Min = low, Max = high, Name = name, Material = material, Group = block.Name });
        Turn(name);
        return _context.Find(name);
    }

    /// <summary>Cuts a hole into the wall or, when named, into another solid.</summary>
    public void Cut(Double3 min, Double3 max, string? material, string? what = null)
    {
        var (low, high) = Corners(min, max);
        _context.Do("subtract", new
        {
            Objects = new[] { what ?? _context.Document.NameOf(_wall) }, Min = low, Max = high, Material = material,
            Degrees = IsAlongAnAxis ? 0f : (float)Degrees
        });
    }

    public Vector3 ToWorld(Double3 p)
    {
        return (_origin + _along * p.X + new Double3(0, p.Y, 0) + _front * p.Z).ToVector3();
    }

    // The corners of a box in world space. For a slanted wall, those of the box before it is turned about its middle.
    private (Vector3 Min, Vector3 Max) Corners(Double3 min, Double3 max)
    {
        if (IsAlongAnAxis)
        {
            var box = LevelBounds.FromCorners(ToWorld(min), ToWorld(max));
            return (box.Min, box.Max);
        }

        Double3 middle = ToWorld((min + max) / 2);
        var half = (max - min) / 2;
        return ((middle - half).ToVector3(), (middle + half).ToVector3());
    }

    private void Turn(string name)
    {
        if (!IsAlongAnAxis)
        {
            _context.Do("rotate", new { Objects = new[] { name }, Axis = LevelAxis.Y, Degrees = (float)Degrees });
        }
    }

    private void CheckFits(List<(Double3[] Corners, Double3 Normal)> sides, string name, LevelBounds bounds, double width, double height)
    {
        const double edge = 2e-3; // Not on the very edge, where a rounding error decides what is inside.
        for (var i = 0; i <= 6; i++)
        {
            for (var j = 0; j <= 6; j++)
            {
                var x = (width / 2 - edge) * (i / 3.0 - 1);
                var point = _origin + _along * x + new Double3(0, edge + (height - 2 * edge) * j / 6, 0);
                if (Spans(sides, point, _front).Any(span => Math.Abs(span.From + Thickness / 2) < 1e-3 && Math.Abs(span.To - Thickness / 2) < 1e-3))
                {
                    continue;
                }

                var ends = bounds.Corners().Select(corner => Double3.Dot((Double3)corner - _origin, _along)).ToList();
                Double3 first = ToWorld(new Double3(ends.Min() + width / 2, 0, 0)), last = ToWorld(new Double3(ends.Max() - width / 2, 0, 0));
                throw new LevelEditException("does_not_fit",
                    FormattableString.Invariant($"An opening {width:0.###} m wide and {height:0.###} m high does not fit into {name} at [{_origin.X:0.###}, {_origin.Z:0.###}]: it would reach past the wall or into another opening."),
                    ends.Max() - ends.Min() < width
                        ? FormattableString.Invariant($"The wall is only {ends.Max() - ends.Min():0.###} m long.")
                        : FormattableString.Invariant($"Its middle can be from [{first.X:0.###}, {first.Z:0.###}] to [{last.X:0.###}, {last.Z:0.###}], where nothing is in the way."));
            }
        }
    }

    private static List<Double3> Directions(List<(Double3[] Corners, Double3 Normal)> sides)
    {
        var found = new List<(Double3 Direction, double Area)>();
        foreach (var (corners, normal) in sides)
        {
            // East and west are the same direction for a wall. Call it by the one that is east or south.
            var direction = normal.X + normal.Z * 1.0001 < 0 ? -normal : normal;
            direction = (direction with { Y = 0 }).Normalized();
            var area = PolygonMath.AreaVector(corners).Length;
            var known = found.FindIndex(item => Double3.Dot(item.Direction, direction) > 0.99999);
            if (known < 0)
            {
                found.Add((direction, area));
            }
            else
            {
                found[known] = (found[known].Direction, found[known].Area + area);
            }
        }

        return found.OrderByDescending(item => item.Area).Select(item => item.Direction).ToList();
    }

    /// <summary>Where a line through a point is inside the solid, as distances from the point.</summary>
    private static List<(double From, double To)> Spans(List<(Double3[] Corners, Double3 Normal)> sides, Double3 point, Double3 direction)
    {
        var crossings = new List<(double At, bool Enters)>();
        foreach (var (corners, normal) in sides)
        {
            var along = Double3.Dot(normal, direction);
            if (Math.Abs(along) < 0.9999)
            {
                continue;
            }

            var distance = Double3.Dot(normal, corners[0] - point) / along;
            var (u, v) = PolygonMath.PlaneAxes(normal);
            var offset = point + direction * distance - corners[0];
            if (PolygonMath.Contains(PolygonMath.Flatten(corners, normal), new Double2(Double3.Dot(offset, u), Double3.Dot(offset, v))))
            {
                crossings.Add((distance, along < 0));
            }
        }

        crossings.Sort((a, b) => a.At.CompareTo(b.At));
        var spans = new List<(double, double)>();
        for (var i = 0; i + 1 < crossings.Count; i++)
        {
            if (crossings[i].Enters && !crossings[i + 1].Enters)
            {
                spans.Add((crossings[i].At, crossings[i + 1].At));
            }
        }

        return spans;
    }

    private static Double3 AwayFromTheGroup(LevelDocument document, Entity wall, Double3 point)
    {
        return document.GroupOf(wall) is { } group && document.BoundsOf(group) is { } box ? (point - box.Center) with { Y = 0 } : Double3.Zero;
    }
}
