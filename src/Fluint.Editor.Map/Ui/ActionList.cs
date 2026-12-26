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
    public IReadOnlyList<PanelAction> Now()
    {
        var all = menus.All.SelectMany(menu => menu.Entries().Select(entry => Of(entry, menu.Title))).Concat(Groups());
        if (start().IsOpen)
        {
            // Nothing else has a key behind it.
            return [.. Starting(), .. all.Select(action => action.Binding is MapKeys.New or MapKeys.Open or MapKeys.Commander ? action : action with { Keys = [] })];
        }

        // Whoever is in the middle of something has all the keys, until it is done or given up.
        return map.Transform.IsRunning || (map.IsDragging && !map.IsToolWaiting) ? [.. Doing(), .. all.Select(action => action with { Keys = [] })] : [.. all, .. Others()];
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
        return new PanelAction(id, title, run) { Binding = binding.Length == 0 ? null : binding, Keys = map.Keys.WorkingOf(binding) };
    }

    // One key for several tools: the one that was used last.
    private IEnumerable<PanelAction> Groups()
    {
        return map.Tools.Select(tool => tool.Group).OfType<ToolGroup>().DistinctBy(group => group.Id)
            .Select(group => Of($"tools.{group.Id}", Text("group", "{0}: {1} again", group.Title, map.Actions.LastOf(group).Title), MapKeys.GroupAction(group.Id), () => map.Choose(map.Actions.LastOf(group))));
    }

    private IEnumerable<PanelAction> Others()
    {
        yield return Of("wheel", Text("wheel", "What fits now, on a wheel"), MapKeys.Wheel);
        var hasTool = !map.Edit.IsOn && map.ActiveTool is { Id: not SelectTool.ToolId };
        yield return map.Walk.IsOnNow ? Of("escape", Text("escape.walk", "Stop walking"), MapKeys.Cancel, map.Walk.Leave) with { IsForNow = true }
            : hasTool ? Of("escape", Text("escape.tool", "Put the tool away"), MapKeys.Cancel) with { IsForNow = true }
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
            }, binding, () => map.Actions.Nudge(direction));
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
        yield return Of("start.new", Text("start.new", "Begin a new level"), MapKeys.StartNew, () => screen.Do(StartScreen.New)) with { IsForNow = true };
        yield return Of("start.open", Text("start.open", "Choose what to open"), MapKeys.StartOpen, () => screen.Do(StartScreen.Choose)) with { IsForNow = true };
        yield return Of("done", Text("start.chosen", "Open what is chosen"), MapKeys.Build, () => screen.Do(screen.Chosen)) with { IsForNow = true };
        yield return Of("escape", Text("start.leave", "Leave the start screen"), MapKeys.Cancel, screen.Hide) with { IsForNow = true };
    }

    private IEnumerable<PanelAction> Doing()
    {
        yield return Of("done", Text("done", "Done"), MapKeys.Build) with { IsForNow = true };
        yield return Of("escape", Text("escape.doing", "Put it back"), MapKeys.Cancel) with { IsForNow = true };
        if (map.Transform.IsRunning)
        {
            foreach (var (binding, axis) in ((string, string)[])[(MapKeys.AxisX, "X"), (MapKeys.AxisY, "Y"), (MapKeys.AxisZ, "Z")])
            {
                yield return Of($"axis.{axis}", Text("axis", "Only along {0}", axis), binding) with { IsForNow = true };
            }
        }

        if (map.Transform.HasCounts)
        {
            yield return Of("counts", Text("counts", "How many: scrolling and digits say it"), MapKeys.Counts) with { IsForNow = true };
        }
    }

    private string Text(string name, string english, params ReadOnlySpan<object> values)
    {
        return texts.Text($"now.{name}", english, values);
    }
}
