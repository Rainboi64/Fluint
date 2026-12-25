//
// CreateJoint.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;

namespace Fluint.Machines.Operations;

/// <summary>Which end of a cable is tied to its part and does not lie on a wheel.</summary>
public enum CableEnd
{
    None,
    Part,
    On,
    Both
}

/// <summary>Joins two parts of a machine.</summary>
public sealed record CreateJointRequest
{
    [Description("How they are joined. Left out, with nothing but the part given: a hinge or a slider, whichever fits its form.")]
    public JointKind? Kind
    {
        get;
        init;
    }

    [Description("Name or id of what moves: a block or a group. For gears and cables: the first of the two, and it may be a single block in a part. For a cam: what rides on the outline and is pushed by it; a single block in a part, such as its round end, is allowed too.")]
    public required string Part
    {
        get;
        init;
    }

    [Description("Name or id of what it moves on. Left out, the level, which stands still. A hinge or a slider with neither on, at nor axis finds all three by itself, and the answer says what it found. Whatever no joint moves stands still too. For a cam: what has the outline, which is always needed. In a group with several of them, name the one block.")]
    public string? On
    {
        get;
        init;
    }

    [Description("A point on the axis. A hinge without it goes where both have something round. For gears: the middle of the part's gear, which is that of its hinge when left out. For a cable: where it leaves the part. For a cam: any point in the plane in which the two touch, which is the middle of where both are when left out.")]
    public Vector3? At
    {
        get;
        init;
    }

    [Description("The direction of the axis, or the way a slider goes. A hinge finds it like the point, and a cam takes the one at right angles to the way in which both parts move. Turning is positive counter-clockwise when the axis points at you.")]
    public Vector3? Axis
    {
        get;
        init;
    }

    [Description("The joint's name, unique in the level. Chosen automatically when left out.")]
    public string? Name
    {
        get;
        init;
    }

    [Description("Gives it a motor: turns per minute for a hinge, metres per second for a slider. Negative for the other way.")]
    public float? Speed
    {
        get;
        init;
    }

    [Description("The most that the motor can give: the turning force in N·m for a hinge, the force in N for a slider. With it the whole machine feels its weight, and the motor becomes slower or stands still when it has too much to do. 0 is as much as it takes, so that it always keeps its speed. Needs speed.")]
    public float? Strongest
    {
        get;
        init;
    }

    [Description("Lets the motor go to a place and hold it, instead of going on and on: degrees for a hinge, metres for a slider, counted like the limits. Then speed is how fast it goes there. With strongest it gives way when something is stronger, and comes back. Needs speed.")]
    public float? To
    {
        get;
        init;
    }

    [Description("Above this speed the motor lets go: it no longer drives and no longer brakes, so that something else can go on faster. It takes hold again at the next Play or with another speed. In turns per minute for a hinge, metres per second for a slider. Only for a motor with strongest. 0 is never. Needs speed.")]
    public float? LetsGo
    {
        get;
        init;
    }

    [Description("Friction in a hinge in N·m, in a slider in N: always the same against the movement, and what it takes to begin to move. It only matters where the machine feels its weight. 0 for none.")]
    public float? Friction
    {
        get;
        init;
    }

    [Description("Damping, which grows with the speed: N·m for each turn per minute, or N for each metre per second. It only matters where the machine feels its weight. 0 for none.")]
    public float? Damping
    {
        get;
        init;
    }

    [Description("Gives it a spring: how much harder it pulls the farther it is away, in N·m for each degree of a hinge or N for each metre of a slider. With it the whole machine feels its weight.")]
    public float? Stiffness
    {
        get;
        init;
    }

    [Description("Where the spring is relaxed, counted like the limits: degrees for a hinge, metres for a slider. 0 is where it is at rest. Beyond a limit, the spring presses the part against that end. Needs stiffness.")]
    public float? Relaxed
    {
        get;
        init;
    }

    [Description("The least it goes to, counted from where it is now: degrees for a hinge, metres for a slider.")]
    public float? Least
    {
        get;
        init;
    }

    [Description("The most it goes to.")]
    public float? Most
    {
        get;
        init;
    }

    [Description("For gears: how many teeth the part's gear has. Counted when left out.")]
    public int? Teeth
    {
        get;
        init;
    }

    [Description("For gears: how many teeth the other gear has. Counted when left out.")]
    public int? OnTeeth
    {
        get;
        init;
    }

    [Description("For gears: the other gear is a ring with its teeth inside. Seen from the blocks when left out.")]
    public bool? Inside
    {
        get;
        init;
    }

    [Description("For gears: the middle of the other gear, which is that of its hinge when left out. For a cable: where it reaches the other part.")]
    public Vector3? OnAt
    {
        get;
        init;
    }

    [Description("For a cable: which end is tied to its part. The other ends lie on a wheel around the hinge of their part and do not slip.")]
    public CableEnd Tied
    {
        get;
        init;
    }
}

public sealed class CreateJoint(IRoundEdges? edges = null, IJointFinder? finder = null, IOutlines? outlines = null) : LevelOperation<CreateJointRequest>
{
    public override string Name => "create_joint";

    public override string Description =>
        "Joins two parts so that they move like in a machine: a hinge, a slider, fixed, two gears in the exact ratio of their teeth, a tight cable, or a cam: part rides on the outline of on, whatever shape that block has, and is only pushed by it, so it needs a spring or its weight to come back. A cam needs only part and on, after both have their hinge or slider. For a wheel, a bar or a box that turns or slides, the name of the part is enough: what it sits on and its axis are found. What no joint moves stands still. machine-check says what is wrong, machine-run moves it.";

    protected override void Execute(CreateJointRequest request, IEditContext context)
    {
        var document = context.Document;
        var part = context.FindPart(request.Part);
        var on = request.On == null ? (Entity?)null : context.FindPart(request.On);
        if (part == on)
        {
            throw new LevelEditException("same_part", $"{document.NameOf(part)} cannot be joined with itself.");
        }

        if (request is { Kind: null or JointKind.Hinge or JointKind.Slider, On: null, At: null, Axis: null } && finder != null)
        {
            var found = Find(request, context, part);
            on = found.On;
            request = request with { Kind = found.Kind, At = found.At.ToVector3(), Axis = found.Axis.ToVector3() };
        }

        var kind = request.Kind ?? throw new LevelEditException("missing_parameter", "The joint needs kind.", "hinge, slider, fixed, gears or cable. Only with nothing but a part it is found.");
        if (request.Speed != null && !JointParts.CanBeDriven(kind))
        {
            throw new LevelEditException("no_motor_here", "Only a hinge or a slider can have a motor.");
        }

        GearPair? gears = null;
        Cable? cable = null;
        var pose = kind switch
        {
            JointKind.Gears => PlaceGears(request, document, part, on, out gears),
            JointKind.Cable => PlaceCable(request, document, part, on, out cable),
            JointKind.Cam => PlaceCam(request, document, part, on),
            _ => Place(request, document, part, on)
        };
        var joint = context.Create(request.Name, kind.ToString().ToLowerInvariant());
        context.Set(joint, new Joint(kind, document.IdOf(part), on is { } other ? document.IdOf(other) : StableId.None));
        context.Set(joint, pose);
        if (gears is { } pair)
        {
            context.Set(joint, pair);
        }

        if (cable is { } line)
        {
            context.Set(joint, line);
        }

        if (request.Speed is { } speed)
        {
            JointParts.CheckSpeed(speed);
            context.Set(joint, new Motor(speed, JointParts.CheckForce("strongest", request.Strongest ?? 0), JointParts.CheckLetsGo(request.LetsGo, request.Strongest ?? 0)));
            if (request.To is { } to)
            {
                context.Set(joint, new MotorPlace(JointParts.CheckPlace("to", to)));
            }
        }
        else if (request.Strongest != null || request.LetsGo != null || request.To != null)
        {
            throw new LevelEditException("missing_parameter", $"{(request.Strongest != null ? "strongest" : request.To != null ? "to" : "lets_go")} is about a motor, so it needs speed too.", "For example speed: 30.");
        }

        if (request.Friction != null || request.Damping != null)
        {
            JointParts.SetResistance(context, joint, kind, request.Friction, request.Damping);
        }

        if (request.Stiffness != null || request.Relaxed != null)
        {
            JointParts.SetSpring(context, joint, kind, request.Stiffness, request.Relaxed);
        }

        if (request.Least != null || request.Most != null)
        {
            var (least, most) = (request.Least ?? -1e6f, request.Most ?? 1e6f);
            JointParts.CheckLimits(least, most);
            context.Set(joint, new JointLimits(least, most));
        }
    }

    // With only the part, the rest is found like for a person who clicks it.
    private JointGuess Find(CreateJointRequest request, IEditContext context, Entity part)
    {
        var document = context.Document;
        var name = document.NameOf(part);
        var guess = finder!.Find(document, new JointQuestion(part) { Kind = request.Kind, IsPart = true })
                    ?? throw new LevelEditException("no_axis", $"{name} has no form that shows how it could move, so at and axis are needed.");
        if (guess.Joint is { } joint)
        {
            throw new LevelEditException("has_joint", $"{document.NameOf(joint)} already moves {name}.", "set_motor gives it a motor, and set_joint a spring. For another joint say on, at and axis.");
        }

        if (!guess.IsSure)
        {
            throw new LevelEditException("unclear", $"{name} can sit on {string.Join(" or on ", guess.Others.Select(document.NameOf))}, and would move differently.", "Say on, at and axis.");
        }

        var (verb, at, axis) = (guess.Kind == JointKind.Slider ? "slides" : "turns", guess.At, guess.Axis);
        context.Warn(string.Create(CultureInfo.InvariantCulture,
            $"Found: {name} {verb} on {(guess.On is { } on ? document.NameOf(on) : "the level")}, at [{at.X:0.####}, {at.Y:0.####}, {at.Z:0.####}] along [{axis.X:0.###}, {axis.Y:0.###}, {axis.Z:0.###}]."));
        return guess;
    }

    private Pose Place(CreateJointRequest request, LevelDocument document, Entity part, Entity? on)
    {
        var middle = document.BoundsOf(part)?.Center ?? document.PoseOf(part).Position;
        if (request.Kind == JointKind.Fixed)
        {
            return JointParts.On(request.At ?? middle, request.Axis is { } any ? JointParts.Direction(any) : new Double3(0, 1, 0));
        }

        if (request.Kind == JointKind.Slider)
        {
            return JointParts.On(request.At ?? middle, JointParts.Direction(request.Axis
                ?? throw new LevelEditException("missing_parameter", "A slider needs axis, the way it goes.", "For example [1, 0, 0].")));
        }

        if (request is { At: { } at, Axis: { } axis })
        {
            return JointParts.On(at, JointParts.Direction(axis));
        }

        var found = edges != null && on is { } other ? document.SharedAxis(edges, part, other) : null;
        if (found is not { } edge)
        {
            var round = edges == null ? "" : JointParts.List(document.EdgesOf(edges, part));
            throw new LevelEditException("no_axis", $"{document.NameOf(part)} and {(on is { } what ? document.NameOf(what) : "the level")} have nothing round on the same axis, so at and axis are needed.",
                round.Length == 0 ? $"{document.NameOf(part)} has nothing round." : $"Round in {document.NameOf(part)}: {round}.");
        }

        // The same axis pointing to where more of its numbers are positive, so that all hinges of a machine count the same way.
        var along = edge.Axis.X + edge.Axis.Y + edge.Axis.Z < 0 ? -edge.Axis : edge.Axis;
        return JointParts.On(request.At is { } near ? near : edge.Center, request.Axis is { } way ? JointParts.Direction(way) : along);
    }

    // Where the two touch, or come nearest to each other, while everything is at rest.
    private Pose PlaceCam(CreateJointRequest request, LevelDocument document, Entity part, Entity? on)
    {
        if (on is not { } other)
        {
            throw new LevelEditException("missing_parameter", "A cam needs on: the block whose outline pushes the part.");
        }

        var (name, onName) = (document.NameOf(part), document.NameOf(other));
        var axis = request.Axis is { } given ? JointParts.Direction(given) : AxisBetween(document.CarrierOf(part), document.CarrierOf(other))
            ?? throw new LevelEditException("missing_parameter", $"It is not known in which plane {name} and {onName} touch, so axis is needed: the direction at right angles to it.", "Or give both their hinge or slider first, and it is found from those.");
        Double3 point;
        if (request.At is { } at)
        {
            point = at;
        }
        else
        {
            if (document.ReachOf(part, axis) is not var (least, most) || document.ReachOf(other, axis) is not var (first, last))
            {
                throw new LevelEditException("no_outline", $"{name} or {onName} has no block in it, so there is no outline.");
            }

            var (low, high) = (Math.Max(least, first), Math.Min(most, last));
            if (low >= high)
            {
                throw new LevelEditException("no_outline", string.Create(CultureInfo.InvariantCulture, $"{name} and {onName} are beside each other along [{axis.X:0.###}, {axis.Y:0.###}, {axis.Z:0.###}], so they can never touch."), "Move one of them so that both are in the same plane.");
            }

            point = axis * ((low + high) / 2);
        }

        if (outlines == null)
        {
            return JointParts.On(point, axis);
        }

        return outlines.Between(document, part, other, point, axis) is { } touch ? JointParts.On(touch.Place, axis)
            : throw new LevelEditException("no_outline", $"The plane through at, at right angles to axis, does not cut both {name} and {onName}.", "Leave at out, or choose a point where both are.");

        // Both have to stay in the plane of the outline: they turn about its axis, and slide at right angles to it.
        static Double3? AxisBetween((JointKind Kind, Double3 Axis)? own, (JointKind Kind, Double3 Axis)? other)
        {
            if (other is { Kind: JointKind.Hinge } turning)
            {
                return turning.Axis;
            }

            if (own is { Kind: JointKind.Hinge } rocking)
            {
                return rocking.Axis;
            }

            return own is { Kind: JointKind.Slider } one && other is { Kind: JointKind.Slider } two && Double3.Cross(one.Axis, two.Axis) is { Length: > 1e-3 } across ? across.Normalized() : null;
        }
    }

    private Pose PlaceGears(CreateJointRequest request, LevelDocument document, Entity part, Entity? on, out GearPair? gears)
    {
        var (own, others) = (document.HingeOf(part), document.HingeOf(on));
        Double3 center = request.At ?? own?.Position ?? throw Missing("at", part);
        Double3 other = request.OnAt ?? others?.Position ?? throw Missing("on_at", on);
        var axis = request.Axis is { } given ? JointParts.Direction(given) : (own ?? others)?.AxisOf()
            ?? throw new LevelEditException("missing_parameter", "The gears need axis, because neither of them has a hinge.", "For example [0, 0, 1].");

        // Hinges can be anywhere on their axis. The line between the gears is in their plane.
        other -= axis * Double3.Dot(other - center, axis);
        if ((other - center).Length < 1e-4)
        {
            throw new LevelEditException("same_axis", "Both gears are on the same axis, so they cannot run on each other.", "at and on_at are the middles of the gears.");
        }

        var (first, second) = (document.TeethOf(edges, part, center, axis), document.TeethOf(edges, on, other, axis));
        var teeth = request.Teeth ?? first?.Count ?? throw Uncounted("teeth", part);
        var onTeeth = request.OnTeeth ?? second?.Count ?? throw Uncounted("on_teeth", on);
        JointParts.CheckTeeth(teeth);
        JointParts.CheckTeeth(onTeeth);
        var pose = JointParts.On(center, axis);
        gears = new GearPair(teeth, onTeeth, request.Inside ?? second?.IsInside ?? false, pose.DirectionToLocal(other - center).ToVector3());
        return pose;

        LevelEditException Missing(string parameter, Entity? entity)
        {
            var name = entity is { } one ? document.NameOf(one) : "The level";
            return new LevelEditException("missing_parameter", $"{name} turns on no hinge, so {parameter} is needed: the middle of its gear.", "Or join it with a hinge first.");
        }

        LevelEditException Uncounted(string parameter, Entity? entity)
        {
            var name = entity is { } one ? document.NameOf(one) : "the level";
            return new LevelEditException("missing_parameter", $"The teeth of {name} cannot be counted, so {parameter} is needed.");
        }
    }

    private static Pose PlaceCable(CreateJointRequest request, LevelDocument document, Entity part, Entity? on, out Cable? cable)
    {
        if (request is not { At: { } at, OnAt: { } onAt })
        {
            throw new LevelEditException("missing_parameter", "A cable needs at and on_at: where the straight piece begins and ends.");
        }

        var (from, to) = ((Double3)at, (Double3)onAt);
        if ((to - from).Length < 1e-4)
        {
            throw new LevelEditException("invalid_size", "The cable has no length.");
        }

        var wheel = request.Tied is CableEnd.None or CableEnd.On ? Wheel(part, "part") : null;
        var other = request.Tied is CableEnd.None or CableEnd.Part ? Wheel(on, "on") : null;
        var along = (to - from).Normalized();
        var axis = request.Axis is { } given ? JointParts.Direction(given) : (wheel ?? other)?.AxisOf() ?? PolygonMath.PlaneAxes(along).U;
        if (Math.Abs(Double3.Dot(axis, along)) > 1e-3 && (wheel ?? other) != null)
        {
            throw new LevelEditException("cable_not_flat", string.Create(CultureInfo.InvariantCulture, $"The cable does not run at right angles to the axis [{axis.X:0.###}, {axis.Y:0.###}, {axis.Z:0.###}] of its wheel."),
                "at and on_at have to be in the plane of the wheel.");
        }

        var left = Double3.Cross(axis, along).Normalized();
        var (center, radius) = Middle(wheel, from);
        var (end, onRadius) = Middle(other, to);
        var pose = JointParts.On(center, axis);
        cable = new Cable((float)radius, (float)onRadius, pose.DirectionToLocal(end - center).ToVector3());
        return pose;

        Pose? Wheel(Entity? entity, string parameter)
        {
            return document.HingeOf(entity) ?? throw new LevelEditException("no_wheel", $"{(entity is { } one ? document.NameOf(one) : "The level")} turns on no hinge, so the cable cannot lie on it as on a wheel.",
                $"Say tied: \"{parameter}\" when the cable is tied to it, or join it with a hinge first.");
        }

        // How far the middle is on the left of the cable, which is the radius with its sign.
        (Double3 Center, double Radius) Middle(Pose? hinge, Double3 touch)
        {
            if (hinge is not { } turns)
            {
                return (touch, 0);
            }

            var middle = (Double3)turns.Position + axis * Double3.Dot(touch - turns.Position, axis);
            var side = Double3.Dot(middle - touch, left);
            return Math.Abs(side) > 1e-5 ? (middle, side)
                : throw new LevelEditException("no_wheel", "The cable goes through the middle of a wheel.", "at and on_at are where it touches the wheels, at their edge.");
        }
    }
}
