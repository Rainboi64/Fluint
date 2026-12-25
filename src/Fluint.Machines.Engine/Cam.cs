//
// Cam.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Engine;

/// <summary>Where a follower is nearest to the outline that it rides on, in the world.</summary>
/// <param name="Gap">How far apart they are there, less than 0 when they are inside each other.</param>
/// <param name="Own">The place on the follower.</param>
/// <param name="Other">The place on the outline.</param>
/// <param name="Push">Where the outline pushes, with length 1.</param>
internal readonly record struct CamPlace(double Gap, Double3 Own, Double3 Other, Double3 Push);

/// <summary>
///     A part rides on the outline of another one. In a machine that does not feel its weight it is a rule like the others: they always touch. In one that does, the outline
///     only pushes, so it is no rule but one of the <see cref="Pushes" />, and this only says where they touch.
/// </summary>
internal sealed class CamRule : Rule
{
    /// <summary>In so many places at once they can touch: a flat end lies on two.</summary>
    public const int MostPlaces = 4;

    /// <summary>Nearer than this they touch.</summary>
    public const double Touching = 1e-7;

    /// <summary>Places that are farther apart than the nearest by this part of its <see cref="Size" /> may touch as well before a piece of a step is over.</summary>
    public const double Beside = 1e-3;

    private readonly Outline _own, _other;
    private readonly Double3 _u, _v;
    private readonly NearPlace[] _near = new NearPlace[MostPlaces];
    private (double Cos, double Sin, Double2 Shift, double Beyond) _seen = (double.NaN, 0, default, 0);
    private (int, int)? _last;
    private int _count;

    public CamRule(MechanismJoint joint, Link part, Link on, Outline own, Outline other) : base(joint, part, on, 1)
    {
        (_own, _other) = (own, other);
        (_u, _v) = PolygonMath.PlaneAxes(joint.Axis);
        IsFlat = Ways.All(way => way.Slides ? Math.Abs(Double3.Dot(way.Joint.Axis, joint.Axis)) < 1e-5 : Along(way.Joint.Axis, joint.Axis) != null);
        StartSlope = [];
    }

    /// <summary>Whether both always stay in the plane of the outline.</summary>
    public bool IsFlat { get; }

    /// <summary>How far the round shapes are away from the flat sides of the blocks.</summary>
    public double Bulge => _own.Bulge + _other.Bulge;

    /// <summary>The size of the smaller one, in metres.</summary>
    public double Size => Math.Min(_own.Size, _other.Size);

    /// <summary>The size of the larger one, in metres.</summary>
    public double LargestSize => Math.Max(_own.Size, _other.Size);

    // ---------------------------------------------------------------------------------------------------------
    // What Dynamics and Pushes note here when the machine feels its weight
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>All pushes in this step, in N·s.</summary>
    public double AllPush;

    /// <summary>Whether it pushed in this piece of a step, so that they touch at its end.</summary>
    public bool Pushes;

    /// <summary>How far apart they are after the last step. 0 while they touch.</summary>
    public double Gap;

    /// <summary>The pushes the last time, to begin with.</summary>
    public readonly double[] Last = new double[MostPlaces];

    /// <summary>Where they touched when the piece of a step began, and how the gap depended on each way then. Null when they did not.</summary>
    public CamPlace? Start;

    public double[] StartSlope;

    /// <summary>Forgets what was in another run.</summary>
    public void Begin()
    {
        Array.Clear(Last);
        (AllPush, Pushes, Start) = (0, false, null);
        Measure();
    }

    /// <summary>Notes how far apart they are now.</summary>
    public void Measure()
    {
        Gap = Look() > 0 && _near[0].Gap is var gap and > Touching ? gap : 0;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Where they touch
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>In how many places they are nearest to each other where the links are now.</summary>
    /// <param name="beyond">Also those that are farther apart by this than the nearest.</param>
    public int Look(double beyond = 0)
    {
        Look(Part.Motion, On.Motion, Frame.Motion, beyond);
        return _count;
    }

    /// <summary>The gap if the links were somewhere else, or null when there is no place where they look at each other.</summary>
    public double? GapAt(in RigidMotion part, in RigidMotion on, in RigidMotion frame)
    {
        Look(part, on, frame, 0);
        return _count > 0 ? _near[0].Gap : null;
    }

    private void Look(in RigidMotion part, in RigidMotion on, in RigidMotion frame, double beyond)
    {
        var (u, v) = (frame.Turned(_u), frame.Turned(_v));
        var (partWay, onWay) = (Flat(part.Turned(_u)), Flat(on.Turned(_u)));
        var line = Flat(part.Moved(Joint.Point) - on.Moved(Joint.Point));
        // As the outline sees it.
        var (cos, sin) = (Double2.Dot(onWay, partWay), Double2.Cross(onWay, partWay));
        var shift = new Double2(Double2.Dot(onWay, line), Double2.Cross(onWay, line));
        if (_seen == (cos, sin, shift, beyond))
        {
            return;
        }

        _seen = (cos, sin, shift, beyond);
        _count = OutlineContact.Find(_own, _other, cos, sin, shift, beyond, _near, ref _last);

        Double2 Flat(Double3 way)
        {
            return new Double2(Double3.Dot(way, u), Double3.Dot(way, v));
        }
    }

    /// <summary>One of the places that <see cref="Look(double)" /> has found, the nearest first.</summary>
    public CamPlace Place(int index)
    {
        var near = _near[index];
        var on = On.Motion;
        return new CamPlace(near.Gap, on.Moved(Joint.Point + _u * near.Own.X + _v * near.Own.Y), on.Moved(Joint.Point + _u * near.Other.X + _v * near.Other.Y),
            on.Turned(_u * -near.Looks.X + _v * -near.Looks.Y));
    }

    /// <summary>How the gap at a place changes with each way of the mechanism.</summary>
    public void SlopeAt(in CamPlace place, Span<double> into)
    {
        into.Clear();
        for (var i = 0; i < Ways.Length; i++)
        {
            into[Ways[i].Index] = SlopeAt(place, i);
        }
    }

    private double SlopeAt(in CamPlace place, int way)
    {
        // The place itself wanders along both outlines, but that does not change how far apart they are.
        return way < OfPart ? Double3.Dot(place.Push, Ways[way].Pull(place.Own)) : -Double3.Dot(place.Push, Ways[way].Pull(place.Other));
    }

    public override void Residual(Mechanism mechanism, Span<double> into)
    {
        into[0] = Look() > 0 ? _near[0].Gap : double.NaN;
    }

    public override void Slope(Mechanism mechanism, int way, Span<double> into)
    {
        into[0] = Look() > 0 ? SlopeAt(Place(0), way) : 0;
    }

    public override void Wrench(ReadOnlySpan<double> strengths, out Double3 force, out Double3 torque)
    {
        (force, torque) = (Double3.Zero, Double3.Zero);
        if (Look() > 0)
        {
            var place = Place(0);
            force = place.Push * strengths[0];
            torque = Double3.Cross(place.Own, force);
        }
    }

    public override double LoadOf(double strength, Double3 force)
    {
        return strength;
    }

    public override void Keep()
    {
    }
}

/// <summary>Cuts what is in a level.</summary>
public sealed class Outlines : IOutlines
{
    public OutlineTouch? Between(LevelDocument document, Entity part, Entity on, Double3 point, Double3 axis)
    {
        ArgumentNullException.ThrowIfNull(document);
        var (u, v) = PolygonMath.PlaneAxes(axis);
        if (Outline.Of(BlocksOf(document, document.AllMembersOf(part).Prepend(part)), point, u, v) is not { } own
            || Outline.Of(BlocksOf(document, document.AllMembersOf(on).Prepend(on)), point, u, v) is not { } other)
        {
            return null;
        }

        var near = new NearPlace[1];
        (int, int)? last = null;
        return OutlineContact.Find(own, other, 1, 0, default, 0, near, ref last) == 0 ? null
            : new OutlineTouch(point + u * near[0].Other.X + v * near[0].Other.Y, u * -near[0].Looks.X + v * -near[0].Looks.Y, near[0].Gap);
    }

    /// <summary>All closed shapes of some objects.</summary>
    internal static IEnumerable<(Solid Solid, Pose Pose)> BlocksOf(LevelDocument document, IEnumerable<Entity> objects)
    {
        return objects.SelectMany(entity => document.PiecesOf(entity)).Where(piece => piece is { IsPoint: false, IsPlaceholder: false }).Select(piece => (piece.Solid!, piece.Pose));
    }
}
