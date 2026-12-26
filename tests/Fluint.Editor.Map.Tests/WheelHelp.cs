//
// WheelHelp.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Input;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Tests;

/// <summary>What the wheel offers, for tests that have no window.</summary>
internal static class WheelHelp
{
    /// <summary>The ring over the view that is used now, and what is behind it.</summary>
    public static WheelContent Wheel(this MapController map)
    {
        return map.WheelOf(map.State.ActiveView) is { } offer ? new WheelContent(offer) : WheelContent.Empty;
    }

    /// <summary>The slice that some letters lead to.</summary>
    public static WheelSlice Typed(this MapController map, params Key[] letters)
    {
        return map.Wheel().Ways().Single(way => way.Letters.SequenceEqual(letters)).Slice;
    }

    /// <summary>All of them as a person would type them: "J M Motor".</summary>
    public static string[] Ways(this MapController map)
    {
        return [.. map.Wheel().Ways().Select(way => $"{string.Join(' ', way.Letters.Select(KeyNames.Of))} {way.Slice.Title}")];
    }
}
