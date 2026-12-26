//
// World.Air.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Numerics;
using BepuPhysics;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Bodies;

/// <summary>What the air does to loose things. In a level without air nothing in here happens.</summary>
/// <remarks>
///     A leaf in the wind is as fast as the wind long before a step is over. So how fast each thing would be after the step, with its weight and the air alone, is worked out in as many small
///     parts as it needs. What the air has done for that is then given to it evenly over the step, and the library finds what else happens to it.
/// </remarks>
internal sealed partial class World
{
    // In one small part the air takes no more than this of a speed.
    private const double MostTaken = 0.25;

    private const int MostParts = 16;

    // So often it is looked whether a gust can wake something. In steps.
    private const int LooksAtGusts = 8;

    private readonly IAirflow? _airflow;
    private readonly Blown _blown = new();
    private Air? _air;

    /// <summary>Lets go of the shapes that the air module has made, because another version of it comes.</summary>
    public void ForgetAir()
    {
        foreach (var body in _bodies)
        {
            body.Outside = null;
        }
    }

    /// <summary>What the air does at this moment, only to show it.</summary>
    public void AirOn(double time, ICollection<AirTouch> touches)
    {
        if (_air is not { } air || _airflow == null)
        {
            return;
        }

        var flow = air.At(time);
        foreach (var body in _bodies)
        {
            var what = body.Part is { } part ? new MotionId(part.Id) : MotionId.Of(body.Number);
            var now = _simulation.Bodies[body.Handle];
            var motion = TurnedAs(body, now.Pose.Orientation);
            var middle = now.Pose.Position.ToDouble();
            motion = motion with { Shift = middle - motion.Turned(body.Middle) };
            var shape = body.Outside ??= _airflow.ShapeOf(body.Pieces);
            shape.TouchesOn(flow, motion, middle, now.Velocity.Linear.ToDouble(), now.Velocity.Angular.ToDouble(), what, touches);
        }
    }

    // From how it was turned at rest to how it is turned now, without where it is.
    private static RigidMotion TurnedAs(Body body, Quaternion now)
    {
        var turn = now * Quaternion.Conjugate(body.AtRest);
        var length = turn.Length();
        return new RigidMotion(turn.X / length, turn.Y / length, turn.Z / length, turn.W / length, Double3.Zero);
    }

    private void Blow(Air? air, double time)
    {
        air = _airflow == null ? null : air;
        if (_air != air)
        {
            if (_step > 0)
            {
                // Nothing stays asleep in another air.
                foreach (var body in _bodies)
                {
                    _simulation.Awakener.AwakenBody(body.Handle);
                    body.Withstood = 0;
                }
            }

            _air = air;
        }

        if (_air is not { } now)
        {
            if (_blown.IsBlowing)
            {
                _blown.Clear(false);
            }

            return;
        }

        var flow = now.At(time);
        var wind = flow.Wind.Length;
        if (now.Changes && _step % LooksAtGusts == 0)
        {
            foreach (var body in _bodies)
            {
                if (wind > body.Withstood * 1.01 + 0.01 && !_simulation.Bodies[body.Handle].Awake)
                {
                    _simulation.Awakener.AwakenBody(body.Handle);
                }
            }
        }

        _blown.Clear(true);
        ref var active = ref _simulation.Bodies.ActiveSet;
        for (var i = 0; i < active.Count; i++)
        {
            var handle = active.IndexToHandle[i];
            if (handle.Value < _byHandle.Count && _byHandle[handle.Value] is { } own)
            {
                Blow(own, flow);
                var velocity = _simulation.Bodies[handle].Velocity;
                own.Withstood = velocity.Linear.LengthSquared() + velocity.Angular.LengthSquared() > Slow ? wind : Math.Max(own.Withstood, wind);
            }
        }
    }

    private void Blow(Body body, in AirFlow flow)
    {
        var shape = body.Outside ??= _airflow!.ShapeOf(body.Pieces);
        if (shape.Places == 0)
        {
            return;
        }

        const double step = LevelMotion.TimeStep;
        var air = flow;
        var now = _simulation.Bodies[body.Handle];
        now.ComputeInverseInertia(out var tensor);
        var (lightness, ease) = ((double)now.LocalInertia.InverseMass, new Inertia(tensor.XX, tensor.YY, tensor.ZZ, tensor.YX, tensor.ZY, tensor.ZX));
        // The air is the same everywhere, so only how it is turned counts and not where it is.
        var motion = TurnedAs(body, now.Pose.Orientation);
        var weight = new Double3(0, -Falling.Gravity, 0);
        var (from, fromTurning) = (now.Velocity.Linear.ToDouble(), now.Velocity.Angular.ToDouble());
        var hold = shape.HoldOn(flow, motion, motion.Turned(body.Middle), from + weight * step, fromTurning);
        var taken = step * Math.Max((hold.Going.XX + hold.Going.YY + hold.Going.ZZ) * lightness, SumOf(ease, hold.Turning));
        var parts = Math.Clamp((int)Math.Ceiling(taken / MostTaken), 1, MostParts);
        // Something that weighs next to nothing would need more. It gets less push, so that it is never thrown back.
        var less = Math.Min(1, 2 * MostTaken * parts / Math.Max(taken, 1e-12));
        var (speed, turning, time) = (from, fromTurning, step / parts);
        for (var part = 0; part < parts; part++)
        {
            // From the beginning of the part to its middle, and with what is there over all of it.
            var (faster, spun) = PushAt(motion, speed, turning);
            var middle = Turned(motion, turning, time / 2);
            (faster, spun) = PushAt(middle, speed + (faster + weight) * (time / 2), turning + spun * (time / 2));
            motion = parts > 1 ? Turned(motion, turning + spun * (time / 2), time) : motion;
            speed += (faster + weight) * time;
            turning += spun * time;
        }

        _blown.Set(body.Handle, ToNumerics((speed - from) / step - weight), ToNumerics((turning - fromTurning) / step));
        return;

        (Double3 Faster, Double3 Turning) PushAt(in RigidMotion at, Double3 going, Double3 turns)
        {
            var push = shape.PushOn(air, at, at.Turned(body.Middle), going, turns);
            return (push.Force * (lightness * less), ease * push.Torque * less);
        }
    }

    private static RigidMotion Turned(in RigidMotion motion, Double3 turning, double time)
    {
        var fast = turning.Length;
        return fast > 1e-9 ? RigidMotion.About(Double3.Zero, turning / fast, fast * time).After(motion) : motion;
    }

    // The sum of the diagonal of the product. No turning is faster by more than that.
    private static double SumOf(in Inertia a, in Inertia b)
    {
        return a.XX * b.XX + a.YY * b.YY + a.ZZ * b.ZZ + 2 * (a.XY * b.XY + a.YZ * b.YZ + a.ZX * b.ZX);
    }
}
