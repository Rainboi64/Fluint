//
// EditSlices.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Map.Scene;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Lights;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map;

/// <summary>
///     What the editor itself has on the wheel: something new when nothing is selected, and otherwise the edits for whole objects, or for the
///     corners, edges or faces of the block that is edited.
/// </summary>
/// <remarks>It only says where things are. What they do is in <see cref="FollowActions" /> and <see cref="MapActions" />, where the keys and menus have it from.</remarks>
public sealed class EditSlices(ILocalizationManager? texts = null) : IMapSlices
{
    /// <summary>The id of the tool that puts dimensions into the level.</summary>
    private const string Measuring = "measure";

    public IReadOnlyList<WheelSlice> Of(IMapContext context)
    {
        return context is not MapController map ? []
            : [.. (map.Edit.IsOn ? OfElements(map) : map.Actions.HasSelection ? OfObjects(map) : OfNothing(map)).OfType<WheelSlice>()];
    }

    private IEnumerable<WheelSlice?> OfNothing(MapController map)
    {
        yield return Shape(map, "create_box", WheelPlace.Up, Text("block", "Block"));
        yield return Shape(map, "create_room", WheelPlace.UpRight, Text("room", "Room"));
        yield return Shape(map, "create_cylinder", WheelPlace.Right, Text("cylinder", "Cylinder"));
        yield return Shape(map, "create_stairs", WheelPlace.DownRight, Text("stairs", "Stairs"));
        yield return map.Tools.FirstOrDefault(tool => tool.Id == BrushTool.ToolId) is not { } brush ? null
            : Slice(BrushTool.ToolId, WheelPlace.Down, Text("brush", "Brush"), () => map.Choose(brush), map.WhyNotWork());
        yield return map.FormOf(LevelLighting.LampClass) == null ? null
            : Slice(LevelLighting.LampClass, WheelPlace.DownLeft, Text("light", "Light"), () => map.Actions.AddEntity(LevelLighting.LampClass), map.WhyNotWork());
        // Measuring has its place there when its module is loaded. The block tool has the arch as well.
        yield return map.Tools.Any(tool => tool.Id == Measuring) ? null : Shape(map, "create_arch", WheelPlace.Left, Text("arch", "Arch"));
        yield return Slice("walk", WheelPlace.UpLeft, map.Walk.IsOnNow ? Text("walk.end", "Stop walking") : Text("walk", "Walk"), map.Walk.Toggle);
    }

    private IEnumerable<WheelSlice?> OfObjects(MapController map)
    {
        foreach (var slice in Follows(map))
        {
            yield return slice;
        }

        yield return Slice("copy", WheelPlace.DownRight, Text("copy", "Copy"), map.Actions.Duplicate);
        var blocks = HasBlocks(map) ? null : Text("only_blocks", "Only blocks have that.");
        yield return Material(map, blocks);
        // One block is cut by drawing on it, several by each other.
        yield return map.Actions.CanCombine
            ? Slice("combine", WheelPlace.DownLeft, Text("combine", "Combine"), () => map.Actions.Combine(), map.WhyNotWork())
            : Slice("cut", WheelPlace.DownLeft, Text("cut", "Cut"), map.Actions.Cut, map.WhyNotWork() ?? blocks);
        // One thing alone is no group, so that place is free then.
        yield return map.Session.Selection.Objects.Length == 1 && map.Tools.OfType<RepeatTool>().FirstOrDefault() is { } repeat
            ? Slice(RepeatTool.ToolId, WheelPlace.Left, Text("repeat", "Repeat"), () => map.Choose(repeat), map.WhyNotWork())
            : Slice("group", WheelPlace.Left, Text("group", "Group"), map.Actions.Group);
        yield return Slice("edit", WheelPlace.UpLeft, Text("edit", "Edit"), map.Edit.Enter, map.Edit.WhyNotEnter());
    }

    private IEnumerable<WheelSlice?> OfElements(MapController map)
    {
        foreach (var slice in Follows(map))
        {
            yield return slice;
        }

        if (map.Edit.Kind != ElementKind.Faces)
        {
            if (map.Edit.Kind == ElementKind.Edges)
            {
                yield return Follow(map, MapKeys.Round, WheelPlace.DownLeft, Text("round", "Round"));
            }

            yield break;
        }

        yield return Follow(map, MapKeys.Extrude, WheelPlace.DownRight, Text("extrude", "Pull out"));
        yield return Material(map, map.Edit.WhyNot("set_material"));
        yield return Slice("fit_image", WheelPlace.DownLeft, Text("fit_image", "Fit image"), map.Actions.FitImage, map.Edit.WhyNot(MapActions.FitsImages));
        // In the wall of a hole there is little to inset, and its place is what "Repeat" has for objects.
        yield return map.Tools.OfType<RepeatHolesTool>().FirstOrDefault() is { } holes && RepeatHolesTool.HoleOf(map) != null
            ? Slice(RepeatHolesTool.HolesId, WheelPlace.Left, Text("repeat_hole", "Repeat hole"), () => map.Choose(holes), map.WhyNotWork())
            : Follow(map, MapKeys.Inset, WheelPlace.Left, Text("inset", "Inset"));
        yield return Slice("delete", WheelPlace.UpLeft, Text("delete", "Delete"), map.Actions.Delete, map.WhyNotWork() ?? map.Edit.WhyNot(MapActions.DeletesFaces));
    }

    private IEnumerable<WheelSlice> Follows(MapController map)
    {
        yield return Follow(map, MapKeys.Move, WheelPlace.Up, Text("move", "Move"));
        yield return Follow(map, MapKeys.Rotate, WheelPlace.UpRight, Text("turn", "Turn"));
        yield return Follow(map, MapKeys.Scale, WheelPlace.Right, Text("resize", "Resize"));
    }

    private static WheelSlice Follow(MapController map, string key, WheelPlace place, string title)
    {
        var follow = map.Follows.All.First(follow => follow.Key == key);
        return Slice(key, place, title, follow.Begin, follow.WhyNot());
    }

    // Nothing in its place when no loaded module makes the shape.
    private static WheelSlice? Shape(MapController map, string operation, WheelPlace place, string title)
    {
        return map.Operations.All(known => known.Name != operation) ? null : Slice(operation, place, title, () => map.Actions.Draw(operation), map.WhyNotWork());
    }

    private WheelSlice Material(MapController map, string? problem)
    {
        return Slice("material", WheelPlace.Down, Text("material", "Material"), map.MaterialMenu.Open, problem);
    }

    private static WheelSlice Slice(string id, WheelPlace place, string title, Action run, string? problem = null)
    {
        return new WheelSlice(id, place, title, run) { Problem = problem };
    }

    // Also in a group. What is in a copy belongs to its prefab, and what has grown to its script.
    private static bool HasBlocks(MapController map)
    {
        var ids = map.Session.Selection.Objects.ToHashSet();
        return map.Scene.Objects.Any(item => item.Kind == LevelObjectKind.Solid && map.Scene.IsIn(item, ids));
    }

    private string Text(string name, string english)
    {
        return texts.Text($"wheel.{name}", english);
    }
}
