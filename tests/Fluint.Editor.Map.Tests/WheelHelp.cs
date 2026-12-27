//
// WheelHelp.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Input;
using Fluint.Layer.UI.Panels;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>What the wheel offers, for tests that have no window.</summary>
internal static class WheelHelp
{
    /// <summary>The ring over the view that is used now, and what is behind it.</summary>
    public static WheelContent Wheel(this MapController map)
    {
        if (map.WheelOf(map.State.ActiveView) is not { } offer)
        {
            return WheelContent.Empty;
        }

        // Whatever a test looks at: one that has lost its letter shares it with another one in the same ring.
        var content = new WheelContent(offer);
        foreach (var ring in content.First.Select(slice => content.BehindOf(slice.Id)).Append(content.First))
        {
            Assert.All(ring, slice => Assert.False(slice.Letter == Key.Unknown && offer.Slices.Single(one => one.Id == slice.Id).Letter != Key.Unknown, $"The letter of {slice.Title} is taken."));
        }

        return content;
    }

    /// <summary>The slice that some letters lead to.</summary>
    public static WheelSlice Typed(this MapController map, params Key[] letters)
    {
        return map.Wheel().Ways().Single(way => way.Letters.SequenceEqual(letters)).Slice;
    }

    /// <summary>All of them as a person would type them: "D M Mirror".</summary>
    public static string[] Ways(this MapController map)
    {
        return [.. map.Wheel().Ways().Select(way => $"{string.Join(' ', way.Letters.Select(KeyNames.Of))} {way.Slice.Title}")];
    }
}
