//
// MapViews.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.UI.Panels;

namespace Fluint.Layer.Levels.Map;

/// <summary>How the views of the map editor and the layout of the panels belong together: a view is a copy of one panel, and its number is the id of the view.</summary>
/// <remarks>The direction, the look and the section are the state of the copy, so whoever wants to change them does it with <see cref="IPanelLayout.Change" /> or <see cref="IPanelLayout.Show" />.</remarks>
public static class MapViews
{
    /// <summary>The panel that every view is a copy of.</summary>
    public const string Panel = "map.view";

    /// <summary>The four that Fluint starts with.</summary>
    public static Dictionary<string, MapViewInfo> Usual()
    {
        return new Dictionary<string, MapViewInfo>
        {
            ["1"] = new(LevelView.Top), ["2"] = new(LevelView.Perspective), ["3"] = new(LevelView.Front), ["4"] = new(LevelView.Left)
        };
    }

    /// <summary>The panel in which a view is.</summary>
    public static string PanelOf(string view)
    {
        return new PanelId(Panel, int.Parse(view, CultureInfo.InvariantCulture)).Copy;
    }

    /// <summary>The panel of any view with a direction, for <see cref="IPanelLayout" />.</summary>
    public static string PanelOf(LevelView direction)
    {
        return new PanelId(Panel, 0, LevelViews.NameOf(direction)).ToString();
    }

    /// <summary>The view that is in a panel, or null when that shows something else.</summary>
    public static string? ViewIn(string? panel)
    {
        return panel != null && PanelId.Parse(panel) is { Panel: Panel } id ? id.Number.ToString(CultureInfo.InvariantCulture) : null;
    }

    /// <summary>A view as the state of its panel.</summary>
    public static JsonElement StateOf(MapViewInfo view)
    {
        var state = new Dictionary<string, string> { ["direction"] = LevelViews.NameOf(view.Direction) };
        if (view.Look != null)
        {
            state["look"] = view.Look;
        }

        if (view.Section is { } section)
        {
            state["section"] = section.ToString();
        }

        if (view.ShowsHidden)
        {
            state["hidden_lines"] = "shown";
        }

        if (view.Quality != PictureQuality.Automatic)
        {
            state["quality"] = view.Quality.ToString().ToLowerInvariant();
        }

        if (view.Exposure is { } exposure)
        {
            state["exposure"] = exposure.ToString(CultureInfo.InvariantCulture);
        }

        return JsonSerializer.SerializeToElement(state);
    }

    /// <summary>A view from the state of its panel. Without one that makes sense it is the 3D view.</summary>
    public static MapViewInfo From(JsonElement? state)
    {
        return new MapViewInfo(LevelViews.TryParse(Read("direction"), out var direction) ? direction : LevelView.Perspective, Read("look"),
            ViewSection.TryParse(Read("section"), out var section) ? section : null, Read("hidden_lines") == "shown",
            Enum.TryParse<PictureQuality>(Read("quality"), true, out var quality) && Enum.IsDefined(quality) ? quality : PictureQuality.Automatic,
            float.TryParse(Read("exposure"), CultureInfo.InvariantCulture, out var exposure) && float.IsFinite(exposure) ? Math.Clamp(exposure, -10, 10) : null);

        string? Read(string name)
        {
            return state is { ValueKind: JsonValueKind.Object } all && all.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        }
    }
}
