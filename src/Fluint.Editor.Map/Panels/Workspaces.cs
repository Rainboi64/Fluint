//
// Workspaces.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Panels;

/// <summary>Only the four views. Every panel has its place around them, for when somebody calls it.</summary>
public sealed class ViewsWorkspace(ILocalizationManager texts) : IPanelWorkspace
{
    public string Id => "views";

    public string Title => texts.Fetch("map.workspace.views", "Views");

    public int Order => -10;

    public PanelArrangement Arrangement => new(MapWorkspace.FourViews)
    {
        Closed = new Dictionary<string, PanelSpot>
        {
            [ObjectsPanel.PanelId] = new(PanelSide.Left, null, 0.165f),
            // Details and Chat share the right side, and whichever is alone has all of it.
            [DetailsPanel.PanelId] = new(PanelSide.Above, [MapWorkspace.ChatPanelId], 0.62f),
            [MapWorkspace.ChatPanelId] = new(PanelSide.Below, [DetailsPanel.PanelId], 0.38f),
            [FilesPanel.PanelId] = new(PanelSide.Below, MapWorkspace.Views, 0.26f),
            [MapWorkspace.ScriptPanelId] = MapWorkspace.BesideViews
        }
    };
}

/// <summary>Four views between the list of objects and the details, and the files of the project below, for building a level.</summary>
public sealed class MapWorkspace(ILocalizationManager texts) : IPanelWorkspace
{
    public string Id => "map";

    public string Title => texts.Fetch("map.workspace.map", "Views and panels");

    public int Order => 0;

    public PanelArrangement Arrangement
    {
        get
        {
            return new PanelArrangement(new PanelSplit(PanelDirection.Across, 0.8f,
                WithFiles(new PanelSplit(PanelDirection.Across, 0.206f, new PanelTabs([ObjectsPanel.PanelId]), FourViews)), new PanelSplit(PanelDirection.Down, 0.62f, new PanelTabs([DetailsPanel.PanelId]), new PanelTabs([ChatPanelId]))))
            {
                Closed = new Dictionary<string, PanelSpot> { [ScriptPanelId] = BesideViews }
            };
        }
    }

    // Of other modules. Where one is missing, its place is missing too.
    internal const string ChatPanelId = "chat", ScriptPanelId = "script";

    internal static IReadOnlyList<string> Views => [IdOf(1, LevelView.Top), IdOf(2, LevelView.Perspective), IdOf(3, LevelView.Front), IdOf(4, LevelView.Left)];

    internal static PanelSplit FourViews => new(PanelDirection.Down, 0.5f,
        new PanelSplit(PanelDirection.Across, 0.5f, View(1, LevelView.Top), View(2, LevelView.Perspective)),
        new PanelSplit(PanelDirection.Across, 0.5f, View(3, LevelView.Front), View(4, LevelView.Left)));

    /// <summary>A script needs more space than a list, and one still sees in the views what it does.</summary>
    internal static PanelSpot BesideViews => new(PanelSide.Left, Views, 0.56f);

    // Not below the details, which are long and need the height.
    internal static PanelSplit WithFiles(PanelArea above)
    {
        return new PanelSplit(PanelDirection.Down, 0.74f, above, new PanelTabs([FilesPanel.PanelId]));
    }

    // The same direction has the same number in all workspaces, so changing the workspace does not move the camera.
    internal static string IdOf(int number, LevelView direction)
    {
        return new PanelId(MapViews.Panel, number, LevelViews.NameOf(direction)).ToString();
    }

    internal static PanelTabs View(int number, LevelView direction)
    {
        return new PanelTabs([IdOf(number, direction)]);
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
            var behind = new PanelSpot(PanelSide.Tab, [MapWorkspace.IdOf(2, LevelView.Perspective)]);
            return new PanelArrangement(new PanelSplit(PanelDirection.Across, 0.78f, MapWorkspace.WithFiles(MapWorkspace.View(2, LevelView.Perspective)),
                new PanelSplit(PanelDirection.Down, 0.4f, new PanelTabs([ObjectsPanel.PanelId]), new PanelTabs([DetailsPanel.PanelId, MapWorkspace.ChatPanelId], DetailsPanel.PanelId))))
            {
                Closed = new Dictionary<string, PanelSpot>
                {
                    [MapWorkspace.IdOf(1, LevelView.Top)] = behind, [MapWorkspace.IdOf(3, LevelView.Front)] = behind, [MapWorkspace.IdOf(4, LevelView.Left)] = behind,
                    [MapWorkspace.ScriptPanelId] = MapWorkspace.BesideViews
                }
            };
        }
    }
}
