//
// Meets.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Engine;

/// <summary>Where the parts of free machines touch something, followed through the pieces of one part of a step.</summary>
/// <remarks>
///     Loose things are pushed so that they are not faster than the way that is left. That is not enough for a machine that should roll without losing anything: here it is known where a
///     part would be at the end of the piece, and it is pushed so that it just touches there.
/// </remarks>
internal sealed class Meets
{
    private struct Meet
    {
        // Null where nothing has to be followed, and for what no machine moves.
        public Link? Own, Other;

        // The place on each side, as it is at rest. For what is not in a machine it is in the world.
        public Double3 OnOwn, OnOther;
    }

    private Meet[] _all = [];
    private double[] _before = [];

    /// <summary>For each point how far apart both were at the beginning of the piece.</summary>
    public ReadOnlySpan<double> Before => _before;

    /// <summary>Begins with where everything is now.</summary>
    public void Begin(List<TouchingPoint> touching, Func<MovingPart, (Dynamics Machine, Link Link)?> linkOf)
    {
        var points = CollectionsMarshal.AsSpan(touching);
        if (_all.Length < points.Length)
        {
            (_all, _before) = (new Meet[points.Length * 2], new double[points.Length * 2]);
        }

        for (var i = 0; i < points.Length; i++)
        {
            ref var point = ref points[i];
            ref var meet = ref _all[i];
            meet = default;
            _before[i] = point.Gap;
            if (point.Own == null || linkOf(point.Own) is not var (_, own))
            {
                continue;
            }

            var other = point.Part == null ? null : linkOf(point.Part)?.Link;
            var at = point.At - point.Normal * point.Gap;
            meet = new Meet { Own = own, Other = other, OnOwn = own.Motion.Back(point.At), OnOther = other?.Motion.Back(at) ?? at };
        }
    }

    /// <summary>Finds out where they touch now, and how far apart they are.</summary>
    /// <param name="touching">The points.</param>
    /// <param name="time">How much time has gone by since <see cref="Begin" />.</param>
    /// <param name="isNext">Another piece begins from here.</param>
    public void Look(List<TouchingPoint> touching, double time, bool isNext = false)
    {
        var points = CollectionsMarshal.AsSpan(touching);
        for (var i = 0; i < points.Length; i++)
        {
            ref readonly var meet = ref _all[i];
            if (meet.Own == null)
            {
                continue;
            }

            ref var point = ref points[i];
            var other = meet.Other?.Motion.Moved(meet.OnOther) ?? meet.OnOther + point.Speed * time;
            if (point.IsEdge)
            {
                (point.At, point.Normal) = point.Round.Over(meet.Own.Motion, other);
            }
            else
            {
                point.At = point.Round.Radius > 0 ? point.Round.Toward(meet.Own.Motion, meet.OnOwn, -point.Normal) : meet.Own.Motion.Moved(meet.OnOwn);
            }

            point.Gap = Double3.Dot(point.At - other, point.Normal);
            _before[i] = isNext ? point.Gap : _before[i];
        }
    }
}
