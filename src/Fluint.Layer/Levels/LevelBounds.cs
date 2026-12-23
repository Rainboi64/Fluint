//
// LevelBounds.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels;

/// <summary>An axis-aligned box given by its smallest and largest corner, in metres.</summary>
public readonly record struct LevelBounds(Vector3 Min, Vector3 Max)
{
    // Not written as JSON: they say nothing that the corners do not, and 1.2 - 1 comes out as 0.20000005.
    [JsonIgnore]
    public Vector3 Size => Max - Min;

    [JsonIgnore]
    public Vector3 Center => (Min + Max) * 0.5f;

    /// <summary>The box with these two opposite corners, given in any order.</summary>
    public static LevelBounds FromCorners(Vector3 a, Vector3 b)
    {
        return new LevelBounds(Vector3.Min(a, b), Vector3.Max(a, b));
    }

    /// <summary>The smallest box around the points, or null when there are none.</summary>
    public static LevelBounds? Around(IEnumerable<Vector3> points)
    {
        LevelBounds? result = null;
        foreach (var point in points)
        {
            result = result is { } box
                ? new LevelBounds(Vector3.Min(box.Min, point), Vector3.Max(box.Max, point))
                : new LevelBounds(point, point);
        }

        return result;
    }

    public LevelBounds Union(LevelBounds other)
    {
        return new LevelBounds(Vector3.Min(Min, other.Min), Vector3.Max(Max, other.Max));
    }

    /// <summary>The union of two optional boxes; null means "no box yet".</summary>
    public static LevelBounds? Union(LevelBounds? left, LevelBounds? right)
    {
        return left is { } a && right is { } b ? a.Union(b) : left ?? right;
    }

    /// <summary>Whether the boxes share more than a touching face, edge or corner.</summary>
    public bool Overlaps(LevelBounds other, float tolerance = 1e-4f)
    {
        return Min.X < other.Max.X - tolerance && other.Min.X < Max.X - tolerance
               && Min.Y < other.Max.Y - tolerance && other.Min.Y < Max.Y - tolerance
               && Min.Z < other.Max.Z - tolerance && other.Min.Z < Max.Z - tolerance;
    }

    public bool Contains(LevelBounds other, float tolerance = 1e-4f)
    {
        return other.Min.X >= Min.X - tolerance && other.Max.X <= Max.X + tolerance
               && other.Min.Y >= Min.Y - tolerance && other.Max.Y <= Max.Y + tolerance
               && other.Min.Z >= Min.Z - tolerance && other.Max.Z <= Max.Z + tolerance;
    }

    public bool Contains(Vector3 point, float tolerance = 1e-4f)
    {
        return Contains(new LevelBounds(point, point), tolerance);
    }

    /// <summary>The box where both overlap. Only meaningful when they do.</summary>
    public LevelBounds Intersection(LevelBounds other)
    {
        return new LevelBounds(Vector3.Max(Min, other.Min), Vector3.Min(Max, other.Max));
    }

    /// <summary>The eight corners.</summary>
    public Vector3[] Corners()
    {
        var corners = new Vector3[8];
        for (var i = 0; i < 8; i++)
        {
            corners[i] = new Vector3((i & 1) == 0 ? Min.X : Max.X, (i & 2) == 0 ? Min.Y : Max.Y,
                (i & 4) == 0 ? Min.Z : Max.Z);
        }

        return corners;
    }

    // Vector3.Equals treats nearly equal numbers as equal. Documents need exact equality.
    public bool Equals(LevelBounds other)
    {
        return Exact.Same(Min, other.Min) && Exact.Same(Max, other.Max);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Exact.Hash(Min), Exact.Hash(Max));
    }
}

/// <summary>
///     Exact comparison of vectors. The vector types' own <c>Equals</c> accepts a small difference, which is
///     wrong for undo ("is this still the value I left?") and for hashing.
/// </summary>
internal static class Exact
{
    public static bool Same(Vector2 a, Vector2 b)
    {
        return a.X.Equals(b.X) && a.Y.Equals(b.Y);
    }

    public static bool Same(Vector3 a, Vector3 b)
    {
        return a.X.Equals(b.X) && a.Y.Equals(b.Y) && a.Z.Equals(b.Z);
    }

    public static bool Same(Quaternion a, Quaternion b)
    {
        return a.X.Equals(b.X) && a.Y.Equals(b.Y) && a.Z.Equals(b.Z) && a.W.Equals(b.W);
    }

    public static int Hash(Vector3 v)
    {
        return HashCode.Combine(v.X, v.Y, v.Z);
    }
}
