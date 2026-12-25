//
// LayoutCommands.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.UI.Panels;

namespace Fluint.UI.Base.Panels;

/// <summary>What the commands for the layout share: names of panels, and what the answer to a change looks like.</summary>
public abstract class LayoutCommand<TArguments>(IPanelLayout layout, IPanelHost host) : PanelCommand<TArguments> where TArguments : class
{
    // The same words everywhere: an agent may read only one of the descriptions.
    internal const string OnlyWhenAsked = " The screen belongs to the person: rearrange it only when they asked for it. They are told, and layout-undo takes it back.";

    protected IPanelLayout Layout => layout;

    protected CommandResult Change(Func<string, LayoutChange?> change)
    {
        return change(Context.Caller.Name) is { } done
            ? CommandResult.Ok(Describe(), done.Text)
            : CommandResult.Text("Nothing changed: it is like that already.");
    }

    /// <summary>
    ///     The full id of a panel. People and agents say "details" for <c>map.details</c>, and "front" or "2" for a view: the one with that
    ///     direction that was used last, or the second copy.
    /// </summary>
    protected string Panel(string name)
    {
        var kinds = host.Panels.Where(panel => !panel.IsOverlay).ToList();
        var all = kinds.Select(panel => panel.Id).Union(PanelTree.PanelsOf(layout.Arrangement)).ToList();
        if (all.Contains(name) || host.FormerIds.ContainsKey(name) || (PanelId.Parse(name) is var id && kinds.Any(panel => panel.Id == id.Panel && (id.Number < 2 || panel.AllowsCopies))))
        {
            return name;
        }

        if (kinds.Where(panel => panel.IsView && panel.AllowsCopies).ToList() is [var view] && int.TryParse(name, out var number) && number > 0)
        {
            return new PanelId(view.Id, number).Copy;
        }

        var variants = kinds.SelectMany(panel => panel.Variants.Where(variant => Same(variant.Id) || Same(variant.Title)).Select(variant => new PanelId(panel.Id, 0, variant.Id).ToString())).ToList();
        if (variants is [var shown])
        {
            return shown;
        }

        if (host.FormerIds.Keys.FirstOrDefault(former => former.EndsWith($".{name}", StringComparison.OrdinalIgnoreCase)) is { } old)
        {
            return old;
        }

        var found = all.Where(id => id.EndsWith($".{name}", StringComparison.OrdinalIgnoreCase)).ToList();
        found = found.Count > 0 ? found
            : kinds.Where(panel => Same(panel.Title)).Select(panel => panel.Id).ToList();
        return found.Count == 1 ? found[0]
            : throw new PanelException(found.Count == 0 ? $"There is no panel \"{name}\". There are: {string.Join(", ", all)}."
                : $"\"{name}\" can be {string.Join(" or ", found)}.");

        bool Same(string other)
        {
            return other.Equals(name, StringComparison.OrdinalIgnoreCase);
        }
    }

    protected object Describe()
    {
        var all = layout.Arrangement;
        var open = PanelTree.PanelsOf(all).ToHashSet();
        var data = new Dictionary<string, object> { ["workspace"] = layout.Workspace.Id };
        if (all.Main != null)
        {
            data["main"] = Describe(all.Main);
        }

        if (all.Floating.Count > 0)
        {
            data["floating"] = all.Floating.Select(window => new
            {
                area = Describe(window.Area), x = window.X, y = window.Y, width = window.Width, height = window.Height
            }).ToList();
        }

        // What the copies show, because their ids do not say it.
        var shows = open.Where(all.States.ContainsKey).Order(StringComparer.Ordinal).ToDictionary(panel => panel, panel => host.Find(panel)?.Title ?? panel);
        if (shows.Count > 0)
        {
            data["shows"] = shows;
        }

        if (layout.Alone is { } alone)
        {
            data["alone"] = alone;
        }

        if (layout.Glimpse.OnlyViews)
        {
            data["only_views"] = true;
        }

        data["closed"] = host.Panels.Where(panel => !panel.IsOverlay && !open.Any(id => PanelId.PanelOf(id) == panel.Id)).Select(panel => panel.Id).ToList();
        return data;
    }

    protected string Title(string panel)
    {
        return host.Find(panel)?.Title ?? panel;
    }

    private static object Describe(PanelArea area)
    {
        if (area is PanelSplit split)
        {
            var share = MathF.Round(split.Share, 3);
            return split.Direction == PanelDirection.Across
                ? new { left = Describe(split.First), right = Describe(split.Second), left_share = share }
                : new { above = Describe(split.First), below = Describe(split.Second), above_share = share };
        }

        var tabs = (PanelTabs)area;
        return tabs.Panels is [var only] ? only : new { tabs = tabs.Panels, front = PanelTree.FrontOf(tabs) };
    }
}

/// <summary>A panel, by name.</summary>
public sealed class PanelNameArguments
{
    [Parameter("The id of the panel, or its last part when that is clear: details. For a view also its direction or its number: front, 2.")]
    public required string Panel
    {
        get;
        init;
    }
}

/// <summary>A workspace, by name.</summary>
public sealed class WorkspaceNameArguments
{
    [Parameter("The id of the workspace, from the command workspaces.", Rest = true)]
    public required string Workspace
    {
        get;
        init;
    }
}

[Command("workspaces", "Lists the arrangements of panels the person can switch between, and which one is shown.", Access = CommandAccess.Read)]
public sealed class WorkspacesCommand(IPanelLayout layout, IPanelHost host) : LayoutCommand<NoArguments>(layout, host)
{
    protected override CommandResult Answer(NoArguments arguments)
    {
        return CommandResult.Ok(new
        {
            current = Layout.Workspace.Id,
            workspaces = Layout.Workspaces.Select(workspace => new { id = workspace.Id, title = workspace.Title, built_in = workspace.IsBuiltIn }).ToList()
        });
    }
}

[Command("layout", "Shows where the panels are on the screen: which are beside each other, which are behind tabs, which are closed, and how much of the " +
                   "space each part has.", Access = CommandAccess.Read)]
public sealed class LayoutShowCommand(IPanelLayout layout, IPanelHost host) : LayoutCommand<NoArguments>(layout, host)
{
    protected override CommandResult Answer(NoArguments arguments)
    {
        return CommandResult.Ok(Describe());
    }
}

[Command("workspace-switch", "Shows another workspace." + OnlyWhenAsked, Access = CommandAccess.Write)]
public sealed class WorkspaceSwitchCommand(IPanelLayout layout, IPanelHost host) : LayoutCommand<WorkspaceNameArguments>(layout, host)
{
    protected override CommandResult Answer(WorkspaceNameArguments arguments)
    {
        return Change(by => Layout.Switch(arguments.Workspace, by));
    }
}

[Command("workspace-save", "Keeps the panels as they are now as a workspace with a name. One that was saved with that name is replaced." + OnlyWhenAsked,
    Access = CommandAccess.Write)]
public sealed class WorkspaceSaveCommand(IPanelLayout layout, IPanelHost host) : LayoutCommand<WorkspaceSaveCommand.Arguments>(layout, host)
{
    protected override CommandResult Answer(Arguments arguments)
    {
        return Change(by => Layout.Save(arguments.Name, by));
    }

    public sealed class Arguments
    {
        [Parameter("The name, as the person will see it.", Rest = true)]
        public required string Name
        {
            get;
            init;
        }
    }
}

[Command("workspace-delete", "Forgets a workspace that was saved. Those that come with Fluint stay." + OnlyWhenAsked, Access = CommandAccess.Write)]
public sealed class WorkspaceDeleteCommand(IPanelLayout layout, IPanelHost host) : LayoutCommand<WorkspaceNameArguments>(layout, host)
{
    protected override CommandResult Answer(WorkspaceNameArguments arguments)
    {
        return Change(by => Layout.Delete(arguments.Workspace, by));
    }
}

[Command("layout-reset", "Puts the panels of this workspace back to where they were at the beginning, or when it was saved. With only=views it puts back " +
                         "the views and leaves all other panels where they are." + OnlyWhenAsked, Access = CommandAccess.Write)]
public sealed class LayoutResetCommand(IPanelLayout layout, IPanelHost host) : LayoutCommand<LayoutResetCommand.Arguments>(layout, host)
{
    public enum Part
    {
        All,
        Views
    }

    protected override CommandResult Answer(Arguments arguments)
    {
        return Change(arguments.Only == Part.Views ? Layout.ResetViews : Layout.Reset);
    }

    public sealed class Arguments
    {
        [Parameter("What to put back: all, or only the views.")]
        public Part Only
        {
            get;
            init;
        }
    }
}

[Command("layout-undo", "Takes back the newest change of the layout, whoever made it. Repeat it for the ones before. Levels and the theme have an undo of their own.",
    Access = CommandAccess.Write)]
public sealed class LayoutUndoCommand(IPanelLayout layout, IPanelHost host) : LayoutCommand<NoArguments>(layout, host)
{
    protected override CommandResult Answer(NoArguments arguments)
    {
        return Change(Layout.Undo);
    }
}

[Command("layout-only-views", "Hides all panels that are not views, or shows them again where they were. The layout itself stays as it is. The screen belongs to " +
                              "the person: do it only when they asked for it.", Access = CommandAccess.Write)]
public sealed class LayoutOnlyViewsCommand(IPanelLayout layout, IPanelHost host) : LayoutCommand<LayoutOnlyViewsCommand.Arguments>(layout, host)
{
    protected override CommandResult Answer(Arguments arguments)
    {
        Layout.Glimpse = Layout.Glimpse with { OnlyViews = arguments.On ?? !Layout.Glimpse.OnlyViews };
        return CommandResult.Ok(Describe(), Layout.Glimpse.OnlyViews ? "Only the views are on the screen." : "All panels are back.");
    }

    public sealed class Arguments
    {
        [Parameter("true for only the views, false for everything. Without it, the other one than now.")]
        public bool? On
        {
            get;
            init;
        }
    }
}

[Command("panel-open", "Opens a panel where it was before, or brings it to the front of its tabs. panel-read works without this." + OnlyWhenAsked,
    Access = CommandAccess.Write)]
public sealed class PanelOpenCommand(IPanelLayout layout, IPanelHost host) : LayoutCommand<PanelNameArguments>(layout, host)
{
    protected override CommandResult Answer(PanelNameArguments arguments)
    {
        return Change(by => Layout.Open(Panel(arguments.Panel), by));
    }
}

[Command("panel-show", "Changes what one place on the screen shows, for example panel-show 2 front, or panel-show map.view#3 script. A view keeps its id when " +
                       "only its direction changes. A panel that can be open once moves there, and what was there is closed." + OnlyWhenAsked, Access = CommandAccess.Write)]
public sealed class PanelShowCommand(IPanelLayout layout, IPanelHost host) : LayoutCommand<PanelShowCommand.Arguments>(layout, host)
{
    protected override CommandResult Answer(Arguments arguments)
    {
        return Change(by => Layout.Show(Panel(arguments.Place), Panel(arguments.Panel), by));
    }

    public sealed class Arguments
    {
        [Parameter("The panel that is there now: its id from the command layout, or the number of a view.")]
        public required string Place
        {
            get;
            init;
        }

        [Parameter("What it shows from now on: a direction such as front or 3d, or the id of a panel.")]
        public required string Panel
        {
            get;
            init;
        }
    }
}

[Command("panel-split", "Divides one place on the screen in two halves, for example panel-split 1 right 3d. Without a panel the new half shows the same as the old " +
                        "one, with a camera of its own when it is a view. panel-close takes a place away again." + OnlyWhenAsked, Access = CommandAccess.Write)]
public sealed class PanelSplitCommand(IPanelLayout layout, IPanelHost host) : LayoutCommand<PanelSplitCommand.Arguments>(layout, host)
{
    protected override CommandResult Answer(Arguments arguments)
    {
        return Change(by => Layout.Split(Panel(arguments.Place), arguments.Side, arguments.Panel is { Length: > 0 } panel ? Panel(panel) : null, by));
    }

    public sealed class Arguments
    {
        [Parameter("The panel that is there now: its id from the command layout, or the number of a view.")]
        public required string Place
        {
            get;
            init;
        }

        [Parameter("Where the new half is: left, right, above or below.")]
        public PanelSide Side
        {
            get;
            init;
        } = PanelSide.Right;

        [Parameter("What the new half shows: a direction such as front or 3d, or the id of a panel.")]
        public string? Panel
        {
            get;
            init;
        }
    }
}

[Command("panel-alone", "Lets one panel fill the space of all views for a while. Without a panel everything comes back. Nothing is moved, so there is nothing to undo." +
                        OnlyWhenAsked, Access = CommandAccess.Write)]
public sealed class PanelAloneCommand(IPanelLayout layout, IPanelHost host) : LayoutCommand<PanelAloneCommand.Arguments>(layout, host)
{
    protected override CommandResult Answer(Arguments arguments)
    {
        Layout.ShowAlone(arguments.Panel is { Length: > 0 } panel ? Panel(panel) : null);
        return CommandResult.Ok(Describe(), Layout.Alone is { } alone ? $"{Title(alone)} fills the space of the views." : "Everything is where the workspace has it.");
    }

    public sealed class Arguments
    {
        [Parameter("The id of the panel, or the number of a view. Everything comes back when left out.")]
        public string? Panel
        {
            get;
            init;
        }
    }
}

[Command("panel-close", "Closes a panel. panel-open brings it back to the same place." + OnlyWhenAsked, Access = CommandAccess.Write)]
public sealed class PanelCloseCommand(IPanelLayout layout, IPanelHost host) : LayoutCommand<PanelNameArguments>(layout, host)
{
    protected override CommandResult Answer(PanelNameArguments arguments)
    {
        return Change(by => Layout.Close(Panel(arguments.Panel), by));
    }
}

[Command("panel-move", "Puts a panel somewhere else, for example details right 3d, or details tab objects. It opens a panel that is closed." + OnlyWhenAsked,
    Access = CommandAccess.Write)]
public sealed class PanelMoveCommand(IPanelLayout layout, IPanelHost host) : LayoutCommand<PanelMoveCommand.Arguments>(layout, host)
{
    protected override CommandResult Answer(Arguments arguments)
    {
        return Change(by => Layout.Move(Panel(arguments.Panel), arguments.Side, arguments.Beside is { Length: > 0 } beside ? Panel(beside) : null, by));
    }

    public sealed class Arguments
    {
        [Parameter("The id of the panel, or its last part when that is clear: details. For a view also its direction or its number: front, 2.")]
        public required string Panel
        {
            get;
            init;
        }

        [Parameter("Where to: left, right, above or below the other panel, tab for behind the same tabs, or float for a window of its own.")]
        public required PanelSide Side
        {
            get;
            init;
        }

        [Parameter("The other panel. Without it, the side of all panels together.")]
        public string? Beside
        {
            get;
            init;
        }
    }
}
