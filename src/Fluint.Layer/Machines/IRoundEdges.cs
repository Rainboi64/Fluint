//
// IRoundEdges.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Layer.Machines;

/// <summary>Finds the axes in a block: the middle of every round edge, round end and hole, which is where a joint usually goes.</summary>
[Initialization(InitializationMethod.Singleton)]
public interface IRoundEdges : IModule
{
    /// <summary>All of them, the largest first. Two ends of the same cylinder are two edges.</summary>
    /// <param name="solid">A circle in it is a polygon with at least 8 even sides, and an arc is a part of one.</param>
    /// <param name="pose">Where it is.</param>
    IReadOnlyList<RoundEdge> Of(Solid solid, Pose pose);

    /// <summary>How the teeth of a gear look, or null when it is none.</summary>
    /// <param name="solid">The gear, with teeth outside, or inside for a ring.</param>
    /// <param name="pose">Where it is.</param>
    /// <param name="center">On its axis.</param>
    /// <param name="axis">With length 1.</param>
    ToothedEdge? TeethOf(Solid solid, Pose pose, Double3 center, Double3 axis);
}

/// <summary>A circle or an arc on a block.</summary>
/// <param name="Center">In the world.</param>
/// <param name="Axis">At right angles to it, with length 1, pointing out of the face.</param>
/// <param name="Radius">In metres.</param>
/// <param name="IsHole">Around a hole and not around material.</param>
/// <param name="IsWhole">All the way around. Otherwise it is an arc, such as the round end of a rod.</param>
public readonly record struct RoundEdge(Double3 Center, Double3 Axis, double Radius, bool IsHole, bool IsWhole);

/// <summary>The teeth of a gear.</summary>
/// <param name="Count">How many.</param>
/// <param name="Least">The distance from the axis to where they are nearest.</param>
/// <param name="Most">And to where they are farthest.</param>
/// <param name="IsInside">They point to the axis, as in a ring.</param>
public readonly record struct ToothedEdge(int Count, double Least, double Most, bool IsInside);
