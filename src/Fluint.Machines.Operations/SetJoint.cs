//
// SetJoint.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.ComponentModel;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;

namespace Fluint.Machines.Operations;

/// <summary>Changes a joint. What is left out stays as it is.</summary>
public sealed record SetJointRequest
{
    [Description("Name or id of the joint; \"@selection\" for the selected one.")]
    public required string Joint
    {
        get;
        init;
    }

    [Description("Name or id of another part that moves.")]
    public string? Part
    {
        get;
        init;
    }

    [Description("Name or id of something else to move on. \"\" for the level.")]
    public string? On
    {
        get;
        init;
    }

    [Description("Another point on the axis. For a cam: another point in the plane in which the two touch.")]
    public Vector3? At
    {
        get;
        init;
    }

    [Description("Another direction of the axis.")]
    public Vector3? Axis
    {
        get;
        init;
    }

    [Description("For gears: the middle of the other gear. For a cable: the middle of the other wheel, or the point it is tied to.")]
    public Vector3? OnAt
    {
        get;
        init;
    }

    [Description("The least it goes to, counted from where it is at rest: degrees for a hinge, metres for a slider.")]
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

    [Description("Takes the limits away.")]
    public bool Unlimited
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

    [Description("Gives it a spring: how much harder it pulls the farther it is away, in N·m for each degree of a hinge or N for each metre of a slider. With it the whole machine feels its weight. 0 takes the spring away.")]
    public float? Stiffness
    {
        get;
        init;
    }

    [Description("Where the spring is relaxed, counted like the limits: degrees for a hinge, metres for a slider. 0 is where it is at rest. Beyond a limit, the spring presses the part against that end.")]
    public float? Relaxed
    {
        get;
        init;
    }

    [Description("How many teeth the part's gear has.")]
    public int? Teeth
    {
        get;
        init;
    }

    [Description("How many teeth the other gear has.")]
    public int? OnTeeth
    {
        get;
        init;
    }

    [Description("The other gear is a ring with its teeth inside.")]
    public bool? Inside
    {
        get;
        init;
    }

    [Description("For a cable: the radius of the part's wheel, 0 when it is tied. The sign says on which side of the cable the wheel is.")]
    public float? Radius
    {
        get;
        init;
    }

    [Description("For a cable: the same for the other wheel.")]
    public float? OnRadius
    {
        get;
        init;
    }
}

public sealed class SetJoint : LevelOperation<SetJointRequest>
{
    public override string Name => "set_joint";

    public override string Description => "Changes a joint: its parts, its axis, its limits, its friction, its spring, the teeth of its gears or the wheels of its cable. arrange renames a joint and delete removes it, as with everything else.";

    protected override void Execute(SetJointRequest request, IEditContext context)
    {
        var (document, registry) = (context.Document, context.Document.Registry);
        var entity = context.FindJoint(request.Joint);
        registry.TryGet<Joint>(entity, out var joint);
        if (request.Part != null || request.On != null)
        {
            joint = joint with
            {
                Part = request.Part == null ? joint.Part : document.IdOf(context.FindPart(request.Part)),
                On = request.On == null ? joint.On : request.On.Length == 0 ? StableId.None : document.IdOf(context.FindPart(request.On))
            };
            if (joint.Part == joint.On)
            {
                throw new LevelEditException("same_part", "A part cannot be joined with itself.");
            }

            if (joint is { Kind: JointKind.Cam, On.IsNone: true })
            {
                throw new LevelEditException("missing_parameter", "A cam needs on: the block whose outline pushes the part.");
            }

            context.Set(entity, joint);
        }

        var pose = document.PoseOf(entity);
        Vector3? other = registry.TryGet<GearPair>(entity, out var pair) ? pair.Other : registry.TryGet<Cable>(entity, out var line) ? line.Other : null;
        if (other == null && request.OnAt != null)
        {
            throw Wrong(document, entity, "a pair of gears or a cable", "other end");
        }

        // The other end stays where it is in the world, whatever happens to this one.
        Double3 end = request.OnAt ?? (other is { } offset ? ((Double3)pose.Position + pose.DirectionToWorld(offset)).ToVector3() : default);
        if (request.At is { } at)
        {
            pose = pose with { Position = at };
            context.Set(entity, pose);
        }

        if (request.Axis is { } axis)
        {
            pose = JointParts.On(pose.Position, JointParts.Direction(axis));
            context.Set(entity, pose);
        }

        if (other != null && (request.At != null || request.Axis != null || request.OnAt != null))
        {
            var from = pose.DirectionToLocal(end - pose.Position).ToVector3();
            if (registry.Has<GearPair>(entity))
            {
                context.Set(entity, pair with { Other = from });
            }
            else
            {
                registry.TryGet<Cable>(entity, out var cable);
                context.Set(entity, cable with { Other = from });
            }
        }

        SetLimits(request, context, entity, joint.Kind);
        if (request.Friction != null || request.Damping != null)
        {
            JointParts.SetResistance(context, entity, joint.Kind, request.Friction, request.Damping);
        }

        if (request.Stiffness != null || request.Relaxed != null)
        {
            JointParts.SetSpring(context, entity, joint.Kind, request.Stiffness, request.Relaxed);
        }

        if (request.Teeth != null || request.OnTeeth != null || request.Inside != null)
        {
            if (!registry.TryGet<GearPair>(entity, out var gears))
            {
                throw Wrong(document, entity, "gears", "teeth");
            }

            gears = gears with { Teeth = request.Teeth ?? gears.Teeth, OnTeeth = request.OnTeeth ?? gears.OnTeeth, Inside = request.Inside ?? gears.Inside };
            JointParts.CheckTeeth(gears.Teeth);
            JointParts.CheckTeeth(gears.OnTeeth);
            context.Set(entity, gears);
        }

        if (request.Radius != null || request.OnRadius != null)
        {
            if (!registry.TryGet<Cable>(entity, out var cable))
            {
                throw Wrong(document, entity, "a cable", "wheels");
            }

            context.Set(entity, cable with { Radius = request.Radius ?? cable.Radius, OnRadius = request.OnRadius ?? cable.OnRadius });
        }
    }

    private static void SetLimits(SetJointRequest request, IEditContext context, Entity entity, JointKind kind)
    {
        if (request.Unlimited)
        {
            context.Remove<JointLimits>(entity);
            return;
        }

        if (request.Least == null && request.Most == null)
        {
            return;
        }

        if (!JointParts.CanBeDriven(kind))
        {
            throw Wrong(context.Document, entity, "a hinge or a slider", "limits");
        }

        var limits = context.Document.Registry.TryGet<JointLimits>(entity, out var before) ? before : new JointLimits(-1e6f, 1e6f);
        limits = new JointLimits(request.Least ?? limits.Least, request.Most ?? limits.Most);
        JointParts.CheckLimits(limits.Least, limits.Most);
        context.Set(entity, limits);
    }

    private static LevelEditException Wrong(LevelDocument document, Entity entity, string kind, string what)
    {
        return new LevelEditException("wrong_kind", $"{document.NameOf(entity)} is not {kind}, so it has no {what}.");
    }
}

/// <summary>Gives a joint a motor, or takes it away.</summary>
public sealed record SetMotorRequest
{
    [Description("Name or id of a hinge or a slider; \"@selection\" for the selected one.")]
    public required string Joint
    {
        get;
        init;
    }

    [Description("Turns per minute for a hinge, metres per second for a slider. Negative for the other way, 0 holds it still. Left out, the motor is taken away.")]
    public float? Speed
    {
        get;
        init;
    }

    [Description("The most that the motor can give: the turning force in N·m for a hinge, the force in N for a slider. With it the whole machine feels its weight, and the motor becomes slower or stands still when it has too much to do. 0 is as much as it takes, so that it always keeps its speed. Left out, it stays as it is.")]
    public float? Strongest
    {
        get;
        init;
    }

    [Description("Lets the motor go to a place and hold it, instead of going on and on: degrees for a hinge, metres for a slider, counted like the limits. Then speed is how fast it goes there. With strongest it gives way when something is stronger, and comes back. Left out, it stays as it is.")]
    public float? To
    {
        get;
        init;
    }

    [Description("Lets a motor that goes to a place go on and on again.")]
    public bool Endless
    {
        get;
        init;
    }

    [Description("Above this speed the motor lets go: it no longer drives and no longer brakes, so that something else can go on faster. It takes hold again at the next Play or with another speed. In turns per minute for a hinge, metres per second for a slider. Only for a motor with strongest. 0 is never. Left out, it stays as it is.")]
    public float? LetsGo
    {
        get;
        init;
    }
}

public sealed class SetMotor : LevelOperation<SetMotorRequest>
{
    public override string Name => "set_motor";

    public override string Description => "Gives a hinge or a slider a motor, changes its speed, how strong it is, when it lets go or to which place it goes, or takes it away. A machine that is running goes on with the new speed.";

    protected override void Execute(SetMotorRequest request, IEditContext context)
    {
        var entity = context.FindJoint(request.Joint);
        context.Document.Registry.TryGet<Joint>(entity, out var joint);
        var hasMotor = context.Document.Registry.TryGet<Motor>(entity, out var before);
        var isAboutMore = request.Strongest != null || request.LetsGo != null || request.To != null || request.Endless;
        if (isAboutMore && request.Speed == null && !hasMotor)
        {
            throw new LevelEditException("missing_parameter", $"{context.Document.NameOf(entity)} has no motor yet, so it needs speed too.", "For example speed: 30.");
        }

        if ((request.Speed ?? (isAboutMore ? before.Speed : null)) is not { } speed)
        {
            context.Remove<Motor>(entity);
            context.Remove<MotorPlace>(entity);
            return;
        }

        if (!JointParts.CanBeDriven(joint.Kind))
        {
            throw new LevelEditException("no_motor_here", $"{context.Document.NameOf(entity)} is not a hinge or a slider, so it can have no motor.");
        }

        JointParts.CheckSpeed(speed);
        var strongest = JointParts.CheckForce("strongest", request.Strongest ?? before.Strongest);
        context.Set(entity, new Motor(speed, strongest, request.LetsGo != null ? JointParts.CheckLetsGo(request.LetsGo, strongest) : before.LetsGo));
        if (request.To is { } to)
        {
            context.Set(entity, new MotorPlace(JointParts.CheckPlace("to", to)));
        }
        else if (request.Endless)
        {
            context.Remove<MotorPlace>(entity);
        }
    }
}
