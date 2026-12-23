//
// ISolidAlgorithms.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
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
