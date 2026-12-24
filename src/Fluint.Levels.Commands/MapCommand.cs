//
// MapCommand.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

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

    /// <summary>A view with the size it has on the screen, or a usual one while it is not shown.</summary>
    protected MapView ViewOf(LevelView kind)
    {
        return MapView.Of(Person, kind, Map.Panes.TryGetValue(kind, out var pane) ? pane.Size : new Vector2(800, 600));
    }
}

[Command("map", "Shows what the person at the screen sees in the map editor: which views, their cameras, the tool, the grid, the selection, the group they are inside of and " +
                "the block that is being drawn. Your own selection and undo are separate.", Access = CommandAccess.Read)]
public sealed class MapStatus(LevelWorkspace? workspace = null) : MapCommand<NoArguments>(workspace)
{
    protected override CommandResult Execute(NoArguments arguments)
    {
        var (map, person) = (Map, Person);
        var selected = person.SelectedObjects().Select(Level.NameOf).ToList();
        var inside = person.PathInside().Select(Level.NameOf).ToList();
        var views = map.Panes.Select(pane => new
        {
            View = pane.Key,
            pane.Value.Position,
            pane.Value.Size,
            Camera = ViewOf(pane.Key).Camera,
            Look = map.LookOf(pane.Key)
        }).ToList();
        var pending = map.PendingBlock is { } block ? $", drawing a {map.Shape[(map.Shape.IndexOf('_') + 1)..]} of {block.Size}" : "";
        var isEditing = person.Selection.Editing != null;
        var tool = isEditing ? map.ElementTool : map.Tool;
        var edit = isEditing ? $" In Edit mode with {MapEdit.Count(person.Selection)} picked." : "";
        return Answer(new
            {
                Person = map.User,
                map.Maximised,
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
            $"views: {(views.Count == 0 ? "none" : string.Join(", ", views.Select(view => $"{view.View} ({view.Look})")))}, selected: {(selected.Count == 0 ? "nothing" : string.Join(", ", selected))}.{(inside.Count == 0 ? "" : $" Inside of {string.Join(" > ", inside)}.")}{edit} " +
            $"The editor needs {map.FrameTime:0.0} ms per frame.");
    }
}
