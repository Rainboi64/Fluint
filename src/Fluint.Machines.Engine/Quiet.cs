//
// Quiet.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Engine;

/// <summary>Finds out whether a free machine stays where it is, with all that is joined to it.</summary>
/// <remarks>
///     It is the same rule as for loose things: a second within 2 mm and half a degree, or four seconds within 8 mm and two degrees. What rolls slowly leaves every place at some
///     time.
/// </remarks>
internal sealed class Quiet
{
    private const int Short = 120, Long = 480;

    private const double Degree = Math.PI / 180;

    private readonly Mechanism _mechanism;
    private readonly Spot _near, _far;

    public Quiet(Mechanism mechanism)
    {
        _mechanism = mechanism;
        (_near, _far) = (new Spot(mechanism.Ways.Length), new Spot(mechanism.Ways.Length));
    }

    /// <summary>Takes note of where it is after a step. True when it has stayed there for long enough.</summary>
    public bool Stays()
    {
        return Stays(_near, 0.002, 0.5 * Degree, Short) | Stays(_far, 0.008, 2 * Degree, Long);
    }

    /// <summary>Whether it has left its place in this step.</summary>
    public bool HasMoved => _near.Steps <= 1;

    /// <summary>As if it had come here just now.</summary>
    public void Forget()
    {
        (_near.Steps, _far.Steps) = (-1, -1);
    }

    private bool Stays(Spot spot, double way, double turn, int steps)
    {
        var free = _mechanism.Base!;
        if (spot.Steps < 0 || IsAway(spot, free, way, turn))
        {
            (spot.Point, spot.Turn, spot.Steps) = (free.Point, free.Before, 0);
            _mechanism.Values.CopyTo(spot.Values, 0);
        }

        return ++spot.Steps > steps;
    }

    private bool IsAway(Spot spot, FreeBase free, double way, double turn)
    {
        var (now, then) = (free.Before, spot.Turn);
        if ((free.Point - spot.Point).Length > way || Math.Abs(now.X * then.X + now.Y * then.Y + now.Z * then.Z + now.W * then.W) < Math.Cos(turn / 2))
        {
            return true;
        }

        for (var i = 0; i < spot.Values.Length; i++)
        {
            if (Math.Abs(_mechanism.Values[i] - spot.Values[i]) > (_mechanism.Ways[i].Slides ? way : turn))
            {
                return true;
            }
        }

        return false;
    }

    private sealed class Spot(int ways)
    {
        public readonly double[] Values = new double[ways];
        public Double3 Point;
        public RigidMotion Turn;
        public int Steps = -1;
    }
}
