//
// Measured.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Fluint.Layer.Machines;
using Fluint.Layer.Playing;
using Fluint.Layer.Values;

namespace Fluint.Layer.Properties;

/// <summary>What a joint does now. It is in no file: whoever knows it adds it to the item, see <see cref="MeasuredItem" />.</summary>
public readonly record struct JointNow(
    [property: Value("Where it is now, counted from where it is at rest.")] double At,
    [property: Value("How fast it moves now, whatever its motor should do.")] double Speed,
    [property: Value("What its motor gives now. Only when it has a strongest force.")] double Force);

/// <summary>How something moves now that is loose, or that a joint or a script moves.</summary>
public readonly record struct GoingNow(
    [property: Value("How fast it goes, in any direction.", Unit = "m/s")] double Speed,
    [property: Value("How fast it turns, about any axis.", Unit = "rpm")] double Turning,
    [property: Value("It is loose and lies still until something touches it.")] bool Rests)
{
    /// <summary>In which direction it goes, and how fast.</summary>
    public Mathematics.Vector3 Way
    {
        get;
        init;
    }
}

/// <summary>An item of a level that plays, with what is only measured.</summary>
/// <param name="item">As it is now.</param>
/// <param name="joint">What it does when it is a joint, or null.</param>
public sealed class MeasuredItem(WorldObject item, Func<JointNow?>? joint) : IItem
{
    public string Name => item.Name;

    public Levels.Pose Place => item.Place;

    public Mathematics.Vector3 Size => item.Size;

    public string Material => item.Material;

    public string Class => item.Class;

    public Levels.PropertyMap Properties => item.Properties;

    public string Group => item.Group;

    public bool IsHidden => item.IsHidden;

    public bool TryGet<T>(out T part) where T : struct
    {
        object? found = typeof(T) == typeof(JointNow) ? joint?.Invoke()
            : typeof(T) == typeof(GoingNow) ? new GoingNow(item.Speed.Length(), item.Turning.Length() * 60 / Math.Tau, item.IsAsleep) { Way = item.Speed }
            : null;
        if (found is T own)
        {
            part = own;
            return true;
        }

        return item.TryGet(out part);
    }
}
