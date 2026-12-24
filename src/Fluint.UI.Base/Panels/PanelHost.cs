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
    }

    public IReadOnlyList<PanelInfo> Panels => [.. _panels.Value.Select(InfoOf)];

    public PanelDrag? Dragged => _hand.Item;

    public string? Keyboard => _hand.Keyboard;

    /// <summary>For the overlays, which borrow the keyboard and give it back.</summary>
    internal PanelHand Hand => _hand;

    public void Draw(string panel, GestureSnapshot fingers = default)
    {
        Draw(panel, fingers, false);
    }

    /// <param name="panel">The id of the panel.</param>
    /// <param name="fingers">What happens on the touchpad in this frame.</param>
    /// <param name="isFree">Whether the window becomes as wide as what is in it, so that a line never has to break.</param>
    internal void Draw(string panel, GestureSnapshot fingers, bool isFree)
    {
        _hand.Begin(_theme.Current);
        var ui = UiFor(panel, panel, fingers);
        ui.IsFree = isFree;
        if (Find(panel) is not { } found)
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

    public PanelContent Read(string panel)
    {
        var found = Need(panel);
        var reader = new PanelReader(panel, _language);
        if (!Run(found, reader))
        {
            // It failed just now. Read the problem instead.
            Explain(found, reader = new PanelReader(panel, _language));
        }

        return new PanelContent(InfoOf(found), reader.Controls);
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
        return new ImGuiPanelUi(id, _theme.Current, _language, memory, _hand, () => _packet.GetSingleton<IGraphicsDevice>().IsTextureOriginBottomLeft, fingers);
    }

    private PanelContent Use(string panel, PanelInput input)
    {
        var found = Need(panel);
        var reader = new PanelReader(panel, _language, input);
        if (!Run(found, reader))
        {
            throw new PanelException($"The panel \"{panel}\" failed, so this may be half done. {ProblemOf(found)}");
        }

        return reader.Refusal is { } refusal ? throw new PanelException(refusal) : Read(panel);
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

    private PanelInfo InfoOf(Found found)
    {
        string? title = null;
        var (isView, isTall) = (false, false);
        try
        {
            (title, isView, isTall) = (found.Panels[0].Title, found.Panels[0].IsView, found.Panels[0].IsTallWhileTyping);
        }
        catch (Exception exception)
        {
            StateOf(found).Problem ??= $"{exception.GetType().Name}: {exception.Message}";
        }

        return new PanelInfo(found.Id, title ?? found.Id, ProblemOf(found), isView, found.Panels[0] is IPanelOverlay, isTall);
    }

    private Found? Find(string panel)
    {
        return _panels.Value.FirstOrDefault(found => found.Id == panel);
    }

    private Found Need(string panel)
    {
        return Find(panel) ?? throw new PanelException(
            $"There is no panel \"{panel}\". There are: {string.Join(", ", _panels.Value.Select(found => found.Id))}.");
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
