//
// IRoundEdges.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Levels;

namespace Fluint.Layer.Levels.Geometry;

/// <summary>Finds the axes in a block: the middle of every round edge, round end and hole.</summary>
[Initialization(InitializationMethod.Singleton)]
public interface IRoundEdges : IModule
{
    /// <summary>All of them, the largest first. Two ends of the same cylinder are two edges.</summary>
    /// <param name="solid">A circle in it is a polygon with at least 8 even sides, and an arc is a part of one.</param>
    /// <param name="pose">Where it is.</param>
    IReadOnlyList<RoundEdge> Of(Solid solid, Pose pose);
}

/// <summary>A circle or an arc on a block.</summary>
/// <param name="Center">In the world.</param>
/// <param name="Axis">At right angles to it, with length 1, pointing out of the face.</param>
/// <param name="Radius">In metres.</param>
/// <param name="IsHole">Around a hole and not around material.</param>
/// <param name="IsWhole">All the way around. Otherwise it is an arc, such as the round end of a rod.</param>
public readonly record struct RoundEdge(Double3 Center, Double3 Axis, double Radius, bool IsHole, bool IsWhole);
