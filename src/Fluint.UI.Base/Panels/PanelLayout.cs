//
// PanelLayout.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Storage;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.UI.Base.Panels;

/// <inheritdoc cref="IPanelLayout" />
/// <remarks>
///     The arrangement here is what counts. <see cref="PanelDock" /> makes ImGui show it, and tells what the person did to it with
///     the mouse. So everything except a drag works without a screen.
/// </remarks>
public sealed partial class PanelLayout : IPanelLayout
{
    /// <summary>What a person is called in messages.</summary>
    public const string Person = "You";

    private const int MaximumHistory = 100;
    private const int LongestName = 40;

    // Beside a view, a panel with controls needs less space than the view.
    private const float ShareOfControls = 0.25f;

    private readonly Dictionary<string, PanelArrangement> _builtIn = new(StringComparer.Ordinal);
    private readonly WeakReference<IReadOnlyList<IPanelWorkspace>> _builtInOf = new(null!);
    private readonly PanelDock _dock;
    private readonly List<(PanelLayoutState Before, string What)> _history = [];
    private readonly IPanelHost _host;
    private readonly ILogger? _logger;
    private readonly PanelLayoutStore _store;
    private readonly Dictionary<string, string> _titles = new(StringComparer.Ordinal);
    private readonly InstancedView<IReadOnlyList<IPanelWorkspace>> _workspaces;
    private PanelLayoutState _state;

    public PanelLayout(ModulePacket packet, IPanelHost host, ITheme theme, IApplicationStorage? storage = null, ILogger? logger = null)
    {
        (_host, _logger) = (host, logger);
        _workspaces = packet.ViewInstances<IReadOnlyList<IPanelWorkspace>>(modules =>
        [
            .. modules.OfType<IPanelWorkspace>().OrderBy(workspace => workspace.Order).ThenBy(workspace => workspace.Id, StringComparer.Ordinal)
        ]);
        _store = new PanelLayoutStore(storage, logger);
        _state = _store.Read();
        _dock = new PanelDock(this, host, theme);
    }

    public IReadOnlyList<PanelWorkspace> Workspaces =>
    [
        .. _workspaces.Value.Select(workspace => new PanelWorkspace(workspace.Id, workspace.Title, true)),
        .. _state.Saved.Keys.Order(StringComparer.CurrentCultureIgnoreCase).Select(name => new PanelWorkspace(name, name, false))
    ];

    public PanelWorkspace Workspace => Workspaces is var all && all.FirstOrDefault(IsCurrent) is { } current ? current
        : all.FirstOrDefault() ?? new PanelWorkspace("", "", true);

    public PanelArrangement Arrangement => ArrangementOf(CurrentId);

    // Asked for on every frame, so without the list of all workspaces and their titles.
    private string CurrentId => _workspaces.Value.FirstOrDefault(workspace => Same(workspace.Id, _state.Current))?.Id
                                ?? _state.Saved.Keys.FirstOrDefault(name => Same(name, _state.Current))
                                ?? _workspaces.Value.FirstOrDefault()?.Id
                                ?? Workspace.Id;

    public int Version
    {
        get;
        private set;
    }

    public LayoutChange? LastChange
    {
        get;
        private set;
    }

    public bool CanUndo => _history.Count > 0;

    public bool IsOpen(string panel)
    {
        return Arrangement.Has(panel);
    }

    public LayoutChange? Switch(string workspace, string by)
    {
        var wanted = Need(workspace);
        return wanted.Id == Workspace.Id ? null
            : Keep(_state with { Current = wanted.Id }, $"{by} switched to the workspace {wanted.Title}.", $"the switch to {wanted.Title}");
    }

    public LayoutChange? Reset(string by)
    {
        var workspace = Workspace;
        return _state.Working.ContainsKey(workspace.Id)
            ? Keep(_state with { Working = _state.Working.Remove(workspace.Id) }, $"{by} reset the layout of {workspace.Title}.",
                $"the reset of {workspace.Title}")
            : null;
    }

    public LayoutChange? Save(string name, string by)
    {
        name = name.Trim();
        if (name.Length is 0 or > LongestName || name.Any(char.IsControl))
        {
            throw new PanelException($"The name of a workspace has 1 to {LongestName} characters.");
        }

        if (Workspaces.Any(workspace => workspace.IsBuiltIn && (Same(workspace.Id, name) || Same(workspace.Title, name))))
        {
            throw new PanelException($"{name} comes with Fluint and stays as it is. Give another name.");
        }

        var arrangement = Arrangement;
        // Removed first, so that another spelling of the same name replaces the old one too.
        return Keep(new PanelLayoutState(name, _state.Working.Remove(name), _state.Saved.Remove(name).Add(name, arrangement)),
            $"{by} saved the workspace {name}.", $"saving {name}");
    }

    public LayoutChange? Delete(string workspace, string by)
    {
        var unwanted = Need(workspace);
        return unwanted.IsBuiltIn
            ? throw new PanelException($"{unwanted.Title} comes with Fluint and cannot be deleted.")
            : Keep(new PanelLayoutState(IsCurrent(unwanted) ? null : _state.Current, _state.Working.Remove(unwanted.Id), _state.Saved.Remove(unwanted.Id)),
                $"{by} deleted the workspace {unwanted.Title}.", $"deleting {unwanted.Title}");
    }

    public LayoutChange? Open(string panel, string by)
    {
        var all = Arrangement;
        var title = TitleOf(panel);
        if (PanelTree.TabsOf(all, panel) is { } tabs)
        {
            EndOnlyViews();
            return PanelTree.FrontOf(tabs) == panel ? null
                : Keep(With(PanelTree.Front(all, panel)), $"{by} brought {title} to the front.", $"showing {title}");
        }

        return CanOpen(panel) ? Keep(With(PanelTree.With(all, panel, SpotFor(panel))), $"{by} opened {title}.", $"opening {title}") : throw Missing(panel);
    }

    private bool CanOpen(string panel)
    {
        return Placeable.Any(known => known.Id == panel);
    }

    // Where a panel that is closed comes back to.
    private PanelSpot SpotFor(string panel)
    {
        return SpotFor(Arrangement, panel);
    }

    private PanelSpot SpotFor(PanelArrangement all, string panel)
    {
        var definition = DefinitionOf(CurrentId);
        // A place beside panels that are all closed is none, so then the next best counts.
        return ((PanelSpot?[])[all.Closed.GetValueOrDefault(panel), PanelTree.SpotOf(definition, panel), definition.Closed.GetValueOrDefault(panel)])
            .FirstOrDefault(spot => spot != null && (spot.Beside == null || spot.Beside.Any(all.Has))) ?? new PanelSpot(PanelSide.Right, null, ShareOfControls);
    }

    public LayoutChange? OpenBeside(string panel, string view, string by)
    {
        var all = Arrangement;
        if (all.Has(panel) || panel == view)
        {
            return Open(panel, by);
        }

        if (Placeable.All(known => known.Id != panel))
        {
            throw Missing(panel);
        }

        // Somewhere else than where this method puts it, so that is where the person wants it.
        if (all.Closed.GetValueOrDefault(panel) is { } spot && !(spot.Side == PanelSide.Left && spot.Beside?.Contains(view) == true))
        {
            return Open(panel, by);
        }

        if (!all.Has(view) && Placeable.All(known => known.Id != view))
        {
            throw Missing(view);
        }

        var title = TitleOf(panel);
        return Keep(With(PanelTree.WithBeside(all, panel, view, IsView, PanelTree.SpotOf(DefinitionOf(CurrentId), view))), $"{by} opened {title}.", $"opening {title}");
    }

    public LayoutChange? Close(string panel, string by)
    {
        var all = Arrangement;
        if (PanelTree.SpotOf(all, panel) is not { } spot)
        {
            return Placeable.Any(known => known.Id == panel) ? null : throw Missing(panel);
        }

        var without = all.Instead.ContainsKey(panel) ? PanelTree.WithoutBeside(all, panel) : PanelTree.Without(all, panel);
        var closed = without.Closed.Where(other => other.Key != panel).ToDictionary();
        // Beside the one view that was left for it is no place that somebody chose.
        if (all.Instead.GetValueOrDefault(panel) is not { } instead || spot.Side != PanelSide.Left || spot.Beside?.Contains(instead.View) != true)
        {
            closed[panel] = spot;
        }

        // Where it would come anyway is nobody's choice either: with other panels open, the workspace may have a better place for it.
        var forgotten = without with { Closed = closed.Where(other => other.Key != panel).ToDictionary() };
        var again = PanelTree.With(forgotten, panel, SpotFor(forgotten, panel));
        if (PanelTree.IsAlike(all, again, false) && MathF.Abs(PanelTree.SpotOf(again, panel)!.Share - spot.Share) < 0.01f)
        {
            closed.Remove(panel);
        }

        return Keep(With(without with { Closed = closed }), $"{by} closed {TitleOf(panel)}.", $"closing {TitleOf(panel)}");
    }

    public LayoutChange? Move(string panel, PanelSide side, string? beside, string by)
    {
        var all = Arrangement;
        if (!all.Has(panel) && Placeable.All(known => known.Id != panel))
        {
            throw Missing(panel);
        }

        var title = TitleOf(panel);
        if (side == PanelSide.Float)
        {
            beside = null;
        }
        else if (beside == null ? side == PanelSide.Tab : beside == panel || !all.Has(beside))
        {
            throw new PanelException(beside == null ? "Say of which panel it becomes a tab."
                : beside == panel ? $"{title} cannot be beside itself."
                : $"{TitleOf(beside)} is not open, so nothing can be put beside it.");
        }

        var isView = IsView(panel);
        var share = beside != null && IsView(beside) == isView ? 0.5f : isView ? 1 - ShareOfControls : ShareOfControls;
        var next = PanelTree.With(PanelTree.Without(all, panel), panel, new PanelSpot(side, beside == null ? null : [beside], share));
        if (PanelTree.IsAlike(all, next, true))
        {
            return null; // It is there already, and keeps the size the person gave it.
        }

        var other = beside == null ? "everything" : TitleOf(beside);
        var place = side switch
        {
            PanelSide.Float => "into a window of its own",
            PanelSide.Tab => $"to the tabs of {other}",
            PanelSide.Left => $"to the left of {other}",
            PanelSide.Right => $"to the right of {other}",
            PanelSide.Above => $"above {other}",
            _ => $"below {other}"
        };
        return Keep(With(next), $"{by} moved {title} {place}.", $"moving {title}");
    }

    public LayoutChange Undo(string by)
    {
        if (_history.Count == 0)
        {
            throw new PanelException("There is no change of the layout to take back.");
        }

        var (before, what) = _history[^1];
        _history.RemoveAt(_history.Count - 1);
        Set(before);
        return Tell(new LayoutChange($"{by} took back {what}.", true));
    }

    public void Draw(PanelFrame frame)
    {
        _dock.Draw(frame);
    }

    // What lies over the others has no place among them.
    private IEnumerable<PanelInfo> Placeable => _host.Panels.Where(panel => !panel.IsOverlay);

    /// <summary>What a panel is called, also when its module is gone.</summary>
    internal string TitleOf(string panel)
    {
        return TitleOf(panel, Placeable.FirstOrDefault(known => known.Id == panel));
    }

    internal string TitleOf(string panel, PanelInfo? found)
    {
        return found == null ? _titles.GetValueOrDefault(panel, panel) : _titles[panel] = found.Title;
    }

    internal bool IsView(string panel)
    {
        return Placeable.Any(known => known.Id == panel && known.IsView);
    }

    /// <summary>The person did something with the mouse, and it is on the screen already.</summary>
    /// <param name="next">What the screen shows.</param>
    /// <param name="moved">The panel that is somewhere else, or null when only sizes changed.</param>
    internal void Follow(PanelArrangement next, string? moved)
    {
        if (moved == null)
        {
            Remember("changing sizes");
            Set(With(next));
            return;
        }

        Keep(With(next), $"{Person} moved {TitleOf(moved)}.", $"moving {TitleOf(moved)}");
    }

    /// <summary>Sizes that follow from the size of the window, or another tab in front. Nobody would want to undo that.</summary>
    internal void Adopt(PanelArrangement next, bool save)
    {
        _state = With(next);
        if (save)
        {
            Version++;
            _store.Write(_state);
        }
    }

    private LayoutChange Keep(PanelLayoutState next, string text, string what)
    {
        Remember(what);
        Set(next);
        return Tell(new LayoutChange(text, false));
    }

    private void Remember(string what)
    {
        _history.Add((_state, what));
        if (_history.Count > MaximumHistory)
        {
            _history.RemoveAt(0);
        }
    }

    private void Set(PanelLayoutState next)
    {
        _state = next;
        Version++;
        EndOnlyViews();
        _store.Write(next);
    }

    private LayoutChange Tell(LayoutChange change)
    {
        _logger?.Information("[{0}] {1}", "Panels", change.IsUndo ? change.Text : $"{change.Text} The command layout-undo takes it back.");
        return LastChange = change;
    }

    private PanelLayoutState With(PanelArrangement arrangement)
    {
        return _state with { Working = _state.Working.SetItem(CurrentId, arrangement) };
    }

    private PanelArrangement ArrangementOf(string workspace)
    {
        return _state.Working.GetValueOrDefault(workspace) ?? DefinitionOf(workspace);
    }

    private PanelArrangement DefinitionOf(string workspace)
    {
        if (_state.Saved.GetValueOrDefault(workspace) is { } saved)
        {
            return saved;
        }

        // Asked for once, so that the same arrangement is the same object. Weak, because a replaced module must be able to go.
        var all = _workspaces.Value;
        if (!_builtInOf.TryGetTarget(out var known) || !ReferenceEquals(known, all))
        {
            _builtInOf.SetTarget(all);
            _builtIn.Clear();
        }

        if (!_builtIn.TryGetValue(workspace, out var arrangement))
        {
            arrangement = PanelTree.Repaired(all.FirstOrDefault(one => one.Id == workspace)?.Arrangement) ?? new PanelArrangement(null);
            _builtIn[workspace] = arrangement;
        }

        return arrangement;
    }

    private bool IsCurrent(PanelWorkspace workspace)
    {
        return Same(workspace.Id, _state.Current);
    }

    private PanelWorkspace Need(string workspace)
    {
        var all = Workspaces;
        return all.FirstOrDefault(known => Same(known.Id, workspace)) ?? all.FirstOrDefault(known => Same(known.Title, workspace))
            ?? throw new PanelException($"There is no workspace \"{workspace}\". There are: {string.Join(", ", all.Select(known => known.Id))}.");
    }

    private PanelException Missing(string panel)
    {
        return new PanelException($"There is no panel \"{panel}\". There are: {string.Join(", ", Placeable.Select(known => known.Id))}.");
    }

    private static bool Same(string? one, string? other)
    {
        return string.Equals(one, other, StringComparison.OrdinalIgnoreCase);
    }
}
