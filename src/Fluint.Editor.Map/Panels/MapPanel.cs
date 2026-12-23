//
// MapPanel.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Localization;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Panels;

/// <summary>A panel about the level in the map editor. Without a map editor on the screen it only says so.</summary>
/// <remarks>A panel draws only with its contract, never around it: what <see cref="IPanelUi" /> lacks is added there, so that agents and other modules get it too.</remarks>
public abstract class MapPanel : IEditorPanel
{
    private readonly InstancedView<IReadOnlyList<MapEditorScreen>> _screens;
    private readonly ILocalizationManager _texts;

    protected MapPanel(ModulePacket packet, ILocalizationManager texts)
    {
        _screens = packet.ViewInstances<IReadOnlyList<MapEditorScreen>>(modules => [.. modules.OfType<MapEditorScreen>()]);
        _texts = texts;
    }

    public abstract string Id
    {
        get;
    }

    public abstract string Title
    {
        get;
    }

    public virtual bool IsView => false;

    public void Draw(IPanelUi ui)
    {
        if (_screens.Value.Select(screen => screen.Map).FirstOrDefault(window => window != null) is { } window)
        {
            Draw(ui, window);
        }
        else
        {
            ui.Text(Text("closed", "The map editor is not open."), ThemeColor.Muted);
        }
    }

    internal abstract void Draw(IPanelUi ui, Ui.MapWindow window);

    /// <param name="name">Without the <c>map.</c> in front.</param>
    /// <param name="english">What it says in English.</param>
    /// <param name="values">What stands for {0}, {1} and so on.</param>
    protected string Text(string name, string english, params ReadOnlySpan<object> values)
    {
        // Not string.Format: a mistake in a translation must not end the panel.
        var text = _texts.Fetch($"map.{name}", english);
        for (var i = 0; i < values.Length; i++)
        {
            text = text.Replace($"{{{i}}}", values[i].ToString());
        }

        return text;
    }
}
