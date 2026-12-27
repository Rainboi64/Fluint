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
using Fluint.Layer.Input;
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
/// <remarks>
///     It only says where things are and which letter they have. What they do is in <see cref="FollowActions" /> and <see cref="MapActions" />, where the keys and menus
///     have it from.
/// </remarks>
public sealed class EditSlices(ILocalizationManager? texts = null) : IMapSlices
{
    internal const string Rooms = "create_room", Roof = "create_gable_roof", Door = "create_door", Opening = "create_window", CopyId = "copy", CutId = "cut";

    public IReadOnlyList<WheelSlice> Of(IMapContext context, MapWheelKind kind)
    {
        return context is not MapController map ? [] : [.. (kind switch
        {
            MapWheelKind.Elements => OfElements(map),
            MapWheelKind.Objects => OfObjects(map),
            MapWheelKind.Nothing => OfNothing(map),
            _ => []
        }).OfType<WheelSlice>()];
    }

    private IEnumerable<WheelSlice?> OfNothing(MapController map)
    {
        yield return Shape(map, "create_box", Text("block", "Block"), Key.B, WheelPlace.Up) is { } block ? block with { Action = MapKeys.ToolAction(BlockTool.ToolId) } : null;
        yield return Shape(map, Rooms, Text("room", "Room"), Key.R, WheelPlace.UpRight);
        // In this order, so that arch and stairs stay beside the room, where the hand knows them.
        yield return Shape(map, Door, Text("door", "Door"), Key.D) is { } door ? door with { Behind = Rooms, OtherWords = Text("door.words", "entrance") } : null;
        yield return Shape(map, "create_arch", Text("arch", "Arch"), Key.A) is { } arch ? arch with { Behind = Rooms } : null;
        yield return Shape(map, "create_stairs", Text("stairs", "Stairs"), Key.S) is { } stairs ? stairs with { Behind = Rooms } : null;
        yield return Shape(map, Opening, Text("window", "Window"), Key.W) is { } window ? window with { Behind = Rooms, OtherWords = Text("window.words", "glass pane") } : null;
        yield return Shape(map, Roof, Text("roof", "Roof"), Key.O) is { } roof ? roof with { Behind = Rooms, OtherWords = Text("roof.words", "gable house") } : null;
        yield return Shape(map, "create_cylinder", Text("cylinder", "Cylinder"), Key.C, WheelPlace.Right);
        yield return map.Tools.FirstOrDefault(tool => tool.Id == BrushTool.ToolId) is not { } brush ? null
            : new WheelSlice(BrushTool.ToolId, Text("brush", "Brush"), Key.P, () => map.Choose(brush)) { Place = WheelPlace.Down, Action = MapKeys.ToolAction(BrushTool.ToolId) };
        yield return map.FormOf(LevelLighting.LampClass) == null ? null
            : new WheelSlice(LevelLighting.LampClass, Text("light", "Light"), Key.I, () => map.Actions.AddEntity(LevelLighting.LampClass)) { Place = WheelPlace.DownLeft, OtherWords = Text("light.words", "lamp sun bulb") };
        yield return new WheelSlice("walk", map.Walk.IsOnNow ? Text("walk.end", "Stop walking") : Text("walk", "Walk"), Key.W, map.Walk.Toggle) { Place = WheelPlace.UpLeft, Action = MapKeys.Walk };
    }

    private IEnumerable<WheelSlice?> OfObjects(MapController map)
    {
        foreach (var slice in Follows(map))
        {
            yield return slice;
        }

        yield return new WheelSlice(CopyId, Text("duplicate", "Duplicate"), Key.D, map.Actions.Duplicate) { Place = WheelPlace.DownRight, Action = MapKeys.Duplicate, OtherWords = Text("duplicate.words", "copy clone") };
        if (map.Tools.OfType<RepeatTool>().FirstOrDefault(tool => tool.Id == RepeatTool.ToolId) is { } repeat)
        {
            yield return new WheelSlice("mirror", Text("mirror", "Mirror"), Key.M, () => repeat.Begin(map, RepeatKind.Mirror)) { Behind = CopyId, OtherWords = Text("mirror.words", "flip reflect") };
            yield return new WheelSlice(RepeatTool.ToolId, Text("repeat", "Repeat"), Key.R, () => map.Choose(repeat)) { Behind = CopyId, Action = MapKeys.ToolAction(RepeatTool.ToolId) };
        }

        yield return new WheelSlice("group", Text("group", "Group"), Key.G, map.Actions.Group)
        {
            Behind = CopyId, Action = MapKeys.Group, Problem = map.Session.Selection.Objects.Length > 1 ? null : Text("group.one", "One thing alone is no group. Select more with Shift.")
        };

        var blocks = HasBlocks(map) ? null : Text("only_blocks", "Only blocks have that.");
        foreach (var slice in Material(map, blocks))
        {
            yield return slice;
        }

        yield return new WheelSlice(CutId, Text("cut", "Cut"), Key.C, map.Actions.Cut) { Place = WheelPlace.DownLeft, Problem = blocks, OtherWords = Text("cut.words", "hole carve") };
        yield return map.Session.Selection.Objects is [var one] && map.Scene.Find(one) is { Kind: LevelObjectKind.Solid } ? Round(map) with { Place = WheelPlace.Left } : Round(map) with { Behind = CutId };
        // With one block alone it asks for the other one.
        yield return map.Tools.Any(tool => tool.Id == CombineTool.ToolId)
            ? new WheelSlice(CombineTool.ToolId, Text("combine", "Combine"), Key.J, () => map.Actions.Combine()) { Behind = CutId, Action = MapKeys.Combine } : null;
        yield return new WheelSlice("edit", Text("edit", "Edit"), Key.E, map.Edit.Enter) { Place = WheelPlace.UpLeft, Action = MapKeys.EditMode, Problem = map.Edit.WhyNotEnter() };
    }

    private IEnumerable<WheelSlice?> OfElements(MapController map)
    {
        foreach (var slice in Follows(map))
        {
            yield return slice;
        }

        if (map.Edit.Kind != ElementKind.Faces)
        {
            yield return map.Edit.Kind == ElementKind.Edges ? Round(map) with { Place = WheelPlace.DownLeft } : null;
            yield break;
        }

        yield return Follow(map, MapKeys.Extrude, Key.E) with { Place = WheelPlace.DownRight };
        foreach (var slice in Material(map, map.Edit.WhyNot("set_material")))
        {
            yield return slice;
        }

        yield return new WheelSlice("fit_image", Text("fit_image", "Fit image"), Key.F, map.Actions.FitImage) { Place = WheelPlace.DownLeft, Problem = map.Edit.WhyNot(MapActions.FitsImages) };
        yield return Follow(map, MapKeys.Inset, Key.I) with { Place = WheelPlace.Left };
        // Only in the wall of a hole.
        yield return map.Tools.OfType<RepeatHolesTool>().FirstOrDefault() is { } holes && RepeatHolesTool.HoleOf(map) != null
            ? new WheelSlice(RepeatHolesTool.HolesId, Text("repeat_hole", "Repeat hole"), Key.H, () => map.Choose(holes)) { Behind = MapKeys.Inset, Action = MapKeys.ToolAction(RepeatHolesTool.HolesId) } : null;
        yield return new WheelSlice("delete", Text("delete", "Delete"), Key.X, map.Actions.Delete)
        {
            Place = WheelPlace.UpLeft, Action = MapKeys.Delete, Problem = map.Edit.WhyNot(MapActions.DeletesFaces)
        };
    }

    private IEnumerable<WheelSlice> Follows(MapController map)
    {
        yield return Follow(map, MapKeys.Move, Key.G) with { Place = WheelPlace.Up };
        yield return Follow(map, MapKeys.Rotate, Key.R) with { Place = WheelPlace.UpRight };
        yield return Follow(map, MapKeys.Scale, Key.S) with { Place = WheelPlace.Right };
    }

    // The menu says what becomes round. Here there is only room for the word.
    private WheelSlice Round(MapController map)
    {
        return Follow(map, MapKeys.Round, Key.O) with { Title = Text("round", "Round edges") };
    }

    private static WheelSlice Follow(MapController map, string key, Key letter)
    {
        var follow = map.Follows.All.First(follow => follow.Key == key);
        return new WheelSlice(key, follow.Title, letter, follow.Begin) { Action = key, Problem = follow.WhyNot(), OtherWords = follow.OtherWords };
    }

    // Nothing in its place when no loaded module makes the shape.
    private static WheelSlice? Shape(MapController map, string operation, string title, Key letter, WheelPlace? place = null)
    {
        return map.Operations.All(known => known.Name != operation) ? null
            : new WheelSlice(operation, title, letter, () => map.Actions.Draw(operation)) { Place = place };
    }

    private IEnumerable<WheelSlice> Material(MapController map, string? problem)
    {
        return map.MaterialMenu.Slices(WheelPlace.Down, map.Actions.SetMaterial, _ => false, problem);
    }

    // Also in a group. What is in a copy belongs to its prefab.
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
