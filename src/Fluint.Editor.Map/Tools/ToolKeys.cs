//
// ToolKeys.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Tools;

/// <summary>The keys that several tools look for themselves, in the same words. See <see cref="IMapTool.ActionsOf" />.</summary>
internal static class ToolKeys
{
    public static readonly (string Binding, string Name)[] Axes = [(MapKeys.AxisX, "X"), (MapKeys.AxisY, "Y"), (MapKeys.AxisZ, "Z")];

    /// <summary>One thing with a key of <see cref="MapKeys" />.</summary>
    public static PanelAction Of(IMapContext context, string id, string title, string binding, string? brief = null)
    {
        return new PanelAction(id, title, null) { Short = brief, Binding = binding, Keys = MapKeys.Of(context).WorkingOf(binding), IsForNow = true };
    }

    public static PanelAction Done(IMapContext context, ILocalizationManager? texts, string? title = null)
    {
        return Of(context, "done", title ?? texts.Text("now.done", "Done"), MapKeys.Build, title == null ? null : texts.Text("now.done", "Done"));
    }

    /// <summary>Esc, in the middle of something.</summary>
    public static PanelAction GiveUp(IMapContext context, ILocalizationManager? texts, string? title = null)
    {
        return Of(context, "escape", title ?? texts.Text("now.escape.give_up", "Give it up"), MapKeys.Cancel, title == null ? null : texts.Text("now.escape.give_up.short", "Give up"));
    }

    public static PanelAction Counts(IMapContext context, ILocalizationManager? texts)
    {
        return Of(context, "counts", texts.Text("now.counts", "How many: scrolling and digits say it"), MapKeys.Counts, texts.Text("now.counts.short", "How many"));
    }

    public static IEnumerable<PanelAction> Along(IMapContext context, ILocalizationManager? texts)
    {
        return Axes.Select(axis => Of(context, $"axis.{axis.Name}", texts.Text("now.axis", "Only along {0}", axis.Name), axis.Binding, texts.Text("now.axis.short", "Along {0}", axis.Name)));
    }
}
