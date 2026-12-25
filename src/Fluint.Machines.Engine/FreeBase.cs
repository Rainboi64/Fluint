//
// FreeBase.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Linq;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Engine;

/// <summary>
///     How a machine that nothing joins to the level moves as a whole. The part that carries all others hangs on the level by three sliders and three hinges that nobody sees, so that
///     everything else is calculated as if it were joined to the level.
/// </summary>
/// <remarks>
///     Three hinges after each other can lock when the second has turned by a quarter. So the six numbers are only the movement of one piece of a step: afterwards
///     <see cref="Settle" /> keeps where the part is, and they are 0 again. (<i>A floating base in local coordinates.</i>)
/// </remarks>
internal sealed class FreeBase
{
    private static readonly Double3[] Axes = [new(1, 0, 0), new(0, 1, 0), new(0, 0, 1)];

    private readonly MechanismJoint[] _joints;

    /// <param name="root">The part that carries the others.</param>
    /// <param name="level">What stands still.</param>
    /// <param name="name">Its name.</param>
    public FreeBase(Link root, Link level, string name)
    {
        Root = root;
        _joints = [.. Enumerable.Range(0, 6).Select(i => new MechanismJoint { Name = name, Kind = i < 3 ? JointKind.Slider : JointKind.Hinge, Point = Double3.Zero, Axis = Axes[i % 3] })];
        Ways = [.. _joints.Select(joint => new Way(joint, true))];
        Between = [.. Enumerable.Range(0, 5).Select(_ => new Link())];
        for (var i = 0; i < 6; i++)
        {
            var link = i < 5 ? Between[i] : root;
            (link.Parent, link.Way, link.Path) = (i == 0 ? level : Between[i - 1], Ways[i], Ways[..(i + 1)]);
        }

        root.Base = this;
    }

    public Link Root { get; }

    public Way[] Ways { get; }

    /// <summary>The links between the six joints. They weigh nothing.</summary>
    public Link[] Between { get; }

    /// <summary>The point that the sliders move and the hinges turn about, on the part at rest. Its centre of mass is best.</summary>
    public Double3 AtRest { get; private set; }

    /// <summary>Where that point is at the beginning of a piece of a step.</summary>
    public Double3 Point => _joints[0].Point;

    /// <summary>Where the part was then.</summary>
    public RigidMotion Before { get; private set; } = RigidMotion.None;

    public void Use(Double3 atRest)
    {
        AtRest = atRest;
        Put(RigidMotion.None);
    }

    /// <summary>The part is there, whatever the numbers say.</summary>
    public void Put(in RigidMotion motion)
    {
        var length = Math.Sqrt(motion.X * motion.X + motion.Y * motion.Y + motion.Z * motion.Z + motion.W * motion.W);
        var turn = new RigidMotion(motion.X / length, motion.Y / length, motion.Z / length, motion.W / length, Double3.Zero);
        // The point stays exactly where it is, and does not go astray by rounding when the machine is far away from the middle of the world.
        var point = motion.Moved(AtRest);
        Before = turn with { Shift = point - turn.Turned(AtRest) };
        foreach (var joint in _joints)
        {
            joint.Point = point;
        }
    }

    /// <summary>Counts from where the part is now, with the same movement.</summary>
    public void Settle(double[] values, double[] speeds)
    {
        if (Array.TrueForAll(Ways, way => values[way.Index] == 0 && speeds[way.Index] == 0))
        {
            return; // What stands still must not wander off with the last digits.
        }

        var (point, speed, turning) = (Root.Motion.Moved(AtRest), Double3.Zero, Double3.Zero);
        foreach (var way in Ways)
        {
            speed += way.Pull(point) * speeds[way.Index];
            turning += way.Slides ? Double3.Zero : way.Axis * speeds[way.Index];
        }

        Put(Root.Motion);
        SetSpeed(speeds, speed, turning);
        foreach (var way in Ways)
        {
            values[way.Index] = 0;
        }
    }

    /// <summary>Gives the numbers the speed of the point and of the turning. Only when they are 0 themselves.</summary>
    public void SetSpeed(double[] speeds, Double3 speed, Double3 turning)
    {
        (speeds[Ways[0].Index], speeds[Ways[1].Index], speeds[Ways[2].Index]) = (speed.X, speed.Y, speed.Z);
        (speeds[Ways[3].Index], speeds[Ways[4].Index], speeds[Ways[5].Index]) = (turning.X, turning.Y, turning.Z);
    }
}
