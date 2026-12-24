//
// Workspaces.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Panels;

/// <summary>Four views between the list of objects and the details, and the files of the project below, for building a level.</summary>
public sealed class MapWorkspace(ILocalizationManager texts) : IPanelWorkspace
{
    public string Id => "map";

    public string Title => texts.Fetch("map.workspace.map", "Map");

    public int Order => 0;

    public PanelArrangement Arrangement
    {
        get
        {
            var above = new PanelSplit(PanelDirection.Across, 0.5f, View(LevelView.Top), View(LevelView.Perspective));
            var below = new PanelSplit(PanelDirection.Across, 0.5f, View(LevelView.Front), View(LevelView.Side));
            var views = new PanelSplit(PanelDirection.Down, 0.5f, above, below);
            return new PanelArrangement(new PanelSplit(PanelDirection.Across, 0.8f,
                WithFiles(new PanelSplit(PanelDirection.Across, 0.206f, new PanelTabs([ObjectsPanel.PanelId]), views)), new PanelTabs([DetailsPanel.PanelId, ChatPanelId], DetailsPanel.PanelId)));
        }
    }

    // Of another module. Where that is missing, the tab is missing too.
    internal const string ChatPanelId = "chat";

    // Not below the details, which are long and need the height.
    internal static PanelSplit WithFiles(PanelArea above)
    {
        return new PanelSplit(PanelDirection.Down, 0.74f, above, new PanelTabs([FilesPanel.PanelId]));
    }

    internal static PanelTabs View(LevelView kind)
    {
        return new PanelTabs([ViewPanel.IdOf(kind)]);
    }
}

/// <summary>One large 3D view, for working on a single thing.</summary>
public sealed class ModellingWorkspace(ILocalizationManager texts) : IPanelWorkspace
{
    public string Id => "modelling";

    public string Title => texts.Fetch("map.workspace.modelling", "Modelling");

    public int Order => 10;

    public PanelArrangement Arrangement
    {
        get
        {
            var behind = new PanelSpot(PanelSide.Tab, [ViewPanel.IdOf(LevelView.Perspective)]);
            return new PanelArrangement(new PanelSplit(PanelDirection.Across, 0.78f, MapWorkspace.WithFiles(MapWorkspace.View(LevelView.Perspective)),
                new PanelSplit(PanelDirection.Down, 0.4f, new PanelTabs([ObjectsPanel.PanelId]), new PanelTabs([DetailsPanel.PanelId, MapWorkspace.ChatPanelId], DetailsPanel.PanelId))))
            {
                Closed = new System.Collections.Generic.Dictionary<string, PanelSpot>
                {
                    [ViewPanel.IdOf(LevelView.Top)] = behind, [ViewPanel.IdOf(LevelView.Front)] = behind, [ViewPanel.IdOf(LevelView.Side)] = behind
                }
            };
        }
    }
}
