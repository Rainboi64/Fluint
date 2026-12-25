//
// IOutlines.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Layer.Machines;

/// <summary>Finds where one part would ride on the outline of another one, see <see cref="JointKind.Cam" />.</summary>
[Initialization(InitializationMethod.Singleton)]
public interface IOutlines : IModule
{
    /// <summary>Cuts both with a plane and looks where the two outlines are nearest to each other, as everything is at rest.</summary>
    /// <param name="document">The level.</param>
    /// <param name="part">What rides: a block, a copy or a group.</param>
    /// <param name="on">What has the outline.</param>
    /// <param name="point">On the plane.</param>
    /// <param name="axis">At right angles to it, with length 1.</param>
    /// <returns>Null when the plane misses one of them.</returns>
    OutlineTouch? Between(LevelDocument document, Entity part, Entity on, Double3 point, Double3 axis);
}

/// <summary>Where two outlines are nearest to each other.</summary>
/// <param name="Place">On the outline that the other one rides on, in the world.</param>
/// <param name="Push">The direction in which that outline pushes, with length 1.</param>
/// <param name="Gap">How far apart they are, in metres. Less than 0 when they are inside each other.</param>
public readonly record struct OutlineTouch(Double3 Place, Double3 Push, double Gap);
