//
// RepeatInfo.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels;

/// <summary>What a description says about a <see cref="Repeat" />.</summary>
/// <param name="Kind">How they are arranged.</param>
/// <param name="Total">How many there are, with the first.</param>
public sealed record RepeatInfo(RepeatKind Kind, int Total)
{
    /// <summary>In a grid: how many along its first side, above each other, and along its other side.</summary>
    public IReadOnlyList<int>? Counts
    {
        get;
        init;
    }

    /// <summary>The way from one to the next: of a row in the world, of a grid along its own sides, as <c>set_repeat</c> takes it.</summary>
    public Vector3? Step
    {
        get;
        init;
    }

    /// <summary>The direction of the axis or the one that the mirror looks in. It goes through the position of the object.</summary>
    public Vector3? Axis
    {
        get;
        init;
    }

    /// <summary>The degrees from the first to the last.</summary>
    public double? Angle
    {
        get;
        init;
    }

    /// <summary>How much further along the axis each is than the one before.</summary>
    public double? Rise
    {
        get;
        init;
    }

    /// <summary>Whether they are only put there and not turned.</summary>
    public bool? Upright
    {
        get;
        init;
    }
}
