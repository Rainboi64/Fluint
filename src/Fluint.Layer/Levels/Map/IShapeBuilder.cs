//
// IShapeBuilder.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

namespace Fluint.Layer.Levels.Map;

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
}
