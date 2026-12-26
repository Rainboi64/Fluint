//
// IMapOverlay.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels.Map;

/// <summary>
///     Something that the views of the map editor show whatever tool is active, such as marks for what has no shape of its own. Every class that
///     implements this is found by the module scan.
/// </summary>
/// <remarks>It keeps nothing that matters: with another version of its module it begins anew.</remarks>
[Initialization(InitializationMethod.Instanced)]
public interface IMapOverlay : IModule
{
    /// <summary>
    ///     Whether it also has something for a finished picture, see <see cref="IMapContext.IsFinished" />, such as buttons for what one watches there.
    ///     Otherwise it is not asked for those views. No marks there, and nothing that is always to be seen: only what is needed, while the mouse is near it.
    /// </summary>
    bool IsForFinished => false;

    /// <summary>Those with a higher number are drawn over the others, and are asked first whether a click is for them.</summary>
    int Order => 0;

    /// <summary>Called once for every picture, before the editor looks at what has changed.</summary>
    void Update(IMapContext context)
    {
    }

    /// <summary>Draws over one view, below what the active tool draws. Called for every visible view; <see cref="IMapPainter.View" /> says which.</summary>
    void Draw(IMapContext context, IMapPainter painter);

    /// <summary>Whether a click at a point of <see cref="IMapContext.View" /> is for this and not for the active tool.</summary>
    bool TakesClick(IMapContext context, Vector2 point)
    {
        return false;
    }

    /// <summary>Whether scrolling at a point of <see cref="IMapContext.View" /> is for this and moves neither the view nor what the active tool makes.</summary>
    bool TakesScroll(IMapContext context, Vector2 point)
    {
        return false;
    }

    /// <summary>It was scrolled where <see cref="TakesScroll" /> said so.</summary>
    /// <param name="context">The editor.</param>
    /// <param name="point">Where the mouse is.</param>
    /// <param name="steps">As in <see cref="IMapContext.Scroll" />, and never 0.</param>
    void Scroll(IMapContext context, Vector2 point, int steps)
    {
    }

    /// <summary>The left button was pressed where <see cref="TakesClick" /> said so.</summary>
    void Click(IMapContext context, Vector2 point)
    {
    }

    /// <summary>Called for every picture after <see cref="Click" /> while the button is held, also when the mouse has left the view.</summary>
    void Drag(IMapContext context, Vector2 point)
    {
    }

    /// <summary>Esc was pressed while the button is held: puts back what <see cref="Drag" /> did. False when there is nothing to put back; then nothing happens.</summary>
    bool GiveUp(IMapContext context)
    {
        return false;
    }

    /// <summary>The button was let go after <see cref="Click" />, or the editor has to stop what is under way.</summary>
    void Release(IMapContext context, Vector2 point)
    {
    }
}
