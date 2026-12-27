//
// OpeningView.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Text.Json.Serialization;
using Fluint.Layer.Ecs;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels;

/// <summary>What the 3D view shows when the level is opened. A level without one opens where the person was in it last.</summary>
/// <remarks>It is a setting of the level like its air: saved and undone with it, and no object. When two users have made one at the same moment, the newer counts, see <see cref="LevelDocument.OpeningViewEntry" />.</remarks>
/// <param name="Position">Where the camera is.</param>
/// <param name="Target">What it looks at.</param>
/// <param name="Angle">Its vertical angle of view in degrees, as <see cref="LevelCamera.Zoom" />.</param>
/// <param name="Look">The name of the look, see <see cref="Looks.ViewLooks" />, or null for the one the person has chosen for the view.</param>
[Component("fluint.opening_view")]
public readonly record struct OpeningView(Vector3 Position, Vector3 Target, float Angle, string? Look = null)
{
    /// <summary>Of a camera that nobody has zoomed.</summary>
    public const float UsualAngle = 60;

    [JsonIgnore]
    public LevelCamera Camera => new(Position, Target, Angle) { View = LevelView.Perspective };

    // Vector3.Equals accepts a small difference; undo needs "exactly the value I left".
    public bool Equals(OpeningView other)
    {
        return (Angle, Look) == (other.Angle, other.Look) && Exact.Same(Position, other.Position) && Exact.Same(Target, other.Target);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Exact.Hash(Position), Exact.Hash(Target), Angle, Look);
    }
}
