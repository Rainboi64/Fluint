//
// Air.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Values;

namespace Fluint.Layer.Machines;

/// <summary>The air of a level. What is loose, and every machine that feels its weight, is held back, carried and blown away by it. A level without one is empty, as if on the moon.</summary>
/// <remarks>
///     It is on an entity of its own that is no object, like the colour of a material, so undo, saving and several users work as for everything else. When two users make one at the same
///     moment the newer counts, see <see cref="LevelDocument.AirEntry" />. It is the same everywhere in the level; only its wind changes with time.
/// </remarks>
/// <param name="Density">In kilograms per cubic metre.</param>
/// <param name="Wind">Where it goes and how fast, in metres per second.</param>
/// <param name="Gust">How much faster it is at the height of a gust, in metres per second.</param>
/// <param name="Every">The time from one gust to the next, in seconds.</param>
[Component("fluint.air")]
public readonly record struct Air(
    [property: Value("How thick it is. At the sea it is 1.225, on a high mountain 0.5, and water has 1000.", Min = 0.001, Max = 1000, Step = 0.05, Unit = "kg/m³")] float Density = Air.AtTheSea,
    Vector3 Wind = default,
    [property: Value("How much faster the wind is at the height of a gust.", Min = 0, Max = Air.FastestWind, Step = 0.5, Unit = "m/s")] float Gust = 0,
    [property: Value("The time from one gust to the next.", Min = 0.5, Max = 600, Step = 0.5, Unit = "s")] float Every = Air.UsualTime)
{
    /// <summary>At the sea, at 15 °C.</summary>
    public const float AtTheSea = 1.225f;

    public const float UsualTime = 6, FastestWind = 100;

    /// <summary>What a level gets that says nothing more.</summary>
    public static Air Usual => new(AtTheSea);

    /// <summary>Whether its wind is not always the same.</summary>
    public bool Changes => Gust > 0 && Every > 0 && Wind != Vector3.Zero;

    /// <summary>What it does at a moment of a run. Each gust comes and goes evenly, and a run begins between two of them.</summary>
    /// <param name="time">In seconds since the beginning of the run.</param>
    public AirFlow At(double time)
    {
        Double3 wind = Wind;
        return new AirFlow(Density, !Changes ? wind : wind + wind.Normalized() * (Gust * (1 - Math.Cos(Math.Tau * (time / Every))) / 2));
    }

    // Vector3.Equals accepts a small difference; undo needs "exactly the value I left".
    public bool Equals(Air other)
    {
        return (Density, Gust, Every) == (other.Density, other.Gust, other.Every) && Exact.Same(Wind, other.Wind);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Density, Exact.Hash(Wind), Gust, Every);
    }
}

/// <summary>The air at one moment.</summary>
/// <param name="Density">In kilograms per cubic metre.</param>
/// <param name="Wind">In metres per second.</param>
public readonly record struct AirFlow(double Density, Double3 Wind);

/// <summary>What the air does to something, as one force and one torque.</summary>
/// <param name="Force">In N.</param>
/// <param name="Torque">In N·m, about the point that was asked for.</param>
public readonly record struct AirPush(Double3 Force, Double3 Torque);

/// <summary>How much more the air holds something back when it moves a little faster. Whoever goes in steps has to make them so small that this does not turn it around.</summary>
/// <param name="Going">In N for each metre per second.</param>
/// <param name="Turning">In N·m for each radian per second, about the point that was asked for.</param>
public readonly record struct AirHold(Inertia Going, Inertia Turning);
