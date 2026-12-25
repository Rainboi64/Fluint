//
// ISolidRounder.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;

namespace Fluint.Layer.Levels.Geometry;

/// <summary>Rounds edges of a solid, or cuts them off flat. Stateless.</summary>
/// <remarks>
///     <para>
///         A ball that rolls along the edge and touches both faces leaves this shape: outside of the solid it takes away what the ball
///         does not reach, and in an inner edge it fills that up. The size is the radius of the ball. One step is the straight line
///         between the two places it touches, a bevel. At square edges the size is also how far the faces become shorter.
///     </para>
///     <para>Faces keep their ids. The edges and the corners they end in are gone, and what is new has new ids.</para>
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface ISolidRounder : IModule
{
    /// <summary>The largest number of steps.</summary>
    public const int MostSteps = 32;

    /// <param name="solid">What to change. It may be concave, hollow and have holes.</param>
    /// <param name="edges">Which edges. Those between two faces that lie in one plane are left as they are.</param>
    /// <param name="size">The radius in metres. When it does not fit, the largest one that does is used.</param>
    /// <param name="steps">How many flat parts each edge becomes, from 1 to <see cref="MostSteps" />.</param>
    /// <param name="material">The material of the new faces. Null takes that of the larger face beside each edge.</param>
    /// <exception cref="LevelEditException">It cannot be done with any size.</exception>
    SolidRounding Round(Solid solid, IReadOnlyCollection<SolidEdge> edges, double size, int steps, string? material = null);

    /// <summary>The largest size that fits, whatever the steps.</summary>
    /// <exception cref="LevelEditException">None does.</exception>
    double Largest(Solid solid, IReadOnlyCollection<SolidEdge> edges);
}

/// <summary>A solid with round edges.</summary>
/// <param name="Solid">The result.</param>
/// <param name="Size">The size it has. Smaller than the one asked for when that did not fit.</param>
public sealed record SolidRounding(Solid Solid, double Size);
