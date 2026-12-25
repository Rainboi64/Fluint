//
// SpaceForm.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Playing;

/// <summary>The space that a piece of a living thing fills.</summary>
/// <param name="pose">The middle of its underside, and how it is turned and tilted. Up is its own Y axis.</param>
/// <param name="size">Its width, height and depth along its own axes, in metres.</param>
/// <param name="name">The way to it.</param>
public sealed class SpaceForm(Pose pose, Vector3 size, PieceName name)
{
    public Pose Pose => pose;

    public Vector3 Size => size;

    public PieceName Name => name;
}
