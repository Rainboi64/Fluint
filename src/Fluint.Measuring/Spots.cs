//
// Spots.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Measuring;

namespace Fluint.Measuring;

internal enum SpotForm
{
    Point,
    Line,
    Plane,
    Circle
}

/// <summary>What an end of a dimension is on, in the world.</summary>
/// <param name="Form">What it is like.</param>
/// <param name="At">The point, the place on the line or plane that is meant, or the centre of the circle.</param>
/// <param name="Along">Along the line, or away from the plane or the circle, with length 1.</param>
internal readonly record struct Spot(SpotForm Form, Double3 At, Double3 Along)
{
    /// <summary>For an edge: its ends. A line without ends has none.</summary>
    public (Double3 From, Double3 To)? Ends
    {
        get;
        init;
    }

    public double Radius
    {
        get;
        init;
    }

    /// <summary>For a circle: all the way around.</summary>
    public bool IsWhole
    {
        get;
        init;
    }

    public bool IsLost
    {
        get;
        init;
    }

    public bool HasDirection => Form is SpotForm.Line or SpotForm.Plane;
}

/// <summary>Finds the spots that dimensions hold on to: from what somebody names to what is kept, and from that to where it is now.</summary>
internal sealed class Spots(IRoundEdges? rounds)
{
    // Two points this near are the same one.
    private const double Same = 2e-4;

    // How far a corner of something round can be from its circle.
    private const double Round = 1e-3;

    private readonly ConditionalWeakTable<Solid, IReadOnlyList<RoundEdge>> _circles = [];

    /// <summary>Where a thing is, how much larger than its own coordinates say, and what moves it.</summary>
    internal readonly record struct Frame(Pose Pose, Vector3 Factor, RigidMotion? Motion)
    {
        public Double3 ToWorld(Double3 own)
        {
            var place = Pose.ToWorld(new Double3(own.X * Factor.X, own.Y * Factor.Y, own.Z * Factor.Z));
            return Motion?.Moved(place) ?? place;
        }

        public Double3 ToOwn(Double3 world)
        {
            var own = Pose.DirectionToLocal((Motion?.Back(world) ?? world) - Pose.Position);
            return new Double3(own.X / Factor.X, own.Y / Factor.Y, own.Z / Factor.Z);
        }

        /// <summary>Turns a direction like the thing, without its size.</summary>
        public Double3 Turned(Double3 own)
        {
            var world = Pose.DirectionToWorld(own);
            return Motion?.Turned(world) ?? world;
        }

        public Double3 TurnedBack(Double3 world)
        {
            return Pose.DirectionToLocal(Motion is { } motion ? motion.Back(motion.Shift + world) : world);
        }

        /// <summary>The normal of a plane does not grow with the thing: it stays at right angles.</summary>
        public Double3 NormalToWorld(Double3 own)
        {
            return Turned(new Double3(own.X / Factor.X, own.Y / Factor.Y, own.Z / Factor.Z)).Normalized();
        }

        public Double3 NormalToOwn(Double3 world)
        {
            var own = TurnedBack(world);
            return new Double3(own.X * Factor.X, own.Y * Factor.Y, own.Z * Factor.Z).Normalized();
        }
    }

    public static Frame FrameOf(LevelDocument document, Entity entity, bool atRest)
    {
        var factor = document.Registry.TryGet<PrefabLink>(entity, out var link) ? link.Factor : Vector3.One;
        return new Frame(document.PoseOf(entity), factor, atRest ? null : document.Motion.PartOf(entity)?.Motion);
    }

    /// <summary>One of the others of a repeat, 1 for the first of them, or null when there are not that many. It goes where the numbers of the repeat put it, and along with the first.</summary>
    private static Frame? FrameOfCopy(LevelDocument document, Entity repeat, int copy, bool atRest)
    {
        if (document.Repeats.Of(repeat) is not { } content || copy > content.Places.Length || PartsOf(document, repeat).Select(part => (Entity?)part).FirstOrDefault() is not { } first)
        {
            return null;
        }

        var motion = atRest ? null : (document.Motion.PartOf(repeat) ?? document.Motion.PartOfCopy(repeat, copy - 1))?.Motion;
        var pose = document.PoseOf(first);
        document.Registry.TryGet<Repeat>(repeat, out var numbers);
        if (numbers.Kind == RepeatKind.Mirror)
        {
            // Mirrored along its own X axis, and then turned.
            var mirrored = RepeatContent.Mirror(new LevelPiece(StableId.None, "", null, pose, pose), document.PoseOf(repeat)).Pose;
            return new Frame(mirrored, new Vector3(-1, 1, 1), motion);
        }

        return new Frame(content.Places[copy - 1].ToWorld(pose), Vector3.One, motion);
    }

    private static IEnumerable<Entity> PartsOf(LevelDocument document, Entity repeat)
    {
        return document.AllMembersOf(repeat).Where(member => !document.IsHelper(member) && document.KindOf(member) is not (LevelObjectKind.Group or LevelObjectKind.Repeat));
    }

    // Which of the others is at a place, or 0 for the first. What somebody points at is on its surface, so it is in its box or very near.
    private static int CopyAt(LevelDocument document, Entity repeat, Double3 at)
    {
        if (document.Repeats.Of(repeat) is not { } content
            || PartsOf(document, repeat).Select(document.BoundsOf).Aggregate((LevelBounds?)null, LevelBounds.Union) is not { } first)
        {
            return 0;
        }

        document.Registry.TryGet<Repeat>(repeat, out var numbers);
        var frame = document.PoseOf(repeat);
        var (nearest, least) = (0, Away(at));
        for (var i = 0; i < content.Places.Length; i++)
        {
            var away = Away(numbers.Kind == RepeatKind.Mirror ? Repeat.Reflect(frame, at) : content.Places[i].ToLocal(at));
            if (away < least - 1e-6)
            {
                (nearest, least) = (i + 1, away);
            }
        }

        return nearest;

        double Away(Double3 point)
        {
            var near = Vector3.Clamp(point.ToVector3(), first.Min, first.Max);
            return (point - near).Length;
        }
    }

    /// <summary>Where the end is now.</summary>
    /// <param name="document">The level.</param>
    /// <param name="end">The end.</param>
    /// <param name="atRest">Where the level says, whatever has moved because it runs.</param>
    public Spot Find(LevelDocument document, in DimensionEnd end, bool atRest)
    {
        var lost = new Spot(SpotForm.Point, end.At, default) { IsLost = true };
        if (end.Spot == MeasuredSpot.Lost)
        {
            return lost;
        }

        var frame = new Frame(Pose.Identity, Vector3.One, null);
        Solid? solid = null;
        if (!end.Thing.IsNone)
        {
            if (!document.Registry.TryGetEntity(end.Thing, out var entity))
            {
                return lost;
            }

            frame = FrameOf(document, entity, atRest);
            _ = document.TryGetSolid(entity, out solid);
            if (end.A > 0 && end.Spot is MeasuredSpot.Point or MeasuredSpot.Line or MeasuredSpot.Plane)
            {
                if (FrameOfCopy(document, entity, end.A, atRest) is not { } copy)
                {
                    return lost with { At = frame.ToWorld(end.At) }; // There are fewer now.
                }

                frame = copy;
            }
        }

        lost = lost with { At = frame.ToWorld(end.At) };
        return end.Spot switch
        {
            MeasuredSpot.Point => new Spot(SpotForm.Point, frame.ToWorld(end.At), default),
            MeasuredSpot.Line => new Spot(SpotForm.Line, frame.ToWorld(end.At), (frame.ToWorld(end.At + (Double3)end.Along) - frame.ToWorld(end.At)).Normalized()),
            MeasuredSpot.Plane => new Spot(SpotForm.Plane, frame.ToWorld(end.At), frame.NormalToWorld(end.Along)),
            _ when solid == null => lost,
            MeasuredSpot.Corner => solid.HasVertex(end.A) ? new Spot(SpotForm.Point, frame.ToWorld(solid.Position(end.A)), default) : lost,
            MeasuredSpot.Face or MeasuredSpot.FaceCenter => OfFace(solid, end, frame) ?? lost,
            _ when !solid.HasVertex(end.A) || !solid.HasVertex(end.B) => lost,
            MeasuredSpot.Middle => new Spot(SpotForm.Point, frame.ToWorld(((Double3)solid.Position(end.A) + solid.Position(end.B)) / 2), default),
            MeasuredSpot.Edge => OfEdge(solid, end, frame),
            _ => OfCircle(solid, end, frame) ?? lost
        };
    }

    private static Spot? OfFace(Solid solid, in DimensionEnd end, in Frame frame)
    {
        if (!solid.TryGetFace(end.A, out var face))
        {
            return null;
        }

        if (end.Spot == MeasuredSpot.FaceCenter)
        {
            return solid.Center(face) is { } center ? new Spot(SpotForm.Point, frame.ToWorld(center), default) : null;
        }

        // The place that was meant can have left the plane since. What counts is the plane.
        var (normal, on) = (solid.Normal(face), (Double3)solid.Position(face.Vertices[0]));
        var at = end.At - normal * Double3.Dot(end.At - on, normal);
        return normal == Double3.Zero ? null : new Spot(SpotForm.Plane, frame.ToWorld(at), frame.NormalToWorld(normal));
    }

    private static Spot OfEdge(Solid solid, in DimensionEnd end, in Frame frame)
    {
        var (from, to) = ((Double3)solid.Position(end.A), (Double3)solid.Position(end.B));
        var way = to - from;
        var part = way.LengthSquared > 0 ? Math.Clamp(Double3.Dot(end.At - from, way) / way.LengthSquared, 0, 1) : 0;
        var (a, b) = (frame.ToWorld(from), frame.ToWorld(to));
        return new Spot(SpotForm.Line, a + (b - a) * part, (b - a).Normalized()) { Ends = (a, b) };
    }

    private Spot? OfCircle(Solid solid, in DimensionEnd end, in Frame frame)
    {
        if (CircleOf(solid, end.A, end.B) is not { } circle)
        {
            return null;
        }

        var center = frame.ToWorld(circle.Center);
        return end.Spot == MeasuredSpot.CircleCenter ? new Spot(SpotForm.Point, center, default)
            : new Spot(SpotForm.Circle, center, frame.NormalToWorld(circle.Axis)) { Radius = circle.Radius, IsWhole = circle.IsWhole };
    }

    // The two corners are always neighbours on it, so there is hardly ever a second one through both.
    private RoundEdge? CircleOf(Solid solid, int a, int b)
    {
        foreach (var circle in CirclesOf(solid))
        {
            if (IsOn(circle, solid.Position(a)) && IsOn(circle, solid.Position(b)))
            {
                return circle;
            }
        }

        return null;
    }

    private IReadOnlyList<RoundEdge> CirclesOf(Solid solid)
    {
        return rounds == null ? [] : _circles.GetValue(solid, block => rounds.Of(block, Pose.Identity));
    }

    private static bool IsOn(in RoundEdge circle, Double3 point)
    {
        var from = point - circle.Center;
        return Math.Abs(from.Length - circle.Radius) < Round && Math.Abs(Double3.Dot(from, circle.Axis)) < Round;
    }

    // ---------------------------------------------------------------------------------------------------------
    // From what somebody names
    // ---------------------------------------------------------------------------------------------------------

    /// <exception cref="LevelEditException">It does not exist, or it is too little to know what is meant.</exception>
    public DimensionEnd Name(LevelDocument document, Func<string, Entity> find, MeasuredPlace place)
    {
        if (place.Object == null)
        {
            if (place.Corner != null || place.Edge != null || place.Face != null)
            {
                throw new LevelEditException("missing_parameter", "A corner, an edge or a face needs object too: the block it is on.");
            }

            Double3 free = place.At ?? throw new LevelEditException("missing_parameter", "An end needs object, at or both.", "For example {\"object\": \"wall-1\", \"corner\": 3} or {\"at\": [0, 0, 0]}.");
            return Free(StableId.None, new Frame(Pose.Identity, Vector3.One, null), place, free);
        }

        var entity = find(place.Object);
        var (kind, name, id) = (document.KindOf(entity), document.NameOf(entity), document.IdOf(entity));
        if (kind is LevelObjectKind.Group or LevelObjectKind.Layer or LevelObjectKind.Dimension or LevelObjectKind.Joint or LevelObjectKind.Material or LevelObjectKind.Value or LevelObjectKind.Other)
        {
            throw new LevelEditException("not_measurable", $"{name} has no corners or edges of its own that a dimension could hold on to.", kind == LevelObjectKind.Group ? "Name a block in the group." : null);
        }

        if (kind == LevelObjectKind.Repeat && place is { Corner: null, Edge: null, Face: null, At: { } there } && CopyAt(document, entity, there) is > 0 and var number)
        {
            return Free(id, FrameOfCopy(document, entity, number, false)!.Value, place, there) with { A = number };
        }

        var frame = FrameOf(document, entity, false);
        if (document.Registry.TryGet<Guide>(entity, out var guide))
        {
            var on = place.At is { } near ? frame.ToOwn(near) : Double3.Zero;
            // On the guide itself, whatever was near it.
            on = guide.IsPlane ? new Double3(on.X, 0, on.Z) : new Double3(0, on.Y, 0);
            return new DimensionEnd(id, guide.IsPlane ? MeasuredSpot.Plane : MeasuredSpot.Line, on.ToVector3(), new Vector3(0, 1, 0));
        }

        _ = document.TryGetSolid(entity, out var solid);
        if (place.Corner != null || place.Edge != null || place.Face != null)
        {
            return OnBlock(solid ?? throw new LevelEditException("not_a_solid", $"{name} is not a block, so its corners, edges and faces have no ids.", "Use at, and along or facing for a line or a plane."), name, id, frame, place);
        }

        if (place.At is not { } at)
        {
            return kind == LevelObjectKind.Entity ? new DimensionEnd(id, MeasuredSpot.Point, Vector3.Zero)
                : throw new LevelEditException("missing_parameter", $"It is not clear what of {name} is meant.", "Say corner, edge, face or at. level-describe with geometry lists the ids.");
        }

        return place.Along == null && place.Facing == null && solid != null && At(solid, id, frame.ToOwn(at)) is { } known ? known : Free(id, frame, place, at);
    }

    private static DimensionEnd Free(StableId id, in Frame frame, MeasuredPlace place, Double3 at)
    {
        var own = frame.ToOwn(at);
        if (place.Along is { } along)
        {
            var way = (frame.ToOwn(at + (Double3)along) - own).Normalized();
            return new DimensionEnd(id, MeasuredSpot.Line, own.ToVector3(), (way == Double3.Zero ? throw NoDirection("along") : way).ToVector3());
        }

        if (place.Facing is { } facing)
        {
            var normal = frame.NormalToOwn(facing);
            return new DimensionEnd(id, MeasuredSpot.Plane, own.ToVector3(), (normal == Double3.Zero ? throw NoDirection("facing") : normal).ToVector3());
        }

        return new DimensionEnd(id, MeasuredSpot.Point, own.ToVector3());
    }

    public static LevelEditException NoDirection(string parameter)
    {
        return new LevelEditException("no_direction", $"{parameter} is [0, 0, 0], which is no direction.", "For example [0, 1, 0] for up.");
    }

    // What of the block is exactly there: a corner first, then a middle, then a centre.
    private DimensionEnd? At(Solid solid, StableId id, Double3 own)
    {
        var at = own.ToVector3();
        foreach (var vertex in solid.Vertices)
        {
            if ((vertex.Position - own).Length < Same)
            {
                return new DimensionEnd(id, MeasuredSpot.Corner, at, default, vertex.Id);
            }
        }

        foreach (var circle in CirclesOf(solid))
        {
            if ((circle.Center - own).Length < Same && solid.Topology.Edges.Where(edge => IsOn(circle, solid.Position(edge.A)) && IsOn(circle, solid.Position(edge.B))).Select(edge => (SolidEdge?)edge).FirstOrDefault() is { } side)
            {
                return new DimensionEnd(id, MeasuredSpot.CircleCenter, at, default, side.A, side.B);
            }
        }

        foreach (var edge in solid.Topology.Edges)
        {
            if ((((Double3)solid.Position(edge.A) + solid.Position(edge.B)) / 2 - own).Length < Same)
            {
                return new DimensionEnd(id, MeasuredSpot.Middle, at, default, edge.A, edge.B);
            }
        }

        foreach (var face in solid.Faces)
        {
            if (solid.Center(face) is { } center && (center - own).Length < Same)
            {
                return new DimensionEnd(id, MeasuredSpot.FaceCenter, at, default, face.Id);
            }
        }

        return null;
    }

    private DimensionEnd OnBlock(Solid solid, string name, StableId id, in Frame frame, MeasuredPlace place)
    {
        if ((place.Corner != null ? 1 : 0) + (place.Edge != null ? 1 : 0) + (place.Face != null ? 1 : 0) > 1)
        {
            throw new LevelEditException("too_many_parameters", "An end is on a corner, on an edge or on a face. Name only one of them.");
        }

        if (place.Corner is { } corner)
        {
            return solid.HasVertex(corner) ? new DimensionEnd(id, MeasuredSpot.Corner, solid.Position(corner), default, corner)
                : throw new LevelEditException("unknown_corner", $"{name} has no corner {corner}.", "level-describe with geometry lists them.");
        }

        if (place.Edge is { } edge)
        {
            if (!solid.Topology.Edges.Contains(edge))
            {
                throw new LevelEditException("unknown_edge", $"{name} has no edge {edge}.", "level-describe with geometry lists the corners of every face.");
            }

            var middle = ((Double3)solid.Position(edge.A) + solid.Position(edge.B)) / 2;
            if (CircleOf(solid, edge.A, edge.B) is { } circle)
            {
                return new DimensionEnd(id, place.Middle ? MeasuredSpot.CircleCenter : MeasuredSpot.Circle, circle.Center.ToVector3(), default, edge.A, edge.B);
            }

            return place.Middle ? new DimensionEnd(id, MeasuredSpot.Middle, middle.ToVector3(), default, edge.A, edge.B)
                : new DimensionEnd(id, MeasuredSpot.Edge, (place.At is { } there ? frame.ToOwn(there) : middle).ToVector3(), default, edge.A, edge.B);
        }

        if (!solid.TryGetFace(place.Face!.Value, out var face) || solid.Center(face) is not { } center)
        {
            throw new LevelEditException("unknown_face", $"{name} has no face {place.Face}.", "level-describe with geometry lists them.");
        }

        return place.Middle ? new DimensionEnd(id, MeasuredSpot.FaceCenter, center.ToVector3(), default, face.Id)
            : new DimensionEnd(id, MeasuredSpot.Face, (place.At is { } on ? frame.ToOwn(on) : center).ToVector3(), default, face.Id);
    }
}
