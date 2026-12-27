//
// ISurface.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Text.Json.Serialization;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels;

/// <summary>The outside of one or more things, as something that others can stand on.</summary>
/// <remarks>It does not change, and can be asked from several threads at once.</remarks>
public interface ISurface
{
    /// <param name="point">Where to look from.</param>
    /// <param name="along">
    ///     Zero finds the nearest place. Any other direction finds a place straight ahead or behind the point that faces this
    ///     direction: with up, what is above or below it and can be stood on.
    /// </param>
    /// <returns>Null when there is none.</returns>
    SurfacePoint? Find(Vector3 point, Vector3 along = default);
}

/// <summary>A place on a surface.</summary>
/// <param name="Position">Where it is.</param>
/// <param name="Direction">Away from the surface, with length 1.</param>
public readonly record struct SurfacePoint(Vector3 Position, Vector3 Direction)
{
    public bool Equals(SurfacePoint other)
    {
        return Exact.Same(Position, other.Position) && Exact.Same(Direction, other.Direction);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Exact.Hash(Position), Exact.Hash(Direction));
    }
}
