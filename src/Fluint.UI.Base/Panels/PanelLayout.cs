//
// PanelLayout.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Localization;
using Fluint.Layer.Storage;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.UI.Base.Panels;

/// <inheritdoc cref="IPanelLayout" />
/// <remarks>
///     The arrangement here is what counts. <see cref="PanelDock" /> makes ImGui show it, and tells what the person did to it with
///     the mouse. So everything except a drag works without a screen.
/// </remarks>
public sealed partial class PanelLayout : IPanelLayout, IDisposable
{
    /// <summary>What a person is called in messages.</summary>
    public const string Person = "You";

    private const int MaximumHistory = 100;
    private const int LongestName = 40;

    // Of a panel that can be open more than once, this many closed copies are remembered.
    private const int MostClosed = 8;

    // Notes come with every movement of a camera. They are written when nothing new came for so long.
    private static readonly TimeSpan NoteDelay = TimeSpan.FromSeconds(1);

    // Beside a view, a panel with controls needs less space than the view.
    private const float ShareOfControls = 0.25f;

    private readonly Dictionary<string, PanelArrangement> _builtIn = new(StringComparer.Ordinal);
    private readonly WeakReference<IReadOnlyList<IPanelWorkspace>> _builtInOf = new(null!), _currentOf = new(null!);
    private (object? Saved, string Name, string Id) _current = (null, "", "");
    private readonly PanelDock _dock;
    private readonly List<(PanelLayoutState Before, string What)> _history = [];
    private readonly IPanelHost _host;
    private readonly ILogger? _logger;
    private readonly PanelLayoutStore _store;
    private readonly Dictionary<string, string> _titles = new(StringComparer.Ordinal);

    // The copies that the mouse was in, the last one at the end.
    private readonly List<string> _used = [];
    private readonly InstancedView<IReadOnlyList<IPanelWorkspace>> _workspaces;
    private IReadOnlyDictionary<string, string>? _names;
    private long? _noted;
    private PanelLayoutState _state;

    public PanelLayout(ModulePacket packet, IPanelHost host, ITheme theme, IApplicationStorage? storage = null, ILogger? logger = null,
        ILocalizationManager? texts = null)
    {
        (_host, _logger) = (host, logger);
        _workspaces = packet.ViewInstances<IReadOnlyList<IPanelWorkspace>>(modules =>
        [
            .. modules.OfType<IPanelWorkspace>().OrderBy(workspace => workspace.Order).ThenBy(workspace => workspace.Id, StringComparer.Ordinal)
        ]);
        _store = new PanelLayoutStore(storage, logger);
        _state = _store.Read();
        _dock = new PanelDock(this, host, theme, texts);
    }

    public IReadOnlyList<PanelWorkspace> Workspaces =>
    [
        .. _workspaces.Value.Select(workspace => new PanelWorkspace(workspace.Id, workspace.Title, true)),
        .. _state.Saved.Keys.Order(StringComparer.CurrentCultureIgnoreCase).Select(name => new PanelWorkspace(name, name, false))
    ];

    public PanelWorkspace Workspace => Workspaces is var all && all.FirstOrDefault(IsCurrent) is { } current ? current
        : all.FirstOrDefault() ?? new PanelWorkspace("", "", true);

    public PanelArrangement Arrangement
    {
        get
        {
            Settle();
            return ArrangementOf(CurrentId);
        }
    }

    public string? Alone
    {
        get;
        private set;
    }

    // Asked for on every frame, so without the list of all workspaces and their titles.
    private string CurrentId
    {
        get
        {
            var (all, saved, current) = (_workspaces.Value, _state.Saved, _state.Current);
            if (_currentOf.TryGetTarget(out var known) && ReferenceEquals(known, all) && ReferenceEquals(_current.Saved, saved) && _current.Name == current)
            {
                return _current.Id;
            }

            var id = all.FirstOrDefault(workspace => Same(workspace.Id, current))?.Id ?? saved.Keys.FirstOrDefault(name => Same(name, current)) ?? all.FirstOrDefault()?.Id ?? Workspace.Id;
            _currentOf.SetTarget(all);
            _current = (saved, current, id);
            return id;
        }
    }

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
        return Find(panel) != null;
    }

    public string? Find(string panel)
    {
        var all = Arrangement;
        return all.Has(panel) ? panel : Meant(all, panel, out _) is var id && all.Has(id) ? id : null;
    }

    public JsonElement? StateOf(string panel)
    {
        var all = Arrangement;
        return all.States.TryGetValue(panel, out var state) || all.States.TryGetValue(Meant(all, panel, out _), out state) ? state : null;
    }

    public JsonElement? NoteOf(string panel)
    {
        Settle();
        var workspace = CurrentId;
        return _state.Notes.GetValueOrDefault(workspace)?.TryGetValue(panel, out var note) == true
               || DefinitionOf(workspace).Notes.TryGetValue(panel, out note) ? note : null;
    }

    public void Note(string panel, JsonElement? note)
    {
        Settle();
        var workspace = CurrentId;
        var notes = _state.Notes.GetValueOrDefault(workspace) ?? ImmutableDictionary<string, JsonElement>.Empty;
        // A clone, because the document it comes from may not live as long.
        notes = note is { } some ? notes.SetItem(panel, some.Clone()) : notes.Remove(panel);
        _state = _state with { Notes = _state.Notes.SetItem(workspace, notes) };
        _noted = Stopwatch.GetTimestamp();
    }

    public void Dispose()
    {
        if (_noted != null)
        {
            Write();
        }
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
            ? Keep(_state with { Working = _state.Working.Remove(workspace.Id), Notes = _state.Notes.Remove(workspace.Id) }, $"{by} reset the layout of {workspace.Title}.",
                $"the reset of {workspace.Title}")
            : null;
    }

    public LayoutChange? ResetViews(string by)
    {
        var (all, home) = (Arrangement, DefinitionOf(CurrentId));
        string[] wanted = [.. PanelTree.PanelsOf(home.Main).Where(panel => IsAmong(home, panel))];
        string[] now = [.. PanelTree.PanelsOf(all).Where(panel => IsAmong(all, panel))];
        // One that has another place at home, such as the list of objects, goes back there. Others are closed.
        string[] astray = [.. now.Where(panel => !IsView(panel) && !wanted.Contains(panel))];
        var closed = astray.Where(panel => !home.Has(panel)).Select(panel => KeyValuePair.Create(panel, PanelTree.SpotOf(all, panel)!)).ToList();
        var next = PanelTree.WithViews(all, PanelTree.Only(home.Main, wanted), now);
        foreach (var panel in astray.Where(home.Has))
        {
            next = PanelTree.With(next, panel, PanelTree.SpotOf(home, panel)!);
        }

        next = next with
        {
            AmongViews = home.AmongViews,
            Instead = next.Instead.Where(one => !now.Contains(one.Key)).ToDictionary(),
            Closed = next.Closed.Where(one => !wanted.Contains(one.Key) && !IsView(one.Key)).Concat(home.Closed.Where(one => IsView(one.Key))).Concat(closed)
                .DistinctBy(one => one.Key).ToDictionary(),
            States = next.States.Where(one => !IsView(one.Key)).Concat(home.States.Where(one => IsView(one.Key))).ToDictionary()
        };
        if (PanelTree.IsAlike(all, next, true) && PanelTree.HasSameSizes(all.Main, next.Main) && wanted.All(panel => IsSame(StateOf(all, panel), StateOf(next, panel))))
        {
            ShowAlone(null); // They may only be behind the one that fills their space.
            return null;
        }

        return Keep(With(next), $"{by} brought back {ViewsAtHome}.", $"bringing back {ViewsAtHome}");
    }

    /// <summary>How many views this workspace begins with, in words.</summary>
    internal int ViewsAtHomeCount => DefinitionOf(CurrentId) is var home ? PanelTree.PanelsOf(home.Main).Count(IsView) : 0;

    private string ViewsAtHome => ViewsAtHomeCount switch { 1 => "the one view", 4 => "the four views", var count => $"the {count} views" };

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
        // What the copies know belongs to it, such as where the cameras are.
        arrangement = arrangement with
        {
            Notes = PanelTree.PanelsOf(arrangement).Concat(arrangement.Closed.Keys).Distinct().Select(panel => (panel, note: NoteOf(panel)))
                .Where(one => one.note != null).ToDictionary(one => one.panel, one => one.note!.Value)
        };
        // Removed first, so that another spelling of the same name replaces the old one too.
        return Keep(new PanelLayoutState(name, _state.Working.Remove(name), _state.Saved.Remove(name).Add(name, arrangement)) { Notes = _state.Notes.Remove(name) },
            $"{by} saved the workspace {name}.", $"saving {name}");
    }

    public LayoutChange? Delete(string workspace, string by)
    {
        var unwanted = Need(workspace);
        return unwanted.IsBuiltIn
            ? throw new PanelException($"{unwanted.Title} comes with Fluint and cannot be deleted.")
            : Keep(new PanelLayoutState(IsCurrent(unwanted) ? null : _state.Current, _state.Working.Remove(unwanted.Id), _state.Saved.Remove(unwanted.Id)) { Notes = _state.Notes.Remove(unwanted.Id) },
                $"{by} deleted the workspace {unwanted.Title}.", $"deleting {unwanted.Title}");
    }

    public LayoutChange? Open(string panel, string by)
    {
        var all = Arrangement;
        panel = Meant(all, panel, out var state);
        all = With(all, panel, state);
        var title = TitleOf(all, panel);
        if (PanelTree.TabsOf(all, panel) is { } tabs)
        {
            EndOnlyViews();
            return PanelTree.FrontOf(tabs) == panel ? null
                : Keep(With(PanelTree.Front(all, panel)), $"{by} brought {title} to the front.", $"showing {title}");
        }

        if (!IsKnown(panel))
        {
            throw Missing(panel);
        }

        return Keep(With(PanelTree.With(all, panel, SpotFor(all, panel))), $"{by} opened {title}.", $"opening {title}");
    }

    // Where a panel that is closed comes back to.
    private PanelSpot SpotFor(PanelArrangement all, string panel)
    {
        var definition = DefinitionOf(CurrentId);
        // A place beside panels that are all closed is none, so then the next best counts.
        return ((PanelSpot?[])[all.Closed.GetValueOrDefault(panel), PanelTree.SpotOf(definition, panel), definition.Closed.GetValueOrDefault(panel)])
            .FirstOrDefault(spot => spot != null && (spot.Beside == null || spot.Beside.Any(all.Has)))
               ?? (IsView(panel) && Used(all).FirstOrDefault(IsView) is { } view ? new PanelSpot(PanelSide.Right, [view]) : new PanelSpot(PanelSide.Right, null, ShareOfControls));
    }

    public LayoutChange? OpenBeside(string panel, string view, string by)
    {
        var all = Arrangement;
        (panel, view) = (Meant(all, panel, out var state), Meant(all, view, out var viewState));
        all = With(With(all, panel, state), view, viewState);
        if (Arrangement.Has(panel) || panel == view)
        {
            return Open(panel, by);
        }

        if (!IsKnown(panel))
        {
            throw Missing(panel);
        }

        // Somewhere else than where this method puts it, so that is where the person wants it.
        if (all.Closed.GetValueOrDefault(panel) is { } spot && !(spot.Side == PanelSide.Left && spot.Beside?.Contains(view) == true))
        {
            return Open(panel, by);
        }

        if (!all.Has(view) && !IsKnown(view))
        {
            throw Missing(view);
        }

        var title = TitleOf(all, panel);
        return Keep(With(PanelTree.WithBeside(all, panel, view, IsView, PanelTree.SpotOf(DefinitionOf(CurrentId), view))), $"{by} opened {title}.", $"opening {title}");
    }

    public LayoutChange? Close(string panel, string by)
    {
        var all = Arrangement;
        panel = Meant(all, panel, out _);
        if (PanelTree.SpotOf(all, panel) is not { } spot)
        {
            return IsKnown(panel) ? null : throw Missing(panel);
        }

        var without = all.Instead.ContainsKey(panel) ? PanelTree.WithoutBeside(all, panel) : PanelTree.Without(all, panel);
        var closed = without.Closed.Where(other => other.Key != panel).Append(new KeyValuePair<string, PanelSpot>(panel, spot)).ToDictionary();
        // Beside the one view that was left for it is no place that somebody chose.
        if (all.Instead.GetValueOrDefault(panel) is { } instead && spot.Side == PanelSide.Left && spot.Beside?.Contains(instead.View) == true)
        {
            closed.Remove(panel);
        }

        // Where it would come anyway is nobody's choice either: with other panels open, the workspace may have a better place for it.
        var forgotten = without with { Closed = closed.Where(other => other.Key != panel).ToDictionary() };
        if (!AllowsCopies(PanelId.PanelOf(panel)))
        {
            var again = PanelTree.With(forgotten, panel, SpotFor(forgotten, panel));
            if (PanelTree.IsAlike(all, again, false) && MathF.Abs(PanelTree.SpotOf(again, panel)!.Share - spot.Share) < 0.01f)
            {
                closed.Remove(panel);
            }
        }

        return Keep(With(Guard(all, without) with { Closed = closed }), $"{by} closed {TitleOf(panel)}.", $"closing {TitleOf(panel)}");
    }

    public LayoutChange? Move(string panel, PanelSide side, string? beside, string by)
    {
        var all = Arrangement;
        panel = Meant(all, panel, out var state);
        beside = beside == null ? null : Meant(all, beside, out _);
        if (!all.Has(panel) && !IsKnown(panel))
        {
            throw Missing(panel);
        }

        all = With(all, panel, state);
        var title = TitleOf(all, panel);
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
        next = Guard(all, next);
        return Keep(With(next with { AmongViews = AmongAfter(next, panel) }), $"{by} moved {title} {place}.", $"moving {title}");
    }

    public LayoutChange Undo(string by)
    {
        if (_history.Count == 0)
        {
            throw new PanelException("There is no change of the layout to take back.");
        }

        var (before, what) = _history[^1];
        _history.RemoveAt(_history.Count - 1);
        // Where a camera is was no change of the layout, so it stays where it is now.
        Set(before with { Notes = _state.Notes });
        return Tell(new LayoutChange($"{by} took back {what}.", true));
    }

    public void Draw(PanelFrame frame)
    {
        _dock.Draw(frame);
        if (_noted is { } noted && Stopwatch.GetElapsedTime(noted) > NoteDelay)
        {
            Write();
        }
    }

    public LayoutChange? Show(string place, string panel, string by)
    {
        var all = Arrangement;
        place = Placed(all, place);
        var wanted = PanelId.Parse(_host.FormerIds.GetValueOrDefault(panel, panel));
        var shows = PanelNames.VariantOf(_host, wanted);
        if (wanted.Variant != null && shows == null)
        {
            throw Missing(panel);
        }

        // The same panel with something else in it stays the copy it is, so that whoever looks for it finds it.
        if (wanted.Panel == PanelId.PanelOf(place) && wanted.Number <= 1 && shows != null)
        {
            return Change(place, shows.In(StateOf(all, place)), by);
        }

        var id = wanted.Number > 1 || !AllowsCopies(wanted.Panel) ? wanted.Copy : Unused(all, wanted.Panel, shows);
        if (!IsKnown(id))
        {
            throw Missing(panel);
        }

        if (id == place || PanelTree.TabsOf(all, place)!.Panels.Contains(id))
        {
            return Open(id, by);
        }

        var isAmong = IsAmong(all, place);
        all = With(all, id, shows?.In(StateOf(all, id)));
        var (old, title) = (TitleOf(all, place), TitleOf(all, id));
        var next = Guard(all, PanelTree.InPlaceOf(PanelTree.Without(all, id), place, id));
        next = next with
        {
            Closed = next.Closed.Where(one => one.Key != id && one.Key != place).Append(KeyValuePair.Create(place, new PanelSpot(PanelSide.Tab, [id]))).ToDictionary(),
            Instead = next.Instead.Where(one => one.Key != place).ToDictionary(),
            AmongViews = [.. next.AmongViews.Where(other => other != place && other != id), .. isAmong && !IsView(id) ? new[] { id } : []]
        };
        return Keep(With(next), $"{by} put {title} in the place of {old}.", $"putting {title} there");
    }

    public LayoutChange? Change(string panel, JsonElement state, string by)
    {
        var all = Arrangement;
        panel = Placed(all, panel);
        if (IsSame(StateOf(all, panel), state))
        {
            return null;
        }

        var next = With(all, panel, state.Clone());
        var (old, title) = (TitleOf(all, panel), TitleOf(next, panel));
        return Keep(With(next), old == title ? $"{by} changed {title}." : $"{by} changed {old} to {title}.", old == title ? $"changing {title}" : $"changing {old} to {title}");
    }

    public LayoutChange? Split(string place, PanelSide side, string? panel, string by)
    {
        if (side is PanelSide.Tab or PanelSide.Float)
        {
            throw new PanelException("A place is divided to the left, to the right, above or below.");
        }

        var all = Arrangement;
        place = Placed(all, place);
        var next = all;
        string id;
        if (panel != null)
        {
            var wanted = PanelId.Parse(_host.FormerIds.GetValueOrDefault(panel, panel));
            var shows = PanelNames.VariantOf(_host, wanted);
            if (wanted.Variant != null && shows == null)
            {
                throw Missing(panel);
            }

            id = AllowsCopies(wanted.Panel) ? Unused(all, wanted.Panel, shows) : wanted.Copy;
            if (!IsKnown(id))
            {
                throw Missing(panel);
            }

            if (id == place)
            {
                throw new PanelException($"{TitleOf(all, id)} can only be open once, and is there already. Say what else the new half shows.");
            }

            next = PanelTree.Without(With(all, id, shows?.In(StateOf(all, id))), id);
        }
        else
        {
            var from = AllowsCopies(PanelId.PanelOf(place)) ? place
                : Used(all).FirstOrDefault(other => IsView(other) && AllowsCopies(PanelId.PanelOf(other)))
                  ?? throw new PanelException($"{TitleOf(all, place)} can only be open once. Say what the new half shows.");
            id = PanelNames.Free(PanelId.PanelOf(from), Taken(all));
            next = With(all, id, StateOf(all, from));
            Note(id, NoteOf(from));
        }

        var isAmong = IsAmong(all, place) && !IsView(id);
        next = Guard(all, PanelTree.With(next, id, new PanelSpot(side, [place])));
        next = next with { AmongViews = [.. next.AmongViews.Where(other => other != id), .. isAmong ? new[] { id } : []] };
        var old = TitleOf(all, place);
        return Keep(With(next), $"{by} put {TitleOf(next, id)} {(side switch { PanelSide.Left => "to the left of", PanelSide.Right => "to the right of", PanelSide.Above => "above", _ => "below" })} {old}.",
            $"dividing {old}");
    }

    public void ShowAlone(string? panel)
    {
        var next = panel == null ? null : Placed(Arrangement, panel);
        if (next != Alone)
        {
            Alone = next;
            Version++;
        }
    }

    /// <summary>The mouse is in this panel, so of several copies this is the one that is meant.</summary>
    internal void Use(string panel)
    {
        if (_used.Count == 0 || _used[^1] != panel)
        {
            _used.Remove(panel);
            _used.Add(panel);
        }
    }

    /// <summary>Whether it is the only one that is not in a window of its own, so that it has to stay.</summary>
    internal bool IsOnly(string panel)
    {
        return Arrangement.Main is PanelTabs { Panels: [var only] } && only == panel;
    }

    /// <summary>Tells the person why something they wanted was not done.</summary>
    internal void Refuse(string reason)
    {
        LastChange = new LayoutChange(reason, true);
    }

    /// <summary>Whether a panel has its place in the part that belongs to the views.</summary>
    internal bool IsAmong(PanelArrangement all, string panel)
    {
        return IsView(panel) || all.AmongViews.Contains(panel);
    }

    /// <summary>What a panel is called, also when its module is gone.</summary>
    internal string TitleOf(string panel)
    {
        return TitleOf(panel, _host.Find(panel));
    }

    // In an arrangement that is not on the screen yet, or not any more.
    private string TitleOf(PanelArrangement all, string panel)
    {
        return StateOf(all, panel) is { } state && _host.Find(PanelId.PanelOf(panel)) is { } found
            ? found.Variants.FirstOrDefault(variant => variant.IsIn(state))?.Title ?? TitleOf(panel) : TitleOf(panel);
    }

    internal string TitleOf(string panel, PanelInfo? found)
    {
        return found == null ? _titles.GetValueOrDefault(panel, panel) : _titles[panel] = found.Title;
    }

    internal bool IsView(string panel)
    {
        return _host.Find(panel)?.IsView == true;
    }

    /// <summary>The person did something with the mouse, and it is on the screen already.</summary>
    /// <param name="next">Where the screen has everything.</param>
    /// <param name="moved">The panel that is somewhere else, or null when only sizes changed.</param>
    /// <returns>False when that cannot be, and it has to go back.</returns>
    internal bool Follow(PanelArrangement next, string? moved)
    {
        var all = Arrangement;
        next = all with { Main = next.Main, Floating = next.Floating };
        if (moved == null)
        {
            Remember("changing sizes");
            Set(With(next));
            return true;
        }

        if (next.Main == null)
        {
            return false;
        }

        Keep(With(next with { AmongViews = AmongAfter(next, moved) }), $"{Person} moved {TitleOf(moved)}.", $"moving {TitleOf(moved)}");
        return true;
    }

    /// <summary>Sizes that follow from the size of the window, or another tab in front. Nobody would want to undo that.</summary>
    internal void Adopt(PanelArrangement next, bool save)
    {
        _state = With(Arrangement with { Main = next.Main, Floating = next.Floating });
        if (save)
        {
            Version++;
            Write();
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
        var before = ArrangementOf(CurrentId);
        _state = next;
        if (!PanelTree.HasSamePlaces(before, ArrangementOf(CurrentId)))
        {
            Alone = null;
        }

        Version++;
        EndOnlyViews();
        Write();
    }

    private void Write()
    {
        _noted = null;
        _store.Write(_state);
    }

    // Names of earlier versions can be read only when the module that had them is loaded, so again whenever one comes.
    private void Settle()
    {
        var names = _host.FormerIds;
        if (ReferenceEquals(_names, names))
        {
            return;
        }

        _names = names;
        _builtIn.Clear();
        _state = InToday(_state);
        for (var i = 0; i < _history.Count; i++)
        {
            _history[i] = _history[i] with { Before = InToday(_history[i].Before) };
        }

        return;

        PanelLayoutState InToday(PanelLayoutState state)
        {
            foreach (var (name, all) in state.Working)
            {
                state = PanelNames.Settled(all, _host) is var settled && ReferenceEquals(settled, all) ? state : state with { Working = state.Working.SetItem(name, settled) };
            }

            foreach (var (name, all) in state.Saved)
            {
                state = PanelNames.Settled(all, _host) is var settled && ReferenceEquals(settled, all) ? state : state with { Saved = state.Saved.SetItem(name, settled) };
            }

            return state;
        }
    }

    // The copy that is meant by a name, whether or not it is open, and what it has to show when it opens with this name.
    private string Meant(PanelArrangement all, string name, out JsonElement? state)
    {
        state = null;
        if (all.Has(name))
        {
            return name;
        }

        var id = PanelId.Parse(_host.FormerIds.GetValueOrDefault(name, name));
        if (id.Variant == null)
        {
            return id.Copy;
        }

        if (PanelNames.VariantOf(_host, id) is not { } shows)
        {
            throw Missing(name);
        }

        if (id.Number > 0 && shows.IsIn(StateOf(all, id.Copy)))
        {
            return id.Copy;
        }

        if (Used(all).FirstOrDefault(panel => PanelId.PanelOf(panel) == id.Panel && shows.IsIn(StateOf(all, panel))) is { } open)
        {
            return open;
        }

        var copy = AllowsCopies(id.Panel) ? Unused(all, id.Panel, shows) : id.Panel;
        state = shows.In(StateOf(all, copy));
        return copy;
    }

    // All open panels, the one that the mouse was in last first.
    private IEnumerable<string> Used(PanelArrangement all)
    {
        return PanelTree.PanelsOf(all).OrderByDescending(_used.IndexOf);
    }

    // A copy that is not open: the last one that was closed while it showed the same, or else a new one.
    private string Unused(PanelArrangement all, string panel, PanelVariant? shows)
    {
        return all.Closed.Keys.LastOrDefault(copy => PanelId.PanelOf(copy) == panel && (shows == null || shows.IsIn(StateOf(all, copy)))) ?? PanelNames.Free(panel, Taken(all));
    }

    private static HashSet<string> Taken(PanelArrangement all)
    {
        return [.. PanelNames.Everywhere(all)];
    }

    private bool AllowsCopies(string panel)
    {
        return _host.Find(panel)?.AllowsCopies == true;
    }

    // What lies over the others has no place among them.
    private bool IsKnown(string panel)
    {
        return _host.Find(panel) is { IsOverlay: false };
    }

    private string Placed(PanelArrangement all, string panel)
    {
        var id = Meant(all, panel, out _);
        return all.Has(id) ? id : throw (IsKnown(id) ? new PanelException($"{TitleOf(id)} is not open.") : Missing(panel));
    }

    // Among the views is whatever has nothing but views, and what is among them, next to it.
    private IReadOnlyList<string> AmongAfter(PanelArrangement next, string moved)
    {
        string[] others = [.. next.AmongViews.Where(panel => panel != moved)];
        return !IsView(moved) && next.AmongViews.Contains(moved) && PanelTree.SpotOf(next, moved) is { Beside: { Count: > 0 } beside }
               && beside.All(panel => IsAmong(next, panel)) ? [.. others, moved] : others;
    }

    private static JsonElement? StateOf(PanelArrangement all, string panel)
    {
        return all.States.TryGetValue(panel, out var state) ? state : null;
    }

    private static PanelArrangement With(PanelArrangement all, string panel, JsonElement? state)
    {
        return state is not { } some ? all : all with { States = all.States.Where(one => one.Key != panel).Append(KeyValuePair.Create(panel, some)).ToDictionary() };
    }

    private static bool IsSame(JsonElement? one, JsonElement? other)
    {
        return one is { } a && other is { } b ? JsonElement.DeepEquals(a, b) : one == null && other == null;
    }

    private static PanelArrangement Guard(PanelArrangement all, PanelArrangement next)
    {
        return next.Main == null && all.Main != null ? throw new PanelException("At least one panel stays.") : next;
    }

    // Copies are cheap to make, so those that are closed would pile up. What nobody can open again needs no state.
    private static PanelArrangement Tidy(PanelArrangement all)
    {
        var old = all.Closed.Keys.Where(id => PanelId.Parse(id).Number > 1).GroupBy(PanelId.PanelOf).SelectMany(copies => copies.SkipLast(MostClosed)).ToHashSet();
        all = old.Count == 0 ? all : all with { Closed = all.Closed.Where(one => !old.Contains(one.Key)).ToDictionary() };
        var there = Taken(all);
        return all with
        {
            States = all.States.Keys.All(there.Contains) ? all.States : all.States.Where(one => there.Contains(one.Key)).ToDictionary(),
            AmongViews = all.AmongViews.All(all.Has) ? all.AmongViews : [.. all.AmongViews.Where(all.Has)]
        };
    }

    private LayoutChange Tell(LayoutChange change)
    {
        _logger?.Information("[{0}] {1}", "Panels", change.IsUndo ? change.Text : $"{change.Text} The command layout-undo takes it back.");
        return LastChange = change;
    }

    private PanelLayoutState With(PanelArrangement arrangement)
    {
        return _state with { Working = _state.Working.SetItem(CurrentId, Tidy(arrangement)) };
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
            arrangement = PanelNames.Settled(PanelTree.Repaired(all.FirstOrDefault(one => one.Id == workspace)?.Arrangement) ?? new PanelArrangement(null), _host);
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
        return new PanelException($"There is no panel \"{panel}\". There are: {string.Join(", ", _host.Panels.Where(known => !known.IsOverlay).Select(known => known.Id))}.");
    }

    private static bool Same(string? one, string? other)
    {
        return string.Equals(one, other, StringComparison.OrdinalIgnoreCase);
    }
}
