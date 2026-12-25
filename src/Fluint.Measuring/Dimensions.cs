//
// Dimensions.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Measuring;

namespace Fluint.Measuring;

/// <summary>Says what dimensions measure.</summary>
/// <param name="rounds">Finds circles. Without it something round has only corners and edges.</param>
public sealed class Dimensions(IRoundEdges? rounds = null) : IDimensions
{
    // Directions with a smaller angle than this between them, as a sine, are parallel.
    private const double Parallel = 1e-4;

    private const double Nothing = 1e-6;

    private readonly Spots _spots = new(rounds);

    public DimensionReading Read(LevelDocument document, in Dimension dimension)
    {
        ArgumentNullException.ThrowIfNull(document);
        return Read(document, dimension, false);
    }

    private DimensionReading Read(LevelDocument document, in Dimension dimension, bool atRest)
    {
        var (from, to) = (_spots.Find(document, dimension.From, atRest), _spots.Find(document, dimension.To, atRest));
        var aside = (Double3)dimension.Aside;
        if (!dimension.Turning.IsNone && document.Registry.TryGetEntity(dimension.Turning, out var thing))
        {
            aside = Spots.FrameOf(document, thing, atRest).Turned(aside);
        }

        return Measure(dimension.Kind, dimension.Way, from, to, aside);
    }

    public Dimension Make(LevelDocument document, Func<string, Entity> find, MeasuredPlace from, MeasuredPlace? to, DimensionWay way, Vector3? aside)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(find);
        ArgumentNullException.ThrowIfNull(from);
        return Make(document, _spots.Name(document, find, from), to == null ? null : _spots.Name(document, find, to), way, aside);
    }

    public Dimension Change(LevelDocument document, Func<string, Entity> find, in Dimension dimension, MeasuredPlace? from, MeasuredPlace? to, DimensionWay? way, Vector3? aside)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(find);
        if (from == null && to == null && (way == null || way == dimension.Way))
        {
            // Also when it has lost something: its line can still be moved.
            return aside is { } place ? dimension with { Aside = Own(document, dimension.Turning, place) } : dimension;
        }

        var before = Read(document, dimension, false);
        var isCircle = dimension.Kind == DimensionKind.Circle;
        var begin = from == null ? dimension.From : _spots.Name(document, find, from);
        var end = to != null ? _spots.Name(document, find, to) : isCircle ? (DimensionEnd?)null : dimension.To;
        if (begin.Spot == MeasuredSpot.Lost || end?.Spot == MeasuredSpot.Lost)
        {
            // One end after the other finds something new to hold on to.
            return new Dimension(DimensionKind.Distance, begin, end ?? begin, way ?? dimension.Way, (aside ?? before.LineFrom.ToVector3() - before.From.ToVector3()));
        }

        var line = aside ?? (dimension.Kind == DimensionKind.Distance ? ((before.LineFrom + before.LineTo) / 2 - before.Middle).ToVector3() : null);
        return Make(document, begin, end, way ?? dimension.Way, line);
    }

    public (Double3 At, Double3 Direction, bool IsPlane) LineOf(LevelDocument document, Func<string, Entity> find, MeasuredPlace place)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(find);
        ArgumentNullException.ThrowIfNull(place);
        var spot = _spots.Find(document, _spots.Name(document, find, place), false);
        return spot.Form != SpotForm.Point ? (spot.At, spot.Along, spot.Form == SpotForm.Plane)
            : throw new LevelEditException("no_direction", "This is only a point, so it has no direction.", "Name an edge or a face.");
    }

    private Dimension Make(LevelDocument document, DimensionEnd from, DimensionEnd? to, DimensionWay way, Vector3? aside)
    {
        if (to is not { } end)
        {
            switch (from.Spot)
            {
                case MeasuredSpot.Circle:
                    return Finish(document, new Dimension(DimensionKind.Circle, from, from, DimensionWay.Straight, default), aside);
                case MeasuredSpot.Edge:
                    var solid = document.Registry.TryGetEntity(from.Thing, out var block) && document.TryGetSolid(block, out var found) ? found : null;
                    (from, end) = (Corner(from.A), Corner(from.B));
                    break;

                    DimensionEnd Corner(int id)
                    {
                        return new DimensionEnd(from.Thing, MeasuredSpot.Corner, solid!.Position(id), default, id);
                    }
                default:
                    throw new LevelEditException("missing_parameter", "Only an edge or something round can be measured alone.", "Say to: where the dimension ends.");
            }
        }

        // The place of something round is its centre.
        (from, end) = (ToPoint(from), ToPoint(end));
        var (a, b) = (Seen(way, _spots.Find(document, from, false)), Seen(way, _spots.Find(document, end, false)));
        if (way is DimensionWay.X or DimensionWay.Y or DimensionWay.Z && (a.HasDirection || b.HasDirection))
        {
            throw new LevelEditException("only_points", "Only along one axis is for two points. What is on an edge or a face is measured at right angles to it.", "Leave way out, or name corners or middles.");
        }

        var kind = a.HasDirection && b.HasDirection && Lean(a, b) > Parallel ? DimensionKind.Angle : DimensionKind.Distance;
        var dimension = new Dimension(kind, from, end, way, default);
        if (Read(document, dimension, false).Value is not > Nothing * 10)
        {
            throw new LevelEditException("nothing_between", way is DimensionWay.Straight ? "Both ends are in the same place, so there is nothing to measure." : "Seen this way both ends are in the same place, so there is nothing to measure.",
                "Choose two different places, or another way.");
        }

        return Finish(document, dimension, aside);
    }

    private static DimensionEnd ToPoint(DimensionEnd end)
    {
        return end.Spot == MeasuredSpot.Circle ? end with { Spot = MeasuredSpot.CircleCenter } : end;
    }

    private Dimension Finish(LevelDocument document, Dimension dimension, Vector3? aside)
    {
        return dimension with { Aside = Own(document, dimension.Turning, aside ?? Usual(document, dimension).ToVector3()) };
    }

    private static Vector3 Own(LevelDocument document, StableId turning, Vector3 aside)
    {
        return !turning.IsNone && document.Registry.TryGetEntity(turning, out var thing) ? Spots.FrameOf(document, thing, false).TurnedBack(aside).ToVector3() : aside;
    }

    // Away from the thing, and not far.
    private Double3 Usual(LevelDocument document, in Dimension dimension)
    {
        var reading = Read(document, dimension, false);
        var middle = document.Registry.TryGetEntity(dimension.From.Thing, out var thing) && document.BoundsOf(thing) is { } box ? (Double3)box.Center : reading.Middle;
        if (dimension.Kind == DimensionKind.Angle)
        {
            var reach = Math.Min((reading.From - reading.Center).Length, (reading.To - reading.Center).Length);
            return (reading.LineFrom - reading.Center).Normalized() * Math.Clamp(reach * 0.6, 0.2, 1.5);
        }

        if (dimension.Kind == DimensionKind.Circle)
        {
            var (u, v) = PolygonMath.PlaneAxes(reading.Axis);
            return (u + v).Normalized() * (reading.Radius + Math.Clamp(reading.Radius * 0.5, 0.2, 1));
        }

        var way = (reading.LineTo - reading.LineFrom).Normalized();
        var away = Across(reading.Middle - middle, way);
        away = away.Length > 1e-3 ? away : Across(new Double3(0, 1, 0), way);
        away = away.Length > 1e-3 ? away : Across(new Double3(1, 0, 0), way);
        return away.Normalized() * Math.Clamp((reading.Value ?? 1) * 0.25, 0.3, 1);
    }

    public IReadOnlyList<(Entity Entity, Dimension Dimension)> LeaveBehind(LevelDocument document, IReadOnlyCollection<Entity> gone)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(gone);
        List<(Entity, Dimension)>? left = null;
        HashSet<StableId>? ids = null;
        foreach (var row in document.Registry.View<Dimension>())
        {
            ids ??= [.. gone.Select(document.IdOf)];
            var (entity, dimension) = (row.Entity, row.Item1);
            var (isFrom, isTo) = (ids.Contains(dimension.From.Thing), ids.Contains(dimension.To.Thing));
            if ((!isFrom && !isTo) || gone.Contains(entity))
            {
                continue;
            }

            var reading = Read(document, dimension, true);
            var aside = reading.Kind == DimensionKind.Circle ? reading.LineTo - reading.Center : (reading.LineFrom + reading.LineTo) / 2 - (reading.From + reading.To) / 2;
            (left ??= []).Add((entity, new Dimension(dimension.Kind, isFrom ? Lost(reading.From) : dimension.From, isTo ? Lost(reading.To) : dimension.To, dimension.Way, aside.ToVector3())));
        }

        return left ?? [];

        static DimensionEnd Lost(Double3 at)
        {
            return new DimensionEnd(StableId.None, MeasuredSpot.Lost, at.ToVector3());
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Measuring
    // ---------------------------------------------------------------------------------------------------------

    private static DimensionReading Measure(DimensionKind kind, DimensionWay way, in Spot from, in Spot to, Double3 aside)
    {
        if (from.IsLost || to.IsLost)
        {
            // The line stays where it was, and there is no number that would be true.
            return (kind == DimensionKind.Circle ? Pointer(from, aside) : Distance(way, from, to, aside)) with { Kind = kind, Value = null, IsFromLost = from.IsLost, IsToLost = to.IsLost };
        }

        return kind switch
        {
            DimensionKind.Circle => Pointer(from, aside),
            DimensionKind.Angle => Angle(Seen(way, from), Seen(way, to), aside, Unseen(way, from.At)),
            _ => Distance(way, from, to, aside)
        };
    }

    private static DimensionReading Pointer(in Spot circle, Double3 aside)
    {
        var side = circle.IsLost ? aside : Across(aside, circle.Along);
        if (side.Length < Nothing)
        {
            side = PolygonMath.PlaneAxes(circle.IsLost ? new Double3(0, 1, 0) : circle.Along).U * Math.Max(circle.Radius, 0.1);
        }

        var rim = circle.At + side.Normalized() * circle.Radius;
        return new DimensionReading
        {
            Kind = DimensionKind.Circle, Value = circle.IsWhole ? circle.Radius * 2 : circle.Radius, IsRadius = !circle.IsWhole, From = circle.At, To = circle.At,
            LineFrom = rim, LineTo = circle.At + side, Center = circle.At, Axis = circle.Along, Radius = circle.Radius, Middle = circle.At
        };
    }

    private static DimensionReading Distance(DimensionWay way, in Spot from, in Spot to, Double3 aside)
    {
        var (a, b) = (Seen(way, from), Seen(way, to));
        Double3 start = a.At, end = b.At, direction;
        if (way is DimensionWay.X or DimensionWay.Y or DimensionWay.Z)
        {
            direction = Axis(way);
            direction = Double3.Dot(end - start, direction) < 0 ? -direction : direction;
        }
        else
        {
            if (b.HasDirection)
            {
                end = Foot(b, start);
            }
            else if (a.HasDirection)
            {
                start = Foot(a, end);
            }

            // From a line to a plane it is the line that says where.
            if (a.Form == SpotForm.Plane && b.Form == SpotForm.Line)
            {
                (start, end) = (Foot(a, b.At), b.At);
            }

            direction = (end - start).Normalized();
        }

        var value = Double3.Dot(end - start, direction);
        var middle = (start + end) / 2;
        var line = middle + Across(aside, direction);
        // What was only seen to be in line is still where it is, and the line is at the depth of the beginning.
        var (depth, depthTo) = (from.At - a.At, to.At - b.At);
        return new DimensionReading
        {
            Kind = DimensionKind.Distance, Value = value, From = start + depth, To = end + depthTo, Middle = middle + depth,
            LineFrom = line + depth + direction * Double3.Dot(start - middle, direction), LineTo = line + depth + direction * Double3.Dot(end - middle, direction)
        };
    }

    private static DimensionReading Angle(in Spot a, in Spot b, Double3 aside, Double3 depth)
    {
        Double3 tip, one, two;
        if (a.Form == SpotForm.Line && b.Form == SpotForm.Line)
        {
            tip = Meeting(a, b);
            (one, two) = (Towards(a.Along, a.At - tip), Towards(b.Along, b.At - tip));
        }
        else if (a.Form == SpotForm.Plane && b.Form == SpotForm.Plane)
        {
            var edge = Double3.Cross(a.Along, b.Along).Normalized();
            tip = OnBoth(a, b, (a.At + b.At) / 2);
            (one, two) = (Towards(Double3.Cross(a.Along, edge), a.At - tip), Towards(Double3.Cross(b.Along, edge), b.At - tip));
        }
        else
        {
            var (line, plane) = a.Form == SpotForm.Line ? (a, b) : (b, a);
            var steep = Double3.Dot(line.Along, plane.Along);
            tip = Math.Abs(steep) < Parallel ? Foot(plane, line.At) : line.At + line.Along * (Double3.Dot(plane.At - line.At, plane.Along) / steep);
            var up = Towards(line.Along, line.At - tip);
            var flat = Across(up, plane.Along);
            flat = flat.Length > Parallel ? flat.Normalized() : Towards(PolygonMath.PlaneAxes(plane.Along).U, plane.At - tip);
            (one, two) = a.Form == SpotForm.Line ? (up, flat) : (flat, up);
        }

        var radius = aside.Length > Nothing ? aside.Length : 1; // Without a place yet, it still has to say where its sides go.
        var (from, to) = (tip + one * radius, tip + two * radius);
        return new DimensionReading
        {
            Kind = DimensionKind.Angle, Value = Math.Atan2(Double3.Cross(one, two).Length, Double3.Dot(one, two)) * 180 / Math.PI, Center = tip + depth, Middle = tip + depth, Radius = radius,
            LineFrom = from + depth, LineTo = to + depth, From = Nearest(a, from) + depth, To = Nearest(b, to) + depth
        };

        // Where the edge is that is nearest to the arc, so that a thin line can lead there.
        static Double3 Nearest(in Spot spot, Double3 end)
        {
            if (spot.Ends is not var (start, stop) || (stop - start).LengthSquared < Nothing)
            {
                return end;
            }

            return start + (stop - start) * Math.Clamp(Double3.Dot(end - start, stop - start) / (stop - start).LengthSquared, 0, 1);
        }
    }

    private static Double3 Towards(Double3 way, Double3 side)
    {
        return (Double3.Dot(way, side) < 0 ? -way : way).Normalized();
    }

    private static Double3 Across(Double3 vector, Double3 way)
    {
        return vector - way * Double3.Dot(vector, way);
    }

    // The nearest point of the line or the plane.
    private static Double3 Foot(in Spot on, Double3 point)
    {
        var way = Double3.Dot(point - on.At, on.Along) * on.Along;
        return on.Form == SpotForm.Line ? on.At + way : point - way;
    }

    // Halfway between the points where two lines come nearest to each other.
    private static Double3 Meeting(in Spot a, in Spot b)
    {
        var normal = Double3.Cross(a.Along, b.Along);
        if (normal.Length < Parallel)
        {
            return (a.At + b.At) / 2;
        }

        var between = b.At - a.At;
        var one = a.At + a.Along * (Double3.Dot(Double3.Cross(between, b.Along), normal) / normal.LengthSquared);
        var two = b.At + b.Along * (Double3.Dot(Double3.Cross(between, a.Along), normal) / normal.LengthSquared);
        return (one + two) / 2;
    }

    // The point on the line where two planes meet that is nearest to a point.
    private static Double3 OnBoth(in Spot a, in Spot b, Double3 near)
    {
        var edge = Double3.Cross(a.Along, b.Along);
        if (edge.Length < Parallel)
        {
            return near;
        }

        var (da, db) = (Double3.Dot(a.At, a.Along), Double3.Dot(b.At, b.Along));
        var on = (Double3.Cross(b.Along, edge) * da + Double3.Cross(edge, a.Along) * db) / edge.LengthSquared;
        return on + edge * (Double3.Dot(near - on, edge) / edge.LengthSquared);
    }

    // How far from parallel two things with directions are, as a sine.
    private static double Lean(in Spot a, in Spot b)
    {
        return a.Form == b.Form ? Double3.Cross(a.Along, b.Along).Length : Math.Abs(Double3.Dot(a.Along, b.Along));
    }

    private static Double3 Axis(DimensionWay way)
    {
        return way switch { DimensionWay.X or DimensionWay.Side => new Double3(1, 0, 0), DimensionWay.Y or DimensionWay.Top => new Double3(0, 1, 0), _ => new Double3(0, 0, 1) };
    }

    // The part that does not count.
    private static Double3 Unseen(DimensionWay way, Double3 vector)
    {
        return way is DimensionWay.Top or DimensionWay.Front or DimensionWay.Side ? Axis(way) * Double3.Dot(vector, Axis(way)) : Double3.Zero;
    }

    // As it is seen from above, the front or the side, in the plane through the origin. A line that goes away from the viewer is a point.
    private static Spot Seen(DimensionWay way, Spot spot)
    {
        if (way is not (DimensionWay.Top or DimensionWay.Front or DimensionWay.Side))
        {
            return spot;
        }

        var seen = spot with { At = spot.At - Unseen(way, spot.At), Ends = spot.Ends is var (from, to) ? (from - Unseen(way, from), to - Unseen(way, to)) : null };
        if (!spot.HasDirection)
        {
            return seen;
        }

        var along = spot.Along - Unseen(way, spot.Along);
        return along.Length > Parallel ? seen with { Along = along.Normalized() } : seen with { Form = SpotForm.Point, Ends = null };
    }
}
