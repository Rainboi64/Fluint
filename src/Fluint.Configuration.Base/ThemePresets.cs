//
// ThemePresets.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.UI;

namespace Fluint.Configuration.Base;

/// <summary>The looks that come with Fluint. The first is made of the defaults, so it needs no values here.</summary>
internal static class ThemePresets
{
    public static readonly IReadOnlyList<ThemePreset> All =
    [
        new("lavender", "Lavender", "Quiet greys, lavender, and corners that are hardly round.", new ThemeValues()),
        // What the defaults were until lavender came. A role that is not here has kept its default, or is newer.
        Of("purple", "Purple", "Neutral greys, bright purple and square corners: how Fluint looked before.", """
            Backdrop #1A1A1A, Field #1A1A1A, Pane #1F1F1F, Panel #242424, Raised #333333, Hover #424242, Pressed #525252, Border #3B3B3B,
            Text #CCCCCC, Muted #9E9E9E, Faint #666666, Accent #ED6AFF, AccentFill #ED6AFF, AccentHover #F392FF, AccentPressed #C94FDB,
            Wire #9A9A9A, Surface #A0A0A0, GridMinor #262626, GridMajor #303030, GridCoarse #3D3D3D, GroundMinor #424242, GroundMajor #5E5E5E,
            WindowRounding 0, ChildRounding 0, PopupRounding 0, FrameRounding 0, ScrollbarRounding 0, GrabRounding 0, TabRounding 0
            """)
    ];

    private static ThemePreset Of(string id, string title, string description, string values)
    {
        return new ThemePreset(id, title, description, new ThemeValues().With(
            values.Split(',', StringSplitOptions.TrimEntries).Select(entry => entry.Split(' ', 2)).Select(entry => KeyValuePair.Create(ThemeRole.Find(entry[0])!, entry[1])), 0));
    }
}
