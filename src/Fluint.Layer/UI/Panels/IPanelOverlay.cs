//
// IPanelOverlay.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;

namespace Fluint.Layer.UI.Panels;

/// <summary>A panel that lies over everything else for a while, instead of having a place among the others.</summary>
/// <remarks>
///     It is found, drawn and read like every <see cref="IEditorPanel" />, so agents see what is in it with <c>panel-read</c>. It is in no
///     workspace and cannot be docked. Whoever draws the window shows all of them with <see cref="IPanelOverlays" />.
/// </remarks>
[Initialization(InitializationMethod.Instanced)]
public interface IPanelOverlay : IEditorPanel
{
    /// <summary>Whether it is on the screen now.</summary>
    bool IsOpen
    {
        get;
    }

    /// <summary>Where it is, and when it goes away by itself. Asked on every frame while it is open.</summary>
    OverlayPlace Place
    {
        get;
    }

    /// <summary>The person asked for it, for example with its key.</summary>
    void Open();

    /// <summary>
    ///     It goes away: the person pressed Esc or clicked somewhere else, or its time is over. Also called when it is not open.
    /// </summary>
    void Close();
}

/// <summary>Where an overlay is and how it behaves.</summary>
/// <param name="Edge">The edge of the window it is at, in the middle of it. For one that does not take the keyboard: of the space the window leaves for it.</param>
/// <param name="Distance">How far it is from that edge, in points.</param>
/// <param name="Width">How wide it is, in points, or 0 for as wide as it needs and can be.</param>
/// <param name="TakesKeyboard">
///     True for one that the person types into. Nothing else hears the keyboard and the mouse while it is open, a click outside or Esc
///     closes it, and then the keyboard goes back to where it was.
/// </param>
public sealed record OverlayPlace(OverlayEdge Edge, float Distance, float Width, bool TakesKeyboard = false)
{
    /// <summary>Goes away by itself after this time without <see cref="News" />, but never while the mouse is on it. Null for never.</summary>
    public TimeSpan? Fades
    {
        get;
        init;
    }

    /// <summary>The colour of a dot in front of everything, or null for none.</summary>
    public ThemeColor? Mark
    {
        get;
        init;
    }

    /// <summary>Whether it is only there to be read, so that the mouse goes through to what is below.</summary>
    public bool LetsThrough
    {
        get;
        init;
    }

    /// <summary>
    ///     Whether it covers everything below <see cref="Distance" />, down to the other edge. What is in it stands in the middle and is not wider than
    ///     <see cref="Width" />. Nothing below hears the keyboard and the mouse, but a click beside it and Esc do not close it: it says itself when it is done.
    ///     Dialogs and an overlay with the keyboard open above it.
    /// </summary>
    /// <remarks>
    ///     Together with <see cref="LetsThrough" /> it is glass over the whole window: only to be seen, without a ground, also over the wheel and dialogs, and everything below goes on as if it were
    ///     not there. <see cref="Distance" />, <see cref="Width" /> and <see cref="Height" /> do not matter then.
    /// </remarks>
    public bool Fills
    {
        get;
        init;
    }

    /// <summary>With <see cref="Fills" />: how high everything in it is together, so that it stands in the middle of a higher window. 0 begins at the top.</summary>
    public float Height
    {
        get;
        init;
    }

    /// <summary>See <see cref="Fills" />.</summary>
    public bool IsGlass => Fills && LetsThrough;

    /// <summary>Whether nothing else hears the keyboard and the mouse while it is open.</summary>
    public bool HoldsInput => TakesKeyboard || (Fills && !LetsThrough);

    /// <summary>What it says now. The time begins again whenever this is another text.</summary>
    public string News
    {
        get;
        init;
    } = "";
}

public enum OverlayEdge
{
    Top,
    Bottom
}
