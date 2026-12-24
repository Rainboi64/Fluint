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

/// <summary>Takes a shape, such as a box, out of a solid. Stateless.</summary>
/// <remarks>
///     <para>
///         What is left stays one solid with a hole in it, and its faces keep their ids: the side of a wall is still
///         the same face after a window was cut into it. Only when the cut really separates it are there several parts.
///     </para>
///     <para>
///         An implementation gives a sound result or none: when the solid was sound and the result would not be, it
///         throws.
///     </para>
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface ISolidSubtractor : IModule
{
    /// <param name="solid">What to cut. It may be concave, hollow and have holes.</param>
    /// <param name="cutter">
    ///     The sides of the shape to take away, relative to the solid's own origin, facing out of that shape. The
    ///     shape is what lies behind all of them.
    /// </param>
    /// <param name="material">The material of the new faces. Null takes the solid's most used one.</param>
    /// <exception cref="LevelEditException">There is no sound result.</exception>
    SolidDifference Subtract(Solid solid, IReadOnlyList<SolidPlane> cutter, string? material = null)
    {
        return Subtract(solid, [cutter], material);
    }

    /// <summary>The same with a shape that need not be convex, put together from parts that are.</summary>
    /// <param name="solid">What to cut. It may be concave, hollow and have holes.</param>
    /// <param name="parts">
    ///     Each like the cutter of the other method. Everything in any of them is taken away, in one go: where two parts touch
    ///     nothing is left between them, and what lies in one plane becomes one face.
    /// </param>
    /// <param name="material">The material of the new faces. Null takes the solid's most used one.</param>
    /// <exception cref="LevelEditException">There is no sound result.</exception>
    SolidDifference Subtract(Solid solid, IReadOnlyList<IReadOnlyList<SolidPlane>> parts, string? material = null);
}

/// <summary>What is left of a solid after something was taken out of it.</summary>
/// <param name="Missed">Nothing was cut; <paramref name="Parts" /> is the solid itself.</param>
/// <param name="Parts">
///     The solids that are left, largest first. Usually one; none when the solid was completely inside the cutter.
///     All keep the ids of the faces and vertices they got from the original.
/// </param>
public sealed record SolidDifference(bool Missed, ImmutableArray<Solid> Parts);

/// <summary>
///     Cuts polygons into triangles, also concave ones. Stateless. Everything that draws, measures or exports uses
///     the same one, so all of them split an uneven face along the same diagonal.
/// </summary>
[Initialization(InitializationMethod.Singleton)]
public interface ISolidTriangulator : IModule
{
    /// <summary>
    ///     Triangulates a face. Returns positions in <see cref="SolidFace.Vertices" />, three per triangle, with
    ///     the same winding as the face.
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
