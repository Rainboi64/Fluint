//
// IShapeBuilder.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using Fluint.Layer.Levels.Geometry;

namespace Fluint.Layer.Levels.Map;

/// <summary>What can be counted in a block that is drawn.</summary>
/// <param name="Corners">How many corners its outline has, see <see cref="EvenOutline" />. Null when its shape decides that, or the lines it was drawn with.</param>
/// <param name="PartsX">Into how many parts its surface is divided along X. On a slope: along the direction of the slope that is nearest to X.</param>
/// <param name="PartsY">The same along Y.</param>
/// <param name="PartsZ">The same along Z.</param>
public readonly record struct BlockCounts(int? Corners, int PartsX = 1, int PartsY = 1, int PartsZ = 1)
{
    /// <summary>The most parts in one direction.</summary>
    public const int MostParts = 32;

    /// <summary>A box in one piece, which is what every new block begins as.</summary>
    public static BlockCounts Plain => new(EvenOutline.Rectangle);
}

/// <summary>
///     A tool that builds the shape chosen in <see cref="MapState.Shape" /> into a box that the person draws. While such a tool
///     is active, the panel "Details" shows the shapes, their options, and the box.
/// </summary>
/// <remarks>Implement it next to <see cref="IMapTool" />. <see cref="IMapTool.Cancel" /> throws away what is not built yet.</remarks>
public interface IShapeBuilder
{
    /// <summary>The box that can be changed: of the block that was just built, or of one that is not built yet. Null when there is none.</summary>
    LevelBounds? BoxOf(IMapContext context);

    /// <summary>The name of the block that is built and can still be adjusted, or null.</summary>
    string? Adjusted(IMapContext context);

    /// <summary>Why the box cannot be built as it is now, or null.</summary>
    string? ProblemOf(IMapContext context);

    /// <summary>The person has chosen another box, or another shape, material or option in <see cref="IMapContext.State" />.</summary>
    void Change(IMapContext context, LevelBounds box);

    /// <summary>How many corners and parts the block has that can be changed. Null when there is none.</summary>
    BlockCounts? CountsOf(IMapContext context) => null;

    /// <summary>The person has chosen other numbers for the block.</summary>
    void Change(IMapContext context, BlockCounts counts)
    {
    }
}
