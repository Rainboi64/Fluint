//
// MapCommand.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI.Panels;

namespace Fluint.Levels.Commands;

/// <summary>What the commands for the map editor on the screen share. They write into <see cref="MapState" />, which the editor reads on every frame.</summary>
public abstract class MapCommand<TArguments>(LevelWorkspace? workspace) : LevelCommand<TArguments>(workspace) where TArguments : class
{
    protected MapState Map => Workspace.Map.IsOpen
        ? Workspace.Map
        : throw new LevelEditException("no_map_editor", "No map editor is on the screen.",
            "Start Fluint with its window, showing the map editor. The other level commands work without it.");

    /// <summary>The session of the person at the screen, whose cameras and selection the editor shows.</summary>
    protected LevelSession Person => Map.SessionIn(Level);

    /// <summary>What parameters that name a view say about it.</summary>
    protected const string ViewHelp = "The number of a view, as the command map lists them, or a direction: top, bottom, front, back, left, right or 3d. " +
                                      "Of several views with this direction it is the one that was used last.";

    /// <summary>The view that a parameter names.</summary>
    protected string FindView(string name)
    {
        return Map.FindView(name) ?? throw new LevelEditException("no_view", LevelViews.TryParse(name, out var direction)
                ? $"No view of the {LevelViews.NameOf(direction)} is open."
                : $"There is no view \"{name}\".",
            $"Open are {string.Join(", ", Map.Views.Select(view => $"{view.Key} ({LevelViews.NameOf(view.Value.Direction)})"))}. panel-show changes what a view shows, and panel-split adds one.");
    }

    /// <summary>A view with the size it has on the screen, or a usual one while it is not shown.</summary>
    protected MapView ViewOf(string id)
    {
        return MapView.Of(Person, id, Map.DirectionOf(id), Map.Panes.TryGetValue(id, out var pane) ? pane.Size : new Vector2(800, 600), Map.Views.GetValueOrDefault(id)?.Section);
    }
}

/// <summary>A command that changes something about a view, as the person does it: in the layout of the panels, which keeps it and can undo it.</summary>
public abstract class MapViewCommand<TArguments>(LevelWorkspace? workspace, IPanelLayout? layout) : MapCommand<TArguments>(workspace) where TArguments : class
{
    /// <returns>The view that was meant: the wanted one, or else the one that the mouse was in last.</returns>
    protected string Change(string? view, Func<MapViewInfo, MapViewInfo> change)
    {
        var id = view == null ? Map.ActiveView : FindView(view);
        if (Map.Views.GetValueOrDefault(id) is { } before && change(before) is var now && now != before)
        {
            layout?.Change(MapViews.PanelOf(id), MapViews.StateOf(now), Context.Caller.Name);
            Map.Views[id] = now;
        }

        return id;
    }
}

[Command("map", "Shows what the person at the screen sees in the map editor: all views with their number, direction, camera and place, the tool, the grid, the selection, the group they are inside of and " +
                "the block that is being drawn. Your own selection and undo are separate.", Access = CommandAccess.Read)]
public sealed class MapStatus(LevelWorkspace? workspace = null, IPanelLayout? layout = null) : MapCommand<NoArguments>(workspace)
{
    protected override CommandResult Execute(NoArguments arguments)
    {
        var (map, person) = (Map, Person);
        var selected = person.SelectedObjects().Select(Level.NameOf).ToList();
        var inside = person.PathInside().Select(Level.NameOf).ToList();
        // One that is behind another tab has no place on the screen now.
        var views = map.Views.Select(view => (view.Key, view.Value, Camera: ViewOf(view.Key).Camera, IsShown: map.Panes.TryGetValue(view.Key, out var pane), Pane: pane)).Select(view => new
        {
            View = view.Key,
            Panel = MapViews.PanelOf(view.Key),
            Direction = LevelViews.NameOf(view.Value.Direction),
            Look = map.LookOf(view.Key),
            Cut = view.Value.Section is { } section ? MapCut.Described(section) : null,
            view.Value.ShowsHidden,
            Walk = map.Walks.TryGetValue(view.Key, out var walk) ? walk : (MapWalk?)null,
            view.IsShown,
            Position = view.IsShown ? view.Pane.Position : (Vector2?)null,
            Size = view.IsShown ? view.Pane.Size : (Vector2?)null,
            Camera = new { view.Camera.Position, view.Camera.Target, view.Camera.Zoom }
        }).ToList();
        var pending = map.PendingBlock is { } block ? $", drawing a {map.Shape[(map.Shape.IndexOf('_') + 1)..]} of {block.Size}" : "";
        var isEditing = person.Selection.Editing != null;
        var tool = isEditing ? map.ElementTool : map.Tool;
        var edit = isEditing ? $" In Edit mode with {MapEdit.Count(person.Selection)} picked." : "";
        return Answer(new
            {
                Person = map.User,
                layout?.Alone,
                map.ActiveView,
                Tool = tool,
                EditMode = MapEdit.Describe(Level, person.Selection),
                map.Gizmo,
                map.Shape,
                map.PendingBlock,
                person.Grid,
                Selected = selected,
                Inside = inside,
                Views = views,
                map.FrameTime
            },
            $"{map.User} uses the {tool} tool{pending}, grid {person.Grid.Size} m, " +
            $"views: {(views.Count == 0 ? "none" : string.Join(", ", views.Select(view => $"{view.View} {view.Direction} ({view.Look}{(view.Cut == null ? "" : $", cut at {view.Cut}")}){(view.IsShown ? "" : " (not shown)")}")))}, selected: {(selected.Count == 0 ? "nothing" : string.Join(", ", selected))}.{(inside.Count == 0 ? "" : $" Inside of {string.Join(" > ", inside)}.")}{edit} " +
            $"The editor needs {map.FrameTime:0.0} ms per frame.");
    }
}
