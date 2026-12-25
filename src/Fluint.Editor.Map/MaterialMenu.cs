//
// MaterialMenu.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Localization;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map;

/// <summary>Chooses a material for what is selected, or for the picked faces, in a menu at the mouse. The panel Details does the same with a field.</summary>
public sealed class MaterialMenu(MapController map, ILocalizationManager? texts)
{
    // The view in which it opens when that is drawn the next time.
    private string? _opens;

    /// <summary>What there is to choose from: the materials with a file, those that something in the level has, and none.</summary>
    internal static List<string> NamesIn(MapController map)
    {
        return map.Scene.Objects.Where(item => item.Class == null).SelectMany(item => item.Materials)
            .Concat(map.Materials?.All.Select(material => material.Name) ?? []).Append("").Distinct().Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Opens it in the view that was used last.</summary>
    public void Open()
    {
        _opens = map.State.ActiveView;
    }

    internal void Show(IPanelUi ui, string view)
    {
        if (CommandContext.Current != null)
        {
            return; // An agent has the field in Details. Here it would read all materials with every view.
        }

        var opens = _opens == view;
        _opens = opens ? null : _opens;
        if (ui.Menu("materials", opens, Items, texts.Text("material.search", "Find a material")) is { } chosen)
        {
            map.Actions.SetMaterial(chosen);
        }
    }

    private IReadOnlyList<PanelMenuItem> Items()
    {
        return [.. NamesIn(map).Select(name => new PanelMenuItem(name, name.Length > 0 ? name : texts.Text("details.none", "None")))];
    }
}
