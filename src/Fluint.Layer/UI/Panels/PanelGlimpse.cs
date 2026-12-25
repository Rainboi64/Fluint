//
// PanelGlimpse.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

namespace Fluint.Layer.UI.Panels;

/// <summary>
///     What the screen shows differently only for now, while the layout itself stays as it is: it is not saved, and there is nothing to
///     take back.
/// </summary>
/// <remarks>Several can want something at the same time, so everybody changes only the part that is theirs.</remarks>
public sealed record PanelGlimpse
{
    public static readonly PanelGlimpse None = new();

    /// <summary>Whether all panels that are not views are away. It ends when a panel is opened, closed or moved.</summary>
    public bool OnlyViews
    {
        get;
        init;
    }

    /// <summary>A panel that is on the screen as if it was open and in front, for example as long as a key is held.</summary>
    public string? Panel
    {
        get;
        init;
    }

    /// <summary>A panel that has the space of the panels above and below it as well, for example while the person writes in it. Views keep theirs.</summary>
    public string? Tall
    {
        get;
        init;
    }
}
