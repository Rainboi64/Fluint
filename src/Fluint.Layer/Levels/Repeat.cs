//
// Repeat.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Globalization;
using System.Text.Json.Serialization;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels;

/// <summary>How the copies of a <see cref="Repeat" /> are arranged.</summary>
public enum RepeatKind
{
    /// <summary>One after the other, each a <see cref="Repeat.Step" /> further.</summary>
    Row,

    /// <summary>In rows along the own axes, on a floor or also above each other.</summary>
    Grid,

    /// <summary>Around the own Y axis.</summary>
    Around,

    /// <summary>Once more, on the other side of the plane that the own Y axis stands on.</summary>
    Mirror
}

/// <summary>
///     The group is shown several times. What is in it (its <see cref="GroupMember" />s, called <i>the first</i>) are normal objects that can be
///     edited; the others follow from them and from these numbers, and are nowhere in the file.
/// </summary>
/// <remarks>
///     <para>
///         It is always on an object that also has a <see cref="GroupMarker" /> and a <see cref="Pose" />. A program that does not know repeats
///         shows a group with the first in it.
///     </para>
///     <para>
///         All of it is relative to the pose: the axis and the plane go through its position, and their direction is its own Y axis, as with
///         joints. So turning or moving the whole changes nothing here.
///     </para>
/// </remarks>
/// <param name="Kind">How they are arranged. Says which of the other numbers count.</param>
/// <param name="Count">How many there are, with the first. In a grid: along the own X axis. A mirror has always 2.</param>
/// <param name="Step">In a row: the way from one to the next. In a grid: the distances along the own X, Y and Z axis.</param>
/// <param name="CountY">In a grid: how many above each other.</param>
/// <param name="CountZ">In a grid: how many along the own Z axis.</param>
/// <param name="Angle">
///     Around an axis: the degrees from the first to the last, counter-clockwise when the axis points at you. 360 without a
///     <paramref name="Rise" /> is a full circle, where the last is one step before the first.
/// </param>
/// <param name="Rise">Around an axis: how much further along the axis each one is than the one before, as in a spiral staircase.</param>
/// <param name="Upright">Around an axis: they are only put there and not turned, like the cabins of a Ferris wheel.</param>
[Component("fluint.repeat")]
public readonly record struct Repeat(RepeatKind Kind, int Count = 2, Vector3 Step = default, int CountY = 1, int CountZ = 1, float Angle = 360, float Rise = 0, bool Upright = false)
{
    /// <summary>More than this are not shown.</summary>
    public const int Most = 10_000;

    /// <summary>The largest <see cref="Angle" />, in both directions. Beyond a full circle only something with a <see cref="Rise" /> makes sense.</summary>
    public const float MostDegrees = 36_000;

    /// <summary>How many there are, with the first.</summary>
    [JsonIgnore]
    public long Total => Kind switch
    {
        RepeatKind.Mirror => 2,
        RepeatKind.Grid => Math.Max(1L, Count) * Math.Max(1, CountY) * Math.Max(1, CountZ),
        _ => Math.Max(1, Count)
    };

    /// <summary>Whether it goes once around, so that the last is next to the first.</summary>
    [JsonIgnore]
    public bool IsFullCircle => Kind == RepeatKind.Around && Rise == 0 && Math.Abs(Angle) >= 360;

    /// <summary>The degrees from one to the next.</summary>
    [JsonIgnore]
    public double DegreesBetween => IsFullCircle ? Math.CopySign(360.0, Angle) / Math.Max(1, Count) : Count > 1 ? (double)Angle / (Count - 1) : 0;

    /// <summary>What cannot be shown in these numbers, as a sentence, or null.</summary>
    [JsonIgnore]
    public string? Problem => !Enum.IsDefined(Kind) ? "A repeat of this kind is not known here."
        : Count < 1 || CountY < 1 || CountZ < 1 ? "A repeat has at least one."
        : Total > Most ? string.Create(CultureInfo.InvariantCulture, $"That would be {Total:#,0} of them, and a repeat has at most {Most:#,0}.")
        : !float.IsFinite(Step.X + Step.Y + Step.Z) || !float.IsFinite(Rise) || !float.IsFinite(Angle) || Math.Abs(Angle) > MostDegrees ? "The distances or the angle of the repeat are no usable numbers."
        : null;

    /// <summary>Where one of the others is, as a movement in the world: a point of the first goes to the point that this pose gives for it.</summary>
    /// <param name="frame">The pose of the repeat.</param>
    /// <param name="number">From 1 for the one after the first to <see cref="Total" /> - 1. In a grid X counts first, then Z, then Y.</param>
    /// <param name="middle">The middle of the first, which is what goes around when they are not turned.</param>
    /// <remarks>Not for a mirror, which no movement can do. See <see cref="Reflect" />.</remarks>
    public Pose PlaceOf(Pose frame, int number, Double3 middle)
    {
        switch (Kind)
        {
            case RepeatKind.Row:
                return Pose.At((frame.DirectionToWorld(Step) * number).ToVector3());
            case RepeatKind.Grid:
                var (x, z, y) = (number % Count, number / Count % CountZ, number / Count / CountZ);
                return Pose.At(frame.DirectionToWorld(new Double3((double)Step.X * x, (double)Step.Y * y, (double)Step.Z * z)).ToVector3());
            case RepeatKind.Around:
                var turn = TurnAbout(frame, DegreesBetween * number);
                Double3 axis = frame.Position;
                var rise = frame.DirectionToWorld(new Double3(0, 1, 0)) * ((double)Rise * number);
                return Upright
                    ? Pose.At((Pose.Rotate(turn, middle - axis) + axis - middle + rise).ToVector3())
                    : new Pose((axis - Pose.Rotate(turn, axis) + rise).ToVector3(), turn);
            default:
                return Pose.Identity;
        }
    }

    /// <summary>A turn about the own Y axis of a pose. Quarter turns about an axis of the world are exact.</summary>
    public static Quaternion TurnAbout(Pose frame, double degrees)
    {
        var up = frame.DirectionToWorld(new Double3(0, 1, 0)).ToVector3();
        foreach (var axis in (ReadOnlySpan<LevelAxis>)[LevelAxis.X, LevelAxis.Y, LevelAxis.Z])
        {
            var along = Vector3.Dot(up, axis.ToVector());
            if (Math.Abs(along) > 0.9999999f)
            {
                return Pose.About(axis, along > 0 ? degrees : -degrees);
            }
        }

        var own = Pose.About(LevelAxis.Y, degrees);
        var half = Math.Sqrt(Math.Max(0, 1 - (double)own.W * own.W)) * Math.Sign(own.Y);
        return Quaternion.Normalize(new Quaternion((float)(up.X * half), (float)(up.Y * half), (float)(up.Z * half), own.W));
    }

    /// <summary>A point on the other side of the plane that the own Y axis of a pose stands on.</summary>
    public static Double3 Reflect(Pose frame, Double3 point)
    {
        var normal = frame.DirectionToWorld(new Double3(0, 1, 0)).Normalized();
        return point - normal * (2 * Double3.Dot(point - frame.Position, normal));
    }

    // Vector3.Equals accepts a small difference; undo needs "exactly the value I left".
    public bool Equals(Repeat other)
    {
        return Kind == other.Kind && Count == other.Count && CountY == other.CountY && CountZ == other.CountZ && Exact.Same(Step, other.Step)
               && Angle.Equals(other.Angle) && Rise.Equals(other.Rise) && Upright == other.Upright;
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Kind, Count, CountY, CountZ, Exact.Hash(Step), Angle, Rise, Upright);
    }
}
