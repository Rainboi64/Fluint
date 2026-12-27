//
// WheelWords.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using Fluint.Layer.Input;
using Fluint.Layer.Localization;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Tools;

/// <summary>What several tools have on the wheel. It has the same place, letter and word in all of them.</summary>
internal static class WheelWords
{
    public const string CountId = "count", DirectionId = "direction";

    /// <summary>What Enter does.</summary>
    public static WheelSlice Done(ILocalizationManager? texts, Action run)
    {
        return new WheelSlice("done", texts.Text("wheel.done", "Done"), Key.E, run) { Place = WheelPlace.Left, Action = MapKeys.Build };
    }

    /// <summary>How many of something. The numbers go behind it, see <see cref="WheelChoices" />.</summary>
    public static WheelSlice Count(ILocalizationManager? texts, string? title = null, string? problem = null)
    {
        return new WheelSlice(CountId, title ?? texts.Text("wheel.count", "How many"), Key.N, null) { Place = WheelPlace.DownLeft, Problem = problem };
    }

    /// <summary>One of the three axes, or none again.</summary>
    public static IEnumerable<WheelSlice> Direction(ILocalizationManager? texts, int? now, Action<int> set)
    {
        yield return new WheelSlice(DirectionId, texts.Text("wheel.direction", "Direction"), Key.D, null) { Place = WheelPlace.Down };
        foreach (var slice in WheelChoices.Of(DirectionId, [("x", "X", Key.X, 0), ("y", "Y", Key.Y, 1), ("z", "Z", Key.Z, 2)], axis => axis == now, set))
        {
            yield return slice;
        }
    }
}
