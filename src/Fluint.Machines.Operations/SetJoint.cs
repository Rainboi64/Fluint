//
// SetJoint.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.ComponentModel;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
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

    [Description("Another point on the axis.")]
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

    public override string Description => "Changes a joint: its parts, its axis, its limits, the teeth of its gears or the wheels of its cable. arrange renames a joint and delete removes it, as with everything else.";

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

            context.Set(entity, joint);
        }

        var pose = document.PoseOf(entity);
        if (request.At is { } at)
        {
            pose = pose with { Position = at };
            context.Set(entity, pose);
        }

        if (request.Axis is { } axis)
        {
            context.Set(entity, JointParts.On(pose.Position, JointParts.Direction(axis)));
        }

        SetLimits(request, context, entity, joint.Kind);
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
}

public sealed class SetMotor : LevelOperation<SetMotorRequest>
{
    public override string Name => "set_motor";

    public override string Description => "Gives a hinge or a slider a motor, changes its speed or takes it away. A machine that is running goes on with the new speed.";

    protected override void Execute(SetMotorRequest request, IEditContext context)
    {
        var entity = context.FindJoint(request.Joint);
        context.Document.Registry.TryGet<Joint>(entity, out var joint);
        if (request.Speed is not { } speed)
        {
            context.Remove<Motor>(entity);
            return;
        }

        if (!JointParts.CanBeDriven(joint.Kind))
        {
            throw new LevelEditException("no_motor_here", $"{context.Document.NameOf(entity)} is not a hinge or a slider, so it can have no motor.");
        }

        JointParts.CheckSpeed(speed);
        context.Set(entity, new Motor(speed));
    }
}
