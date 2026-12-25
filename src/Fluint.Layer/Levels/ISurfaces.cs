//
// ISurfaces.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using Fluint.Layer.Ecs;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels;

/// <summary>The outside of one or more things that something can stand on, whatever they are made of.</summary>
/// <remarks>It never changes and can be asked from any thread. The same question always has the same answer, to the last bit.</remarks>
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

/// <param name="Position">The place.</param>
/// <param name="Direction">Away from the surface, with length 1.</param>
public readonly record struct SurfacePoint(Vector3 Position, Vector3 Direction)
{
    /// <summary>Which of the things it belongs to, as its place in the list they were given in.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Thing
    {
        get;
        init;
    }

    public bool Equals(SurfacePoint other)
    {
        return Exact.Same(Position, other.Position) && Exact.Same(Direction, other.Direction) && Thing == other.Thing;
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Exact.Hash(Position), Exact.Hash(Direction), Thing);
    }
}

/// <summary>What a script has asked <see cref="ISurface.Find" /> and the answer, or null when nothing was there.</summary>
public readonly record struct SurfaceQuestion(Vector3 Point, Vector3 Along, SurfacePoint? Answer)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Vector3 Along
    {
        get;
        init;
    } = Along;

    public bool Equals(SurfaceQuestion other)
    {
        return Exact.Same(Point, other.Point) && Exact.Same(Along, other.Along) && Answer == other.Answer;
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Exact.Hash(Point), Exact.Hash(Along), Answer);
    }
}

/// <summary>Makes a <see cref="ISurface" /> from things in a level. Replace it to let things grow on something new.</summary>
[Initialization(InitializationMethod.Singleton)]
public interface ISurfaces : IModule
{
    /// <param name="document">The level.</param>
    /// <param name="things">
    ///     Any objects. A group stands for what is in it, a living object for what it has grown into. What is not there any more is
    ///     left out, unless <paramref name="gone" /> has it.
    /// </param>
    /// <param name="frame">Questions and answers are relative to this.</param>
    /// <param name="gone">What was kept of things that were deleted. They answer with it.</param>
    /// <param name="links">Of the document as it is now, for somebody who asks often. Otherwise worked out here.</param>
    PlacedSurface Of(LevelDocument document, IReadOnlyList<StableId> things, Pose frame, GrownOnGone gone = default, GrowthLinks? links = null);
}

/// <param name="Surface">The surface.</param>
/// <param name="Fingerprint">The form of the things and where they are, as a short text. The same text means the same answers.</param>
public sealed record PlacedSurface(ISurface Surface, string Fingerprint);
