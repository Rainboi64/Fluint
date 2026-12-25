//
// MeasuringComponents.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Text.Json.Serialization;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Measuring;

/// <summary>
///     A line or a plane without end that is only there for the mouse to catch. It is an object with a name. Its <see cref="Levels.Pose" />
///     says where it is: the position is on it, and the own Y axis is the direction of the line, or looks away from the plane.
/// </summary>
/// <param name="IsPlane">A plane and not a line.</param>
[Component("fluint.guide")]
public readonly record struct Guide(bool IsPlane);

/// <summary>What of a thing a dimension holds on to.</summary>
public enum MeasuredSpot
{
    /// <summary>A point.</summary>
    Point,

    /// <summary>The corner <see cref="DimensionEnd.A" /> of a block.</summary>
    Corner,

    /// <summary>The middle of the edge between the corners <see cref="DimensionEnd.A" /> and <see cref="DimensionEnd.B" />.</summary>
    Middle,

    /// <summary>The middle of the face <see cref="DimensionEnd.A" />.</summary>
    FaceCenter,

    /// <summary>The centre of the circle or arc that the edge between two corners is a part of.</summary>
    CircleCenter,

    /// <summary>The line through an edge.</summary>
    Edge,

    /// <summary>The plane of a face.</summary>
    Face,

    /// <summary>The circle or arc that the edge between two corners is a part of.</summary>
    Circle,

    /// <summary>The line through <see cref="DimensionEnd.At" /> along <see cref="DimensionEnd.Along" />, where the thing has no edges with ids.</summary>
    Line,

    /// <summary>The plane through <see cref="DimensionEnd.At" /> at right angles to <see cref="DimensionEnd.Along" />.</summary>
    Plane,

    /// <summary>What was there is gone. <see cref="DimensionEnd.At" /> is where it was last, in the world.</summary>
    Lost
}

/// <summary>One end of a dimension: a spot on a thing, which it follows.</summary>
/// <param name="Thing">What it is on: a block, a copy or something else with a place of its own, but no group. None for a place in the level.</param>
/// <param name="Spot">What of it.</param>
/// <param name="At">
///     The point, in the thing's own coordinates and its own size, or in the world without a thing. For a line or a plane the place on it that is
///     meant, which says on which side an angle is.
/// </param>
/// <param name="Along">For <see cref="MeasuredSpot.Line" /> and <see cref="MeasuredSpot.Plane" />: the direction, or away from the plane, in the same coordinates.</param>
/// <param name="A">The id of a corner or a face. For a point, a line or a plane on a <see cref="Repeat" />: which of its others it is on, from 1.</param>
/// <param name="B">The id of the other corner of an edge.</param>
public readonly record struct DimensionEnd(
    StableId Thing,
    MeasuredSpot Spot,
    Vector3 At,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] Vector3 Along = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int A = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int B = 0)
{
    // Vector3.Equals accepts a small difference; undo needs "exactly the value I left".
    public bool Equals(DimensionEnd other)
    {
        return Thing == other.Thing && Spot == other.Spot && Exact.Same(At, other.At) && Exact.Same(Along, other.Along) && A == other.A && B == other.B;
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Thing, Spot, Exact.Hash(At), Exact.Hash(Along), A, B);
    }
}

public enum DimensionKind
{
    Distance,
    Angle,

    /// <summary>The diameter of something round, or the radius when it is only a part of a circle.</summary>
    Circle
}

/// <summary>Which part of a distance counts.</summary>
public enum DimensionWay
{
    /// <summary>All of it.</summary>
    Straight,

    /// <summary>Only along the X axis.</summary>
    X,

    /// <summary>Only up and down.</summary>
    Y,

    /// <summary>Only along the Z axis.</summary>
    Z,

    /// <summary>As seen from above: how high things are does not count.</summary>
    Top,

    /// <summary>As seen from the front: how far away things are does not count.</summary>
    Front,

    /// <summary>As seen from the side.</summary>
    Side
}

/// <summary>
///     A measure that stays: a distance, an angle or how large something round is. It is an object with a name and without a
///     <see cref="Pose" />, because it is where the things are that it holds on to. <see cref="IDimensions" /> says what it shows.
/// </summary>
/// <param name="Kind">What it measures.</param>
/// <param name="From">Where it begins, or the circle.</param>
/// <param name="To">Where it ends. The same as <paramref name="From" /> for a circle.</param>
/// <param name="Way">Which part of the distance or angle counts.</param>
/// <param name="Aside">
///     Where its line is: from the middle between both ends, from the tip of an angle or from the centre of a circle to the line. When both ends
///     are on the same thing it is along the thing's own axes and turns with it.
/// </param>
[Component("fluint.dimension")]
public readonly record struct Dimension(DimensionKind Kind, DimensionEnd From, DimensionEnd To, DimensionWay Way, Vector3 Aside)
{
    /// <summary>The thing that <see cref="Aside" /> turns with, or none.</summary>
    [JsonIgnore]
    public StableId Turning => From.Thing == To.Thing ? From.Thing : StableId.None;

    public bool Equals(Dimension other)
    {
        return Kind == other.Kind && From.Equals(other.From) && To.Equals(other.To) && Way == other.Way && Exact.Same(Aside, other.Aside);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Kind, From, To, Way, Exact.Hash(Aside));
    }
}
