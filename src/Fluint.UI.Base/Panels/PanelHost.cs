//
// PanelHost.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Input;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.UI.Base.Panels;

/// <inheritdoc cref="IPanelHost" />
public sealed class PanelHost : IPanelHost
{
    private readonly InstancedView<IReadOnlyDictionary<string, string>> _formerIds;
    private readonly PanelHand _hand = new();
    private readonly ILocalizationManager _language;
    private readonly ILogger _logger;
    private readonly Dictionary<string, PanelMemory> _memories = new(StringComparer.Ordinal);
    private readonly ModulePacket _packet;
    private readonly InstancedView<IReadOnlyList<Found>> _panels;
    private readonly Dictionary<string, State> _states = new(StringComparer.Ordinal);
    private readonly ITheme _theme;

    public PanelHost(ModulePacket packet, ITheme theme, ILocalizationManager language, ILogger logger)
    {
        (_packet, _theme, _language, _logger) = (packet, theme, language, logger);
        _panels = packet.ViewInstances<IReadOnlyList<Found>>(modules =>
        [
            .. modules.OfType<IEditorPanel>().GroupBy(IdOf, StringComparer.Ordinal)
                .Select(same => new Found(same.Key, [.. same])).OrderBy(panel => panel.Id, StringComparer.Ordinal)
        ]);
        _formerIds = packet.ViewInstances<IReadOnlyDictionary<string, string>>(modules =>
        {
            var all = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (former, now) in modules.OfType<IEditorPanel>().SelectMany(FormerIdsOf))
            {
                all.TryAdd(former, now);
            }

            return all;
        });
    }

    public IReadOnlyList<PanelInfo> Panels => [.. _panels.Value.Select(found => InfoOf(found))];

    public IReadOnlyDictionary<string, string> FormerIds => _formerIds.Value;

    public PanelDrag? Dragged => _hand.Item;

    public string? Keyboard => _hand.Keyboard;

    public PanelInfo? Find(string panel)
    {
        return CopyOf(panel) is { } copy && FoundOf(copy) is { } found ? InfoOf(found, copy) : null;
    }

    /// <summary>For the overlays, which borrow the keyboard and give it back.</summary>
    internal PanelHand Hand => _hand;

    /// <summary>What a panel on the screen remembers, or null when it was not drawn yet.</summary>
    internal PanelMemory? MemoryOf(string panel)
    {
        return _memories.GetValueOrDefault(panel);
    }

    public void Draw(string panel, GestureSnapshot fingers = default)
    {
        Draw(panel, fingers, null);
    }

    /// <param name="panel">The id of the panel.</param>
    /// <param name="fingers">What happens on the touchpad in this frame.</param>
    /// <param name="widest">See <see cref="ImGuiPanelUi.Widest" />.</param>
    internal void Draw(string panel, GestureSnapshot fingers, float? widest)
    {
        Draw(panel, fingers, widest, false);
    }

    /// <summary>Draws a panel whose canvas is over everything else on the screen.</summary>
    internal void DrawOver(string panel)
    {
        Draw(panel, default, null, true);
    }

    private void Draw(string panel, GestureSnapshot fingers, float? widest, bool isOver)
    {
        _hand.Begin(_theme.Current);
        var ui = UiFor(panel, panel, fingers);
        (ui.Widest, ui.IsOver) = (widest, isOver);
        if (FoundOf(panel) is not { } found)
        {
            // Its module was removed a moment ago. Whoever arranges the panels will notice on the next frame.
            ui.Text(_language.Fetch("panel.missing", "This panel is not there any more."), ThemeColor.Muted);
            return;
        }

        ui.Begin();
        try
        {
            if (!Run(found, ui))
            {
                // What it drew until it failed stays above. The next frame shows only the problem.
                Explain(found, UiFor(panel, $"{panel}/problem"));
            }
        }
        finally
        {
            ui.End();
        }
    }

    public IWheelKeys? WheelKeys
    {
        get;
        set;
    }

    public WheelContent WheelOf(string panel)
    {
        if (CopyOf(panel) is not { } copy || FoundOf(copy) is not { Panels: [var one] } found || ProblemOf(found) != null)
        {
            return WheelContent.Empty;
        }

        try
        {
            return one.WheelOf(copy) is { } offer ? new WheelContent(offer, WheelKeys) : WheelContent.Empty;
        }
        catch (Exception exception)
        {
            _logger.Error("The wheel of the panel {0} failed: {1}", copy, exception.ToString());
            return WheelContent.Empty;
        }
    }

    public Func<bool, IReadOnlyList<PanelAction>>? WindowActions
    {
        get;
        set;
    }

    public IReadOnlyList<PanelAction> ActionsOf(string panel)
    {
        var own = OwnActionsOf(panel);
        var all = own.Concat(WindowActions?.Invoke(own.Count > 0 || Keyboard == panel) ?? []).DistinctBy(action => action.Id).ToList();
        var content = WheelOf(panel);
        KeyStroke[] first = WheelKeys?.WheelKey is { } key ? [key] : [];
        foreach (var (slice, letters) in content.Ways())
        {
            KeyStroke[] way = [.. first, .. letters.Select(letter => KeyStroke.Of(letter))];
            var at = slice.Action == null ? -1 : all.FindIndex(action => action.Binding == slice.Action && action.OnWheel.Count == 0);
            if (at >= 0)
            {
                var known = all[at];
                all[at] = known with
                {
                    // What stands below the ring is always there. A slice has less room for its name than a menu.
                    Run = slice.Run, OnWheel = way, IsForNow = known.IsForNow || !IsAside(slice), Short = slice.Title, Problem = slice.Problem, OtherWords = string.Join(' ', new[] { known.OtherWords, slice.Title, slice.OtherWords }.Where(words => !string.IsNullOrEmpty(words)))
                };
                continue;
            }

            // "Oak" alone says nothing outside of the wheel.
            var parent = slice.Behind == null ? null : content.First.First(other => other.Id == slice.Behind);
            all.Add(new PanelAction($"wheel.{(parent == null ? "" : $"{parent.Id}.")}{slice.Id}", slice.IsSet != null && parent != null ? $"{parent.Title}: {slice.Title}" : slice.Title, slice.Run)
            {
                Binding = slice.Action, Keys = slice.Action is { } does ? WheelKeys?.KeysOf(does) ?? [] : [], OnWheel = way, IsForNow = !IsAside(slice), Short = slice.Title, Place = parent?.Title, OtherWords = slice.OtherWords, Problem = slice.Problem
            });
        }

        return all;

        bool IsAside(WheelSlice slice)
        {
            return slice.IsAside || content.First.Any(other => other.Id == slice.Behind && other.IsAside);
        }
    }

    private IReadOnlyList<PanelAction> OwnActionsOf(string panel)
    {
        if (CopyOf(panel) is not { } copy || FoundOf(copy) is not { Panels: [var one] } found || ProblemOf(found) != null)
        {
            return [];
        }

        try
        {
            return one.ActionsOf(copy);
        }
        catch (Exception exception)
        {
            _logger.Error("The keys of the panel {0} failed: {1}", copy, exception.ToString());
            return [];
        }
    }

    public PanelContent Read(string panel)
    {
        var (found, copy) = Need(panel);
        var reader = new PanelReader(copy, _language, Layout);
        if (!Run(found, reader))
        {
            // It failed just now. Read the problem instead.
            Explain(found, reader = new PanelReader(copy, _language, Layout));
        }

        return new PanelContent(InfoOf(found, copy), reader.Controls);
    }

    public PanelContent Set(string panel, string control, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Use(panel, new PanelInput(control, value));
    }

    public PanelContent Press(string panel, string control, RowAction action = RowAction.Select)
    {
        return action == RowAction.None
            ? throw new PanelException("None is not something that can be done to a row.")
            : Use(panel, new PanelInput(control, null, action));
    }

    public PanelContent Drop(string fromPanel, string fromControl, string toPanel, string toControl, Vector2? position = null)
    {
        Need(toPanel);
        var from = Read(fromPanel).Controls.FirstOrDefault(control => control.Id == fromControl)
                   ?? throw new PanelException($"There is no control \"{fromControl}\" in the panel \"{fromPanel}\" now. Read the panel again.");
        return from switch
        {
            { Offers: null } => throw Refused("There is nothing to pick up."),
            { IsPersonOnly: true } => throw Refused("Only the person at the screen can use it. Ask them."),
            { IsEnabled: false } => throw Refused("It is disabled now."),
            _ => Use(toPanel, new PanelInput(toControl, null, Drop: new PanelDrop(from.Offers, position)))
        };

        PanelException Refused(string reason)
        {
            return new PanelException($"\"{fromControl}\" in the panel \"{fromPanel}\": {reason}");
        }
    }

    private ImGuiPanelUi UiFor(string panel, string id, GestureSnapshot fingers = default)
    {
        if (!_memories.TryGetValue(panel, out var memory))
        {
            _memories[panel] = memory = new PanelMemory();
        }

        // Asked for when a picture is drawn and not before: commands can read panels in a program without a graphics card.
        return new ImGuiPanelUi(id, _theme.Current, _language, memory, _hand, Layout, () => _packet.GetSingleton<IGraphicsDevice>().IsTextureOriginBottomLeft, fingers);
    }

    private PanelContent Use(string panel, PanelInput input)
    {
        var (found, copy) = Need(panel);
        var reader = new PanelReader(copy, _language, Layout, input);
        if (!Run(found, reader))
        {
            throw new PanelException($"The panel \"{panel}\" failed, so this may be half done. {ProblemOf(found)}");
        }

        return reader.Refusal is { } refusal ? throw new PanelException(refusal) : Read(copy);
    }

    // Lets the panel draw itself, or its problem when it has one. False when it failed just now.
    private bool Run(Found found, IPanelUi ui)
    {
        if (ProblemOf(found) != null)
        {
            Explain(found, ui);
            return true;
        }

        var state = StateOf(found);
        if (state.IsRunning)
        {
            // Without this, a panel that reads itself would end the whole program with a stack overflow.
            throw new PanelException($"The panel \"{found.Id}\" cannot be used while it is being drawn.");
        }

        state.IsRunning = true;
        try
        {
            found.Panels[0].Draw(ui);
            return true;
        }
        catch (Exception exception)
        {
            // Only text is kept: an exception knows the methods it came through, and would hold a replaced module in memory.
            state.Problem = exception is PanelException ? exception.Message : $"{exception.GetType().Name}: {exception.Message}";
            _logger.Error("The panel {0} failed: {1}", found.Id, exception.ToString());
            return false;
        }
        finally
        {
            state.IsRunning = false;
        }
    }

    // The same controls as everywhere, so an agent can read the problem and try again too.
    private void Explain(Found found, IPanelUi ui)
    {
        ui.Text(ProblemOf(found)!, ThemeColor.Problem);
        if (found.Panels.Length == 1 && ui.Button("retry", _language.Fetch("panel.retry", "Try again")))
        {
            StateOf(found).Problem = null;
        }
    }

    private string? ProblemOf(Found found)
    {
        return found.Panels.Length == 1
            ? StateOf(found).Problem
            : $"{found.Panels.Length} panels have the id \"{found.Id}\": {string.Join(", ", found.Panels.Select(panel => panel.GetType().FullName))}.";
    }

    private State StateOf(Found found)
    {
        // A new version of a panel starts without the problem of the old one.
        if (!_states.TryGetValue(found.Id, out var state) || !state.Of.TryGetTarget(out var panel) || !ReferenceEquals(panel, found.Panels[0]))
        {
            _states[found.Id] = state = new State(new WeakReference<IEditorPanel>(found.Panels[0]));
        }

        return state;
    }

    // Without a copy it is about the panel itself, which the layout may ask for while it is being read.
    private PanelInfo InfoOf(Found found, string? copy = null)
    {
        string? title = null;
        var (isView, allowsCopies, isTall) = (false, false, false);
        IReadOnlyList<PanelVariant> variants = [];
        try
        {
            var panel = found.Panels[0];
            (isView, allowsCopies, variants, isTall) = (panel.IsView, panel.AllowsCopies, panel.Variants, panel.IsTallWhileTyping);
            title = copy != null && (allowsCopies || variants.Count > 0) && Layout()?.StateOf(copy) is { } state ? panel.TitleOf(state) : panel.Title;
        }
        catch (Exception exception)
        {
            StateOf(found).Problem ??= $"{exception.GetType().Name}: {exception.Message}";
        }

        return new PanelInfo(copy ?? found.Id, title ?? found.Id, ProblemOf(found), isView, found.Panels[0] is IPanelOverlay)
        {
            AllowsCopies = allowsCopies, Variants = variants, IsTallWhileTyping = isTall
        };
    }

    // Asked for when a panel wants to know it: the layout itself needs this host to be there first.
    private IPanelLayout? Layout()
    {
        return _packet.IsRegistered(typeof(IPanelLayout)) ? _packet.GetSingleton<IPanelLayout>() : null;
    }

    // The copy that is meant. A variant is a copy only when one is open that shows it.
    private string? CopyOf(string panel)
    {
        return Layout()?.Find(panel) ?? (PanelId.Parse(FormerIds.GetValueOrDefault(panel, panel)) is { Number: > 0 } id ? id.Copy : null);
    }

    // A number is only for panels that can be open more than once.
    private Found? FoundOf(string copy)
    {
        var id = PanelId.Parse(copy);
        return _panels.Value.FirstOrDefault(found => found.Id == id.Panel && (id.Number == 1 || found.Panels[0].AllowsCopies));
    }

    private (Found, string Copy) Need(string panel)
    {
        return CopyOf(panel) is { } copy && FoundOf(copy) is { } found ? (found, copy) : throw new PanelException(
            $"There is no panel \"{panel}\". There are: {string.Join(", ", _panels.Value.Select(found => found.Id))}.");
    }

    private static IReadOnlyDictionary<string, string> FormerIdsOf(IEditorPanel panel)
    {
        try
        {
            return panel.FormerIds;
        }
        catch (Exception)
        {
            return new Dictionary<string, string>(); // It fails when it is drawn too, and is shown with its problem then.
        }
    }

    private static string IdOf(IEditorPanel panel)
    {
        try
        {
            return string.IsNullOrWhiteSpace(panel.Id) ? panel.GetType().FullName! : panel.Id;
        }
        catch (Exception)
        {
            return panel.GetType().FullName!;
        }
    }

    // More than one panel only when two have the same id, which is a mistake of their authors.
    private sealed record Found(string Id, IEditorPanel[] Panels);

    private sealed class State(WeakReference<IEditorPanel> of)
    {
        public WeakReference<IEditorPanel> Of => of;

        public string? Problem
        {
            get;
            set;
        }

        public bool IsRunning
        {
            get;
            set;
        }
    }
}
