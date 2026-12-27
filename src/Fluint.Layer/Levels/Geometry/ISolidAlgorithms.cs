//
// ISolidAlgorithms.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace Fluint.Layer.Levels.Geometry;

// Calculations on solids that more than one module needs. Solid itself says what a shape is and answers what has one
// answer; these can be done in better and worse ways, so they are services and can be replaced while the program runs.

/// <summary>Cuts a solid in two with a plane and closes the cut. Stateless.</summary>
/// <remarks>
///     Vertices and faces keep their ids in the part they end up in; a face that was cut keeps its id in both.
///     Points closer to the plane than <see cref="Solid.Tolerance" /> count as lying in it.
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface ISolidSplitter : IModule
{
    /// <param name="solid">The solid to cut. It may be concave or hollow.</param>
    /// <param name="plane">The plane, relative to the solid's own origin.</param>
    /// <param name="capMaterial">The material of the new faces. Null takes the solid's most used one.</param>
    SolidSplit Split(Solid solid, SolidPlane plane, string? capMaterial = null);
}

/// <summary>What is left of a solid on each side of a plane. Null means nothing is.</summary>
/// <param name="Front">The part on the side the plane's normal points to.</param>
/// <param name="Back">The part on the other side.</param>
/// <param name="FrontCap">The faces that close the cut on the front part.</param>
/// <param name="BackCap">The faces that close the cut on the back part.</param>
public readonly record struct SolidSplit(Solid? Front, Solid? Back, ImmutableArray<int> FrontCap,
    ImmutableArray<int> BackCap);

/// <summary>What becomes of several solids.</summary>
public enum SolidCombining
{
    /// <summary>One solid of all of them. The walls inside are gone.</summary>
    Join,

    /// <summary>Only what is in all of them.</summary>
    Overlap,

    /// <summary>The first one, without what is in any of the others.</summary>
    Subtract
}

/// <summary>Makes solids out of several others: joined, only what they share, or one without the others. Stateless.</summary>
/// <remarks>
///     <para>
///         The first solid stays what it is as far as possible: its faces and corners keep their ids, and the side of a wall is
///         still the same face after a window was cut into it. The solids may be concave, hollow and have holes, and bent faces
///         where the others do not reach.
///     </para>
///     <para>
///         An implementation gives a sound result or none: when the solids were sound and the result would not be, it
///         throws.
///     </para>
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface ISolidCombiner : IModule
{
    /// <param name="solid">The first one.</param>
    /// <param name="others">At least one, relative to the origin of the first.</param>
    /// <param name="how">What to do with them.</param>
    /// <param name="material">The material of the walls that <see cref="SolidCombining.Subtract" /> makes. Null takes the most used one of the first solid.</param>
    /// <exception cref="LevelEditException">There is no sound result.</exception>
    SolidCombination Combine(Solid solid, IReadOnlyList<Solid> others, SolidCombining how, string? material = null);
}

/// <summary>What <see cref="ISolidCombiner" /> has made.</summary>
/// <param name="Missed">When something was to be taken away: nothing of it was in the solid. <paramref name="Parts" /> is the solid itself.</param>
/// <param name="Parts">
///     The solids, largest first. Usually one. None when nothing is left or shared. All keep the ids of the faces and vertices
///     they got from the first solid.
/// </param>
/// <param name="Apart">
///     When joining: which of the others do not touch the first one, also not by way of the rest, by their place in the list. They are pieces
///     of their own in the one solid.
/// </param>
public sealed record SolidCombination(bool Missed, ImmutableArray<Solid> Parts, ImmutableArray<int> Apart);

/// <summary>
///     Cuts polygons into triangles, also concave ones. Stateless. Everything that draws, measures or exports uses
///     the same one, so all of them split an uneven face along the same diagonal.
/// </summary>
[Initialization(InitializationMethod.Singleton)]
public interface ISolidTriangulator : IModule
{
    /// <summary>
    ///     Triangulates a face. Returns positions in <see cref="SolidFace.Vertices" />, three per triangle, with
    ///     the same winding as the face. The array may be shared, so do not change it.
    /// </summary>
    int[] Triangulate(Solid solid, SolidFace face);

    /// <summary>
    ///     Triangulates a counter-clockwise polygon. Returns indices into it, three per triangle.
    /// </summary>
    /// <param name="polygon">
    ///     The corners. A corner may appear twice where a line leads to a hole and back.
    /// </param>
    /// <remarks>
    ///     An outline that crosses itself is covered as well as possible. <see cref="ILevelQueries.Validate" />
    ///     finds such faces.
    /// </remarks>
    int[] Triangulate(ReadOnlySpan<Double2> polygon);
}
