//
// RepeatObjects.cs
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
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Operations;

public sealed class RepeatObjects : LevelOperation<RepeatRequest>
{
    public override string Name => "repeat";

    public override string Description =>
        "Shows objects several times: in a row, in a grid, around an axis, or mirrored. The repeat stays alive: change the objects in it and all others follow, and set_repeat changes how many there are and where. make_plain turns it into normal objects. For columns, fences, wheels, spiral stairs and everything with two equal halves.";

    protected override void Execute(RepeatRequest request, IEditContext context)
    {
        var document = context.Document;
        var found = context.FindAll(request.Objects);
        var inside = found.SelectMany(document.AllMembersOf).ToHashSet();
        var members = found.Where(entity => !inside.Contains(entity)).ToList();
        context.RefusePieces(members);
        foreach (var entity in members.SelectMany(entity => document.AllMembersOf(entity).Prepend(entity)))
        {
            Repeats.CheckRepeatable(document, entity, members.Contains(entity));
        }

        var bounds = members.Aggregate((LevelBounds?)null, (box, entity) => LevelBounds.Union(box, document.BoundsOf(entity)))
                     ?? throw new LevelEditException("empty_group", $"There is nothing in {string.Join(", ", request.Objects)} that could be repeated.");
        var outer = members.Select(document.GroupOf).Distinct().ToList();
        var whole = context.Create(request.Name, "repeat");
        context.Set(whole, new GroupMarker());
        if (outer is [{ } common])
        {
            context.Set(whole, new GroupMember(document.IdOf(common)));
        }

        foreach (var entity in members)
        {
            context.Set(entity, new GroupMember(document.IdOf(whole)));
        }

        context.SetRepeat(whole, new RepeatNumbers(request.Kind, request.Count, request.CountY, request.CountZ, request.Step, request.Angle, request.Rise, request.Upright, request.At, request.Axis), null, bounds);
    }
}

public sealed class SetRepeat : LevelOperation<SetRepeatRequest>
{
    public override string Name => "set_repeat";

    public override string Description =>
        "Changes a repeat: how many there are, how far apart, the angle, the axis or the mirror, or the whole arrangement. Only the parameters that are given have an effect. The first stays where it is.";

    protected override void Execute(SetRepeatRequest request, IEditContext context)
    {
        var document = context.Document;
        var entity = context.FindRepeat(request.Object);
        document.Registry.TryGet<Repeat>(entity, out var old);
        var bounds = document.AllMembersOf(entity).Where(member => !document.IsHelper(member) && document.KindOf(member) != LevelObjectKind.Group).Select(document.BoundsOf)
            .Aggregate((LevelBounds?)null, LevelBounds.Union) ?? new LevelBounds(document.PoseOf(entity).Position, document.PoseOf(entity).Position);
        context.SetRepeat(entity, new RepeatNumbers(request.Kind ?? old.Kind, request.Count, request.CountY, request.CountZ, request.Step, request.Angle, request.Rise, request.Upright, request.At, request.Axis), old, bounds);
    }
}

/// <summary>What somebody said about a repeat. Null for what they left out.</summary>
internal sealed record RepeatNumbers(RepeatKind Kind, int? Count, int? CountY, int? CountZ, Vector3? Step, float? Angle, float? Rise, bool? Upright, Vector3? At, Vector3? Axis);

/// <summary>What the operations on repeats share.</summary>
internal static class Repeats
{
    /// <exception cref="LevelEditException">It is none, and in none.</exception>
    public static Entity FindRepeat(this IEditContext context, string reference)
    {
        var entity = context.Find(reference);
        return context.Document.Registry.Has<Repeat>(entity) ? entity
            : context.Document.Repeats.Around(entity) ?? throw new LevelEditException("not_a_repeat", $"{context.Document.NameOf(entity)} is not repeated.", "Use repeat to show it several times.");
    }

    /// <exception cref="LevelEditException">It cannot be in a repeat.</exception>
    public static void CheckRepeatable(LevelDocument document, Entity entity, bool isChosen)
    {
        var (kind, name) = (document.KindOf(entity), document.NameOf(entity));
        if (kind == LevelObjectKind.Layer)
        {
            throw new LevelEditException("not_groupable", $"{name} is a layer and cannot be repeated.", "Name the objects on it.");
        }

        if (kind == LevelObjectKind.Surface)
        {
            throw new LevelEditException("not_groupable", $"{name} is a surface over a grid of the level, and there is only one of those.", "Leave it out.");
        }

        if (kind is LevelObjectKind.Guide or LevelObjectKind.Dimension && isChosen)
        {
            throw new LevelEditException("not_groupable", $"{name} is a {kind.ToString().ToLowerInvariant()} and nothing that could be repeated.", "Leave it out.");
        }

        if (kind == LevelObjectKind.Joint && isChosen)
        {
            throw new LevelEditException("not_groupable", $"{name} is a joint, which goes with its part.", "Repeat the parts that it joins.");
        }
    }

    /// <summary>Fills in what was left out, checks it and writes it.</summary>
    /// <param name="context">The edit.</param>
    /// <param name="entity">The repeat.</param>
    /// <param name="said">What somebody wants.</param>
    /// <param name="old">What it was, or null when it is new.</param>
    /// <param name="first">The box around the first.</param>
    public static void SetRepeat(this IEditContext context, Entity entity, RepeatNumbers said, Repeat? old, LevelBounds first)
    {
        var (frame, result) = Choose(said, old, context.Document.PoseOf(entity), first);
        context.Set(entity, frame);
        context.Set(entity, result);
        if (context.Document.Repeats.Of(entity)?.Problem is { } problem)
        {
            throw new LevelEditException("too_large", problem, "Use fewer.");
        }
    }

    /// <summary>The numbers and the place that somebody means, checked.</summary>
    /// <param name="said">What somebody wants.</param>
    /// <param name="old">What it was, or null when it is new.</param>
    /// <param name="place">Where it was then.</param>
    /// <param name="first">The box around the first.</param>
    public static (Pose Frame, Repeat Numbers) Choose(RepeatNumbers said, Repeat? old, Pose place, LevelBounds first)
    {
        var (kind, size) = (said.Kind, first.Size);
        var same = old is { } was && was.Kind == kind ? was : (Repeat?)null;
        RefuseWhatHasNoMeaning(said);
        var frame = old != null ? place : Pose.At(first.Center);
        if (same == null)
        {
            // An axis of a circle says nothing about a row, and the other way round.
            frame = kind switch
            {
                RepeatKind.Around => Pose.At(first.Center - new Vector3(1.5f * Math.Max(size.X, Math.Max(size.Z, 0.5f)), 0, 0)),
                RepeatKind.Mirror => Looking(first.Center, said.Axis is { } way && way != Vector3.Zero ? way : Vector3.UnitX, first),
                _ => Pose.At(first.Center)
            };
        }

        if (said.Axis is { } axis)
        {
            if (!float.IsFinite(axis.LengthSquared()) || axis.Length() < 1e-6f)
            {
                throw new LevelEditException("no_direction", "The direction of the axis is [0, 0, 0].", "Use for example [0, 1, 0] for up.");
            }

            frame = frame with { Rotation = Pose.RotationFromAxes(axis, new Double3(1, 0, 0)) };
        }

        if (said.At is { } at)
        {
            frame = frame with { Position = at };
        }

        var touching = new Vector3(Math.Max(size.X, 0.5f), Math.Max(size.Y, 0.5f), Math.Max(size.Z, 0.5f));
        var result = kind switch
        {
            RepeatKind.Row => new Repeat(kind, said.Count ?? old?.Count ?? 3,
                said.Step is { } step ? Neat(frame.DirectionToLocal(step)) : same?.Step ?? new Vector3(touching.X, 0, 0)),
            RepeatKind.Grid => new Repeat(kind, said.Count ?? old?.Count ?? 3, said.Step ?? same?.Step ?? touching, said.CountY ?? same?.CountY ?? 1, said.CountZ ?? same?.CountZ ?? 3),
            RepeatKind.Around => new Repeat(kind, said.Count ?? old?.Count ?? 6, Angle: said.Angle ?? same?.Angle ?? 360, Rise: said.Rise ?? same?.Rise ?? 0, Upright: said.Upright ?? same?.Upright ?? false),
            _ => new Repeat(kind)
        };
        Check(result);
        return (frame, result);
    }

    private static Vector3 Neat(Double3 step)
    {
        return step.ToVector3() + Vector3.Zero; // Never -0.
    }

    private static Pose Looking(Vector3 middle, Vector3 axis, LevelBounds first)
    {
        // As far out as the box reaches in that direction, so that the two touch.
        var way = Vector3.Normalize(axis);
        return new Pose(middle + way * first.Corners().Max(corner => Vector3.Dot(corner - middle, way)), Pose.RotationFromAxes(way, new Double3(1, 0, 0)));
    }

    private static void RefuseWhatHasNoMeaning(RepeatNumbers said)
    {
        var kind = said.Kind.ToString().ToLowerInvariant();
        Refuse(said.Count != null && said.Kind == RepeatKind.Mirror, "count", "A mirror shows everything once more.");
        Refuse(said.CountY != null && said.Kind != RepeatKind.Grid, "count_y", "Only a grid has several rows.");
        Refuse(said.CountZ != null && said.Kind != RepeatKind.Grid, "count_z", "Only a grid has several rows.");
        Refuse(said.Step != null && said.Kind is (RepeatKind.Around or RepeatKind.Mirror), "step", "Around an axis there is an angle and a rise, and a mirror stands at a point.");
        Refuse(said.Angle != null && said.Kind != RepeatKind.Around, "angle", "Only around an axis there is an angle.");
        Refuse(said.Rise != null && said.Kind != RepeatKind.Around, "rise", "Only around an axis there is a rise. The step of a row can go up.");
        Refuse(said.Upright != null && said.Kind != RepeatKind.Around, "upright", "Only around an axis they are turned.");
        Refuse(said.At != null && said.Kind is not (RepeatKind.Around or RepeatKind.Mirror), "at", "A row and a grid begin at the first.");
        Refuse(said.Axis != null && said.Kind is not (RepeatKind.Around or RepeatKind.Mirror), "axis", "Use step for the direction of a row. Turn a grid with rotate.");

        void Refuse(bool isWrong, string parameter, string why)
        {
            if (isWrong)
            {
                throw new LevelEditException("unexpected_parameter", $"{parameter} has no meaning for the kind \"{kind}\".", why);
            }
        }
    }

    private static void Check(Repeat repeat)
    {
        if (repeat.Problem is { } problem)
        {
            throw new LevelEditException("out_of_range", problem, $"Use 1 to {Repeat.Most} in all.");
        }

        const float least = 1e-4f;
        var isOnItself = repeat.Kind switch
        {
            RepeatKind.Row => repeat.Count > 1 && repeat.Step.Length() < least,
            RepeatKind.Grid => (repeat.Count > 1 && Math.Abs(repeat.Step.X) < least) || (repeat.CountY > 1 && Math.Abs(repeat.Step.Y) < least) || (repeat.CountZ > 1 && Math.Abs(repeat.Step.Z) < least),
            RepeatKind.Around => repeat.Count > 1 && Math.Abs(repeat.DegreesBetween) < 1e-3 && Math.Abs(repeat.Rise) < least,
            _ => false
        };
        if (isOnItself)
        {
            throw new LevelEditException("out_of_range", "They would all be at the same place.", repeat.Kind == RepeatKind.Around ? "Give an angle or a rise." : "Give a step that is not 0.");
        }

        if (repeat is { Kind: RepeatKind.Around, Rise: 0 } && Math.Abs(repeat.Angle) > 360)
        {
            throw new LevelEditException("out_of_range", FormattableString.Invariant($"angle is {repeat.Angle}, which is more than once around."), "Use -360 to 360, or give a rise too.");
        }
    }

    /// <summary>What a repeat is after every point went through a function from world space to world space.</summary>
    public static (Pose Frame, Repeat Repeat) Map(Pose frame, Repeat repeat, Func<Double3, Double3> map, bool mirrors)
    {
        var middle = map(frame.Position);
        var (east, up, south) = (Side(new Double3(1, 0, 0)), Side(new Double3(0, 1, 0)), Side(new Double3(0, 0, 1)));

        // In a mirror everything goes around the other way, and an axis that is turned around says exactly that.
        var isTurned = mirrors && repeat.Kind == RepeatKind.Around;
        var place = new Pose(middle.ToVector3(), Pose.RotationFromAxes(isTurned ? -up : up, east));
        return (place, repeat.Kind switch
        {
            RepeatKind.Row => repeat with { Step = Neat(place.DirectionToLocal(Side(repeat.Step))) },
            RepeatKind.Grid => repeat with { Step = new Vector3(Along(repeat.Step.X, east, new Double3(1, 0, 0)), Along(repeat.Step.Y, up, new Double3(0, 1, 0)), Along(repeat.Step.Z, south, new Double3(0, 0, 1))) },
            RepeatKind.Around => repeat with { Rise = repeat.Rise == 0 ? 0 : repeat.Rise * (float)up.Length * (isTurned ? -1 : 1) },
            _ => repeat
        });

        Double3 Side(Double3 own)
        {
            return map(frame.Position + frame.DirectionToWorld(own)) - middle;
        }

        float Along(float step, Double3 side, Double3 own)
        {
            return (float)(step * side.Length * (Double3.Dot(side, place.DirectionToWorld(own)) < 0 ? -1 : 1));
        }
    }
}
