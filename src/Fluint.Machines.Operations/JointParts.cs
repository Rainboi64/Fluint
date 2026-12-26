//
// JointParts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;

namespace Fluint.Machines.Operations;

/// <summary>What the operations on joints share.</summary>
internal static class JointParts
{
    private const double SameAxis = 2e-3;

    /// <summary>Something that can be joined.</summary>
    /// <exception cref="LevelEditException">It is none.</exception>
    public static Entity FindPart(this IEditContext context, string reference)
    {
        var entity = context.Find(reference);
        var document = context.Document;
        return document.KindOf(entity) switch
        {
            LevelObjectKind.Piece => throw LevelPrefabs.RefuseInside(document, entity),
            LevelObjectKind.Layer or LevelObjectKind.Joint or LevelObjectKind.Material or LevelObjectKind.Other =>
                throw new LevelEditException("not_a_part", $"{document.NameOf(entity)} cannot be a part of a machine.", "Name a block, a copy, a group or something living."),
            _ => entity
        };
    }

    public static Entity FindJoint(this IEditContext context, string reference)
    {
        var entity = context.Find(reference);
        return context.Document.KindOf(entity) == LevelObjectKind.Joint ? entity
            : throw new LevelEditException("not_a_joint", $"{context.Document.NameOf(entity)} is not a joint.", "machine-status lists the joints.");
    }

    /// <summary>The hinge that this turns on: its own or that of the nearest group around it.</summary>
    public static Pose? HingeOf(this LevelDocument document, Entity? part)
    {
        return document.CarriersOf(part) is { Count: > 0 } own && own.Exists(joint => joint.Kind == JointKind.Hinge) ? document.PoseOf(own.Where(joint => joint.Kind == JointKind.Hinge).MinBy(joint => joint.Id).Entity) : null;
    }

    /// <summary>How this moves, by its own hinge or slider or that of the nearest group around it, and along which axis.</summary>
    public static (JointKind Kind, Double3 Axis)? CarrierOf(this LevelDocument document, Entity? part)
    {
        var own = document.CarriersOf(part).Where(joint => joint.Kind != JointKind.Fixed).OrderBy(joint => joint.Kind).ThenBy(joint => joint.Id).ToList();
        return own.Count > 0 ? (own[0].Kind, document.PoseOf(own[0].Entity).AxisOf()) : null;
    }

    private static List<(StableId Id, Entity Entity, JointKind Kind)> CarriersOf(this LevelDocument document, Entity? part)
    {
        var hinges = document.Registry.View<Joint>();
        var seen = new HashSet<Entity>();
        for (var current = part; current is { } item && seen.Add(item); current = document.GroupOf(item))
        {
            var id = document.IdOf(item);
            var own = new List<(StableId Id, Entity Entity, JointKind Kind)>();
            foreach (var row in hinges)
            {
                if (row.Item1.Part == id && row.Item1.Carries)
                {
                    own.Add((document.IdOf(row.Entity), row.Entity, row.Item1.Kind));
                }
            }

            if (own.Count > 0)
            {
                return own;
            }
        }

        return [];
    }

    /// <summary>From where to where the blocks of a part are along an axis, counted from the origin of the world. Null when there are none.</summary>
    public static (double Least, double Most)? ReachOf(this LevelDocument document, Entity part, Double3 axis)
    {
        var (least, most) = (double.PositiveInfinity, double.NegativeInfinity);
        foreach (var piece in document.AllMembersOf(part).Prepend(part).SelectMany(one => document.PiecesOf(one)).Where(piece => !piece.IsPoint))
        {
            foreach (var vertex in piece.Solid!.Vertices)
            {
                var along = Double3.Dot(piece.Pose.ToWorld(vertex.Position), axis);
                (least, most) = (Math.Min(least, along), Math.Max(most, along));
            }
        }

        return least < most ? (least, most) : null;
    }

    public static Double3 AxisOf(this Pose pose)
    {
        return pose.DirectionToWorld(new Double3(0, 1, 0)).Normalized();
    }

    /// <summary>A place on an axis, with the own Y axis along it.</summary>
    public static Pose On(Double3 point, Double3 axis)
    {
        return new Pose(point.ToVector3(), Pose.RotationFromAxes(axis, Math.Abs(axis.X) < 0.9 ? new Double3(1, 0, 0) : new Double3(0, 1, 0)));
    }

    public static Double3 Direction(Vector3 axis)
    {
        return axis.Length() > 1e-6f ? ((Double3)axis).Normalized() : throw new LevelEditException("invalid_axis", "The axis has no direction.", "For example [0, 0, 1].");
    }

    /// <summary>The axis on which both have something round, or null. The one where the pin fits its hole best.</summary>
    public static RoundEdge? SharedAxis(this LevelDocument document, IRoundEdges edges, Entity part, Entity on)
    {
        var (own, others) = (document.EdgesOf(edges, part), document.EdgesOf(edges, on));
        RoundEdge? best = null;
        var least = double.PositiveInfinity;
        foreach (var a in own)
        {
            foreach (var b in others)
            {
                if (Double3.Cross(a.Axis, b.Axis).Length < 1e-3 && Double3.Cross(b.Center - a.Center, a.Axis).Length < SameAxis
                    && (Math.Abs(a.Radius - b.Radius) + (a.IsHole == b.IsHole ? 1 : 0)) is var misfit && misfit < least)
                {
                    // The middle of a whole circle is known better than that of an arc.
                    (best, least) = (a.IsWhole || !b.IsWhole ? a : b, misfit);
                }
            }
        }

        return best;
    }

    public static List<RoundEdge> EdgesOf(this LevelDocument document, IRoundEdges edges, Entity part)
    {
        return [.. document.AllMembersOf(part).Prepend(part).SelectMany(one => document.PiecesOf(one)).Where(piece => !piece.IsPoint && piece.Box == null)
            .SelectMany(piece => edges.Of(piece.Solid!, piece.Pose))];
    }

    public static ToothedEdge? TeethOf(this LevelDocument document, IRoundEdges? edges, Entity? part, Double3 center, Double3 axis)
    {
        return part is not { } entity || edges == null ? null
            : document.AllMembersOf(entity).Prepend(entity).SelectMany(one => document.PiecesOf(one)).Where(piece => !piece.IsPoint && piece.Box == null)
                .Select(piece => edges.TeethOf(piece.Solid!, piece.Pose, center, axis)).OfType<ToothedEdge>().Take(2).ToList() is [var only] ? only : null;
    }

    public static string List(IEnumerable<RoundEdge> edges)
    {
        return string.Join("; ", edges.DistinctBy(edge => (edge.Center.ToVector3(), edge.Radius)).Take(6).Select(edge => string.Create(CultureInfo.InvariantCulture,
            $"at [{edge.Center.X:0.####}, {edge.Center.Y:0.####}, {edge.Center.Z:0.####}] along [{edge.Axis.X:0.###}, {edge.Axis.Y:0.###}, {edge.Axis.Z:0.###}] with radius {edge.Radius:0.####}")));
    }

    public static void CheckLimits(float least, float most)
    {
        if (!(least <= 0 && most >= 0) || !float.IsFinite(least) || !float.IsFinite(most))
        {
            throw new LevelEditException("out_of_range", string.Create(CultureInfo.InvariantCulture, $"The limits are {least} and {most}."),
                "They are counted from where the part is now, so the least is 0 or below and the most is 0 or above.");
        }
    }

    public static void CheckSpeed(float speed)
    {
        if (!float.IsFinite(speed) || Math.Abs(speed) > 1e5f)
        {
            throw new LevelEditException("out_of_range", string.Create(CultureInfo.InvariantCulture, $"The speed is {speed}."), "Use at most 100000 turns per minute or metres per second.");
        }
    }

    /// <summary>A force, a friction or a damping.</summary>
    public static float CheckForce(string parameter, float value)
    {
        return float.IsFinite(value) && value is >= 0 and <= 1e9f ? value
            : throw new LevelEditException("out_of_range", string.Create(CultureInfo.InvariantCulture, $"{parameter} is {value}."), "Use 0 or more, and at most 1000000000.");
    }

    /// <summary>An angle or a place of a joint.</summary>
    public static float CheckPlace(string parameter, float value)
    {
        return float.IsFinite(value) && Math.Abs(value) <= 1e6f ? value
            : throw new LevelEditException("out_of_range", string.Create(CultureInfo.InvariantCulture, $"{parameter} is {value}."), "Use at most 1000000 degrees or metres.");
    }

    /// <summary>Changes the spring in a hinge or a slider. What is null stays as it is.</summary>
    public static void SetSpring(IEditContext context, Entity entity, JointKind kind, float? stiffness, float? relaxed)
    {
        var name = context.Document.NameOf(entity);
        if (!CanBeDriven(kind))
        {
            throw new LevelEditException("wrong_kind", $"{name} is not a hinge or a slider, so it can have no spring.");
        }

        var has = context.Document.Registry.TryGet<JointSpring>(entity, out var before);
        if (stiffness == null && !has)
        {
            throw new LevelEditException("missing_parameter", $"{name} has no spring yet, so it needs stiffness too.", "For example stiffness: 1000 for a slider, or 1 for a hinge.");
        }

        var strong = CheckForce("stiffness", stiffness ?? before.Stiffness);
        var place = relaxed ?? before.Relaxed;
        CheckPlace("relaxed", place);
        if (strong == 0)
        {
            context.Remove<JointSpring>(entity);
        }
        else
        {
            context.Set(entity, new JointSpring(strong, place));
        }
    }

    /// <summary>The speed above which a motor lets go. Only one with a strongest force can.</summary>
    public static float CheckLetsGo(float? letsGo, float strongest)
    {
        if (letsGo > 0 && strongest <= 0)
        {
            throw new LevelEditException("missing_parameter", "A motor without a strongest force always keeps its speed, so it cannot let go.", "Give it strongest too, for example strongest: 100.");
        }

        return CheckForce("lets_go", letsGo ?? 0);
    }

    /// <summary>Changes what holds a hinge or a slider back. What is null stays as it is.</summary>
    public static void SetResistance(IEditContext context, Entity entity, JointKind kind, float? friction, float? damping)
    {
        if (!CanBeDriven(kind))
        {
            throw new LevelEditException("wrong_kind", $"{context.Document.NameOf(entity)} is not a hinge or a slider, so it has no friction and no damping.");
        }

        context.Document.Registry.TryGet<JointResistance>(entity, out var before);
        var next = new JointResistance(CheckForce("friction", friction ?? before.Friction), CheckForce("damping", damping ?? before.Damping));
        if (next == default)
        {
            context.Remove<JointResistance>(entity);
        }
        else
        {
            context.Set(entity, next);
        }
    }

    public static void CheckTeeth(int teeth)
    {
        if (teeth is < 1 or > 100000)
        {
            throw new LevelEditException("out_of_range", string.Create(CultureInfo.InvariantCulture, $"A gear cannot have {teeth} teeth."), "Use 1 to 100000.");
        }
    }

    public static bool CanBeDriven(JointKind kind)
    {
        return kind is JointKind.Hinge or JointKind.Slider;
    }
}
