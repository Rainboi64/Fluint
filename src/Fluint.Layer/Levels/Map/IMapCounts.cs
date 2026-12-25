//
// IMapCounts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using Fluint.Layer.Editor.Tools;

namespace Fluint.Layer.Levels.Map;

/// <summary>
///     Whole numbers that can be changed while another number follows the mouse, such as how many corners a block has while it is pulled
///     up. A key of its own gives it scrolling and digits, and takes them away again. See <see cref="MapAmount.Counts" />.
/// </summary>
public interface IMapCounts
{
    /// <summary>Whether scrolling and digits are for this now, and not for the number that follows the mouse.</summary>
    bool IsOn
    {
        get;
    }

    /// <summary>What to write beside the mouse while it is on, for example <c>6 corners</c>.</summary>
    string Text
    {
        get;
    }

    /// <summary>For the line at the bottom: what scrolling does while it is on, and what its key does next.</summary>
    string Hint(IMapContext context);

    /// <summary>
    ///     One frame. It looks for its key, and while it is on it takes <see cref="IMapContext.Scroll" /> and digits. When something has changed,
    ///     <see cref="MapAmount.Request" /> gives another operation, and that is what makes it visible.
    /// </summary>
    void Update(IMapContext context, InputFrame input);

    /// <summary>Marks over one view.</summary>
    void Draw(IMapContext context, IMapPainter painter);
}
