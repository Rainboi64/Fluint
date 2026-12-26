//
// ActionList.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Map.Start;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Ui;

/// <summary>What the editor can do now, with the keys that do it at this moment: everything in the menus, and what has a key but no line in a menu.</summary>
/// <remarks>Together with the wheel this is <see cref="IPanelHost.ActionsOf" />, which the search and everybody else ask who wants to show keys.</remarks>
internal sealed class ActionList(MapController map, MainMenu menus, Func<StartScreen> start, ILocalizationManager? texts)
{
    // These work whichever panel has the keyboard, and those for the panels too.
    private static readonly HashSet<string> OfWindow = [MapKeys.Commander, MapKeys.Wheel, MapKeys.KeyMap, MapKeys.OnlyViews, MapKeys.NextWorkspace];

    private const string OfPanels = "map.panel.";

    private static readonly HashSet<string> OfFiles =
        [MapKeys.New, MapKeys.Open, MapKeys.Save, MapKeys.SaveAs, MapKeys.Export, MapKeys.NewPrefab, MapKeys.Back, MapKeys.MakePrefab, MapKeys.SaveAsPrefab];

    private static readonly HashSet<string> OfWalking = [MapKeys.FlyForward, MapKeys.FlyBack, MapKeys.FlyLeft, MapKeys.FlyRight, MapKeys.WalkUp, MapKeys.WalkDown];

    // What is about the selection, or about the picked elements in Edit mode.
    private static readonly HashSet<string> OfSelection =
    [
        MapKeys.Cut, MapKeys.Copy, MapKeys.Duplicate, MapKeys.Delete, MapKeys.Group, MapKeys.Ungroup, MapKeys.Hide, MapKeys.MakePrefab, MapKeys.OpenPrefab, MapKeys.DetachCopy, MapKeys.MakePlain,
        MapKeys.EditMode, MapKeys.Corners, MapKeys.Edges, MapKeys.Faces, MapKeys.Frame, MapKeys.Move, MapKeys.Rotate, MapKeys.Scale, MapKeys.Extrude, MapKeys.Inset, MapKeys.Round
    ];

    /// <param name="isTaken">Whether a panel has the keyboard for itself, such as one with boxes and wires.</param>
    public IReadOnlyList<PanelAction> Now(bool isTaken)
    {
        if (start().IsOpen)
        {
            // Nothing else has a key behind it.
            return [.. Starting(), .. menus.All.SelectMany(menu => menu.Entries().Select(entry => Of(entry, menu.Title))).Concat(Groups())
                .Select(action => action.Binding is MapKeys.New or MapKeys.Open or MapKeys.Commander or MapKeys.KeyMap ? action : action with { Keys = [] })];
        }

        var (own, isAll) = isTaken ? ([], true) : map.OwnActions();
        var ownKeys = own.SelectMany(action => action.Keys).Select(KeyMapContent.PlaceOf).ToHashSet();
        // What waits for a click with no button held leaves the window its keys, and the view can be moved.
        var isWaiting = map.Transform.IsRunning ? map.Transform.LeavesView : !map.IsDragging || map.IsToolWaiting;
        var all = menus.All.SelectMany(menu => menu.Entries().Select(entry => Of(entry, menu.Title))).Concat(Groups()).Select(Working);
        // What is in no menu is not worth a line when nothing leads to it.
        return [.. own, .. all, .. Others().Select(action => (Before: action, Now: Working(action))).Where(one => one.Now.Keys.Count > 0 || one.Before.Keys.Count == 0).Select(one => one.Now)];

        PanelAction Working(PanelAction action)
        {
            return action.Keys.Count == 0 ? action : action with { Keys = Works(action.Binding ?? "") ? [.. action.Keys.Where(stroke => !ownKeys.Contains(KeyMapContent.PlaceOf(stroke)))] : [] };
        }

        bool Works(string binding)
        {
            return OfWindow.Contains(binding) || binding.StartsWith(OfPanels, StringComparison.Ordinal) ? isTaken || isWaiting
                : OfFiles.Contains(binding) ? !map.IsDragging
                : OfWalking.Contains(binding) ? !isTaken && isWaiting
                : !isAll;
        }
    }

    private PanelAction Of(MapMenuEntry entry, string menu)
    {
        var item = entry.Item;
        // Three dots say in a menu that a question follows. Here nobody would type them.
        return Of(item.Id, item.Label.TrimEnd('.'), entry.Action, entry.Run) with
        {
            Place = entry.Submenu ?? menu, OtherWords = entry.OtherWords, Icon = map.Tools.FirstOrDefault(tool => MainMenu.Tool + tool.Id == item.Id)?.Icon, Problem = item.IsEnabled ? null : texts.Text("find.not_now", "Not possible now")
        };
    }

    private PanelAction Of(string id, string title, string binding, Action? run = null)
    {
        return new PanelAction(id, title, run)
        {
            Binding = binding.Length == 0 ? null : binding, Keys = map.Keys.WorkingOf(binding), Short = ShortOf(binding), IsForNow = OfSelection.Contains(binding) && (map.Actions.HasSelection || map.Edit.IsOn)
        };
    }

    // One key for several tools: the one that was used last.
    private IEnumerable<PanelAction> Groups()
    {
        return map.Tools.Select(tool => tool.Group).OfType<ToolGroup>().DistinctBy(group => group.Id)
            .Select(group => Of($"tools.{group.Id}", Text("group", "{0}: {1} again", group.Title, map.Actions.LastOf(group).Title), MapKeys.GroupAction(group.Id), () => map.Choose(map.Actions.LastOf(group))) with { Short = map.Actions.LastOf(group).Title });
    }

    private IEnumerable<PanelAction> Others()
    {
        var isSelected = map.Actions.HasSelection || map.Edit.IsOn;
        yield return Of("wheel", Text("wheel", "What fits now, on a wheel"), MapKeys.Wheel);
        yield return map.Walk.IsOnNow ? Of("escape", Text("escape.walk", "Stop walking"), MapKeys.Cancel, map.Walk.Leave) with { IsForNow = true }
            : IsToolInHand ? Of("escape", Text("escape.tool", "Put the tool away"), MapKeys.Cancel, map.PutAway) with { IsForNow = true }
            : Of("escape", map.Edit.IsOn ? Text("escape.edit", "Leave Edit mode") : Text("escape", "Select nothing"), MapKeys.SelectNothing, map.Actions.SelectNothing) with { IsForNow = map.Edit.IsOn };
        if (map.Section != null)
        {
            yield return Of("section.along", Text("section_face", "Cut open along the face under the mouse"), MapKeys.SectionFace, () => map.Section?.AlongFace(map.State.ActiveView));
        }

        if (map.IsToolWaiting)
        {
            yield return Of("done", Text("done", "Done"), MapKeys.Build) with { IsForNow = true };
        }

        if (map.Actions.SelectedRepeat != null)
        {
            yield return Of("counts", Text("counts", "How many: scrolling and digits say it"), MapKeys.Counts, map.Actions.CountRepeat) with { IsForNow = true };
        }

        foreach (var (binding, direction) in map.Actions.Arrows())
        {
            yield return Of($"nudge.{binding[(binding.LastIndexOf('.') + 1)..]}", binding switch
            {
                MapKeys.NudgeLeft => Text("nudge.left", "One step to the left"),
                MapKeys.NudgeRight => Text("nudge.right", "One step to the right"),
                MapKeys.NudgeUp => Text("nudge.up", "One step up, as the view shows it"),
                MapKeys.NudgeDown => Text("nudge.down", "One step down, as the view shows it"),
                MapKeys.NudgeCloser => Text("nudge.closer", "One step closer"),
                _ => Text("nudge.away", "One step away")
            }, binding, () => map.Actions.Nudge(direction)) with { IsForNow = isSelected, Problem = isSelected ? null : texts.Text("find.not_now", "Not possible now") };
        }

        var isWalking = map.Walk.IsOnNow;
        foreach (var (binding, title) in ((string, string)[])
                 [
                     (MapKeys.FlyForward, Text("fly.forward", "Go forward")), (MapKeys.FlyBack, Text("fly.back", "Go back")), (MapKeys.FlyLeft, Text("fly.left", "Go left")),
                     (MapKeys.FlyRight, Text("fly.right", "Go right")), (isWalking ? MapKeys.WalkUp : MapKeys.FlyUp, Text("fly.up", "Go up")), (isWalking ? MapKeys.WalkDown : MapKeys.FlyDown, Text("fly.down", "Go down"))
                 ])
        {
            yield return Of($"go.{binding[(binding.LastIndexOf('.') + 1)..]}", title, binding) with { IsForNow = isWalking, Condition = isWalking ? null : Text("fly.held", "with the right mouse button") };
        }
    }

    private IEnumerable<PanelAction> Starting()
    {
        var screen = start();
        yield return Of("start.new", Text("start.new", "Begin a new level"), MapKeys.StartNew, () => screen.Do(StartScreen.New)) with { IsForNow = true, Short = Text("short.start_new", "New") };
        yield return Of("start.open", Text("start.open", "Choose what to open"), MapKeys.StartOpen, () => screen.Do(StartScreen.Choose)) with { IsForNow = true, Short = Text("short.start_open", "Open") };
        yield return Of("done", Text("start.chosen", "Open what is chosen"), MapKeys.Build, () => screen.Do(screen.Chosen)) with { IsForNow = true, Short = Text("short.start_chosen", "Open it") };
        yield return Of("escape", Text("start.leave", "Leave the start screen"), MapKeys.Cancel, screen.Hide) with { IsForNow = true, Short = Text("short.leave", "Leave") };
        foreach (var (key, title, name, right, down) in ((Key, string, string, int, int)[])
                 [
                     (Key.Left, Text("start.left", "Choose the one on the left"), Text("short.left", "Left"), -1, 0), (Key.Right, Text("start.right", "Choose the one on the right"), Text("short.right", "Right"), 1, 0),
                     (Key.Up, Text("start.up", "Choose the one above"), Text("short.up", "Up"), 0, -1), (Key.Down, Text("start.down", "Choose the one below"), Text("short.down", "Down"), 0, 1)
                 ])
        {
            yield return new PanelAction($"start.{key}", title, () => screen.Move(right, down)) { Keys = [KeyStroke.Of(key)], Short = name, IsForNow = true };
        }
    }

    // What there is room for on a key. The titles in the menus say more.
    private string? ShortOf(string binding)
    {
        return binding switch
        {
            MapKeys.Undo => Text("short.undo", "Undo"),
            MapKeys.Redo => Text("short.redo", "Redo"),
            MapKeys.Commander => Text("short.search", "Search"),
            MapKeys.KeyMap => Text("short.keys", "Keys"),
            MapKeys.Wheel => Text("short.wheel", "Wheel"),
            MapKeys.Walk => Text("short.walk", "Walk"),
            MapKeys.Maximise => Text("short.fill", "One view"),
            MapKeys.Frame => Text("short.frame", "Show it"),
            MapKeys.SelectNothing or MapKeys.Cancel => map.Walk.IsOnNow ? Text("short.stop", "Stop") : map.Edit.IsOn ? Text("short.leave", "Leave") : IsToolInHand ? Text("short.away", "Put away") : Text("short.nothing", "Let go"),
            MapKeys.EditMode => Text("short.edit", "Edit mode"),
            MapKeys.Snap => Text("short.snap", "Snap"),
            MapKeys.Section => Text("short.section", "Cut open"),
            MapKeys.SectionFace => Text("short.section_face", "Cut at face"),
            MapKeys.SaveAs => Text("short.save_as", "Save as"),
            MapKeys.Counts => Text("counts.short", "How many"),
            MapKeys.ArrowsMove => Text("short.arrows_move", "Move arrows"),
            MapKeys.ArrowsRotate => Text("short.arrows_turn", "Turn arrows"),
            MapKeys.ArrowsResize => Text("short.arrows_size", "Size arrows"),
            MapKeys.NextWorkspace => Text("short.workspace", "Next space"),
            MapKeys.OnlyViews => Text("short.views", "Only views"),
            MapKeys.NudgeLeft or MapKeys.FlyLeft => Text("short.left", "Left"),
            MapKeys.NudgeRight or MapKeys.FlyRight => Text("short.right", "Right"),
            MapKeys.NudgeUp or MapKeys.WalkUp => Text("short.up", "Up"),
            MapKeys.NudgeDown or MapKeys.WalkDown => Text("short.down", "Down"),
            MapKeys.NudgeCloser => Text("short.closer", "Closer"),
            MapKeys.NudgeAway => Text("short.farther", "Farther"),
            MapKeys.FlyForward => Text("short.forward", "Forward"),
            MapKeys.FlyBack => Text("short.back", "Back"),
            _ => null
        };
    }

    private bool IsToolInHand => !map.Edit.IsOn && map.ActiveTool is { Id: not SelectTool.ToolId };

    private string Text(string name, string english, params ReadOnlySpan<object> values)
    {
        return texts.Text($"now.{name}", english, values);
    }
}
