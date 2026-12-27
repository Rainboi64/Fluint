//
// PanelOverlays.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using ImGuiNET;

namespace Fluint.UI.Base.Panels;

/// <inheritdoc cref="IPanelOverlays" />
/// <remarks>
///     The one with the keyboard is a popup of ImGui: that already closes with a click outside, and nothing below it can be hovered. The
///     others are windows that never take the keyboard. One that fills the window is an ordinary window too, so that a box and a dialog can open above it.
/// </remarks>
public sealed class PanelOverlays : IPanelOverlays
{
    // How long the last part of fading away takes, in seconds.
    private const float FadeTime = 0.5f;

    // At the left and the right of a line.
    private const float Padding = 12;

    private readonly IPanelHost _host;
    private readonly ILogger _logger;
    private readonly Dictionary<string, (string News, double Age)> _news = new(StringComparer.Ordinal);
    private readonly InstancedView<IReadOnlyList<IPanelOverlay>> _overlays;
    private readonly ITheme _theme;
    private readonly Dictionary<OverlayEdge, float> _taken = [];
    private string? _box;

    public PanelOverlays(ModulePacket packet, IPanelHost host, ITheme theme, ILogger logger)
    {
        (_host, _theme, _logger) = (host, theme, logger);
        _overlays = packet.ViewInstances<IReadOnlyList<IPanelOverlay>>(modules => [.. modules.OfType<IPanelOverlay>()]);
    }

    public bool HasKeyboard => _box != null || _overlays.Value.Any(overlay => IsOpen(overlay) && PlaceOf(overlay).HoldsInput);

    public bool HasBox => _box != null || _overlays.Value.Any(overlay => IsOpen(overlay) && PlaceOf(overlay) is { TakesKeyboard: true, Fills: false });

    public (Layer.Mathematics.Vector2 Position, Layer.Mathematics.Vector2 Size)? Lines
    {
        get;
        private set;
    }

    private PanelHand? Hand => (_host as PanelHost)?.Hand;

    public bool Has(string overlay)
    {
        return _overlays.Value.Any(known => known.Id == overlay);
    }

    public bool Toggle(string overlay)
    {
        if (_overlays.Value.FirstOrDefault(known => known.Id == overlay) is not { } found)
        {
            return false;
        }

        Try(found, () =>
        {
            if (found.IsOpen)
            {
                found.Close();
            }
            else
            {
                found.Open();
            }
        });
        return true;
    }

    public void Draw(Layer.Mathematics.Vector2 position, Layer.Mathematics.Vector2 size, bool isHeld = false, bool fades = true,
        (Layer.Mathematics.Vector2 Position, Layer.Mathematics.Vector2 Size)? free = null)
    {
        var (corner, space) = (new Vector2(position.X, position.Y), new Vector2(size.X, size.Y));
        var (lines, linesSpace) = free is var (at, room) ? (new Vector2(at.X, at.Y), new Vector2(room.X, room.Y)) : (corner, space);
        var open = _overlays.Value.Where(IsOpen).Select(overlay => (Overlay: overlay, Place: PlaceOf(overlay))).ToList();
        _taken.Clear();
        (Vector2 From, Vector2 To)? below = null;
        foreach (var (overlay, place) in open.Where(entry => entry.Place is { Fills: true, IsGlass: false }))
        {
            DrawFull(overlay, place, corner, space, isHeld);
        }

        foreach (var (overlay, place) in open.Where(entry => entry.Place is { TakesKeyboard: false, Fills: false }))
        {
            if (DrawLine(overlay, place, lines, linesSpace, isHeld, fades) is { } drawn && place.Edge == OverlayEdge.Bottom)
            {
                below = below is { } others ? (Vector2.Min(others.From, drawn.From), Vector2.Max(others.To, drawn.To)) : drawn;
            }
        }

        Lines = below is { } all ? (new Layer.Mathematics.Vector2(all.From.X, all.From.Y), new Layer.Mathematics.Vector2(all.To.X - all.From.X, all.To.Y - all.From.Y)) : null;

        foreach (var id in _news.Keys.Except(open.Select(entry => entry.Overlay.Id)).ToList())
        {
            _news.Remove(id);
        }

        // Only one can have the keyboard. The one that has it keeps it.
        var boxes = open.Where(entry => entry.Place is { TakesKeyboard: true, Fills: false }).ToList();
        var (box, where) = boxes.FirstOrDefault(entry => entry.Overlay.Id == _box) is { Overlay: not null } same ? same : boxes.FirstOrDefault();
        foreach (var (other, _) in boxes.Where(entry => entry.Overlay != box))
        {
            Try(other, other.Close);
        }

        if (_box != null && _box != box?.Id)
        {
            Shut();
        }

        if (box != null)
        {
            DrawBox(box, where, corner, space, isHeld);
        }
    }

    public void DrawGlass(Layer.Mathematics.Vector2 position, Layer.Mathematics.Vector2 size)
    {
        foreach (var overlay in _overlays.Value)
        {
            if (!IsOpen(overlay) || !PlaceOf(overlay).IsGlass)
            {
                continue;
            }

            ImGui.SetNextWindowPos(new Vector2(position.X, position.Y));
            ImGui.SetNextWindowSize(new Vector2(size.X, size.Y));
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
            ImGui.Begin(NameOf(overlay.Id), ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoDocking
                                            | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav);
            ImGui.PopStyleVar();
            if (_host is PanelHost host)
            {
                host.DrawOver(overlay.Id);
            }

            ImGui.End();
        }
    }

    private void DrawFull(IPanelOverlay overlay, OverlayPlace place, Vector2 corner, Vector2 size, bool isHeld)
    {
        var isTop = place.Edge == OverlayEdge.Top;
        var high = MathF.Max(size.Y - place.Distance, 1);
        var side = MathF.Max(MathF.Round((size.X - place.Width) / 2), 24);
        ImGui.SetNextWindowPos(corner + new Vector2(0, isTop ? place.Distance : 0));
        ImGui.SetNextWindowSize(new Vector2(size.X, high));
        // A little above the middle, where it looks like the middle.
        var free = place.Height > 0 ? (high - place.Height) * 0.42f : 0;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(side, MathF.Round(MathF.Max(free, Math.Clamp(high * 0.05f, 12, 44)))));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 0);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, ImGuiTheme.ColorOf(_theme.Current, ThemeColor.Backdrop));
        ImGui.Begin(NameOf(overlay.Id), ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoNav);
        ImGui.PopStyleColor();
        ImGui.PopStyleVar(3);
        if (!ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopup))
        {
            Front.Bring();
        }

        // Its parts stand on the same ground, without an edge around each.
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Vector4.Zero);
        ImGui.BeginDisabled(isHeld);
        _host.Draw(overlay.Id);
        ImGui.EndDisabled();
        ImGui.PopStyleColor();
        ImGui.End();
    }

    private void DrawBox(IPanelOverlay overlay, OverlayPlace place, Vector2 corner, Vector2 size, bool isHeld)
    {
        var name = NameOf(overlay.Id);
        if (_box == null)
        {
            _box = overlay.Id;
            Hand?.Lend();
            ImGui.OpenPopup(name);
        }
        else if (isHeld || !ImGui.IsPopupOpen(name))
        {
            // The person clicked somewhere else, or something more important came up.
            Try(overlay, overlay.Close);
            Shut();
            return;
        }

        var width = MathF.Min(place.Width, size.X - 32);
        SetPlace(place, corner, size);
        ImGui.SetNextWindowSizeConstraints(new Vector2(width, 0), new Vector2(width, MathF.Max(size.Y - place.Distance - 32, 80)));
        if (!ImGui.BeginPopup(name, ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings))
        {
            return;
        }

        _host.Draw(overlay.Id);
        if (ImGui.IsKeyPressed(ImGuiKey.Escape, false))
        {
            Try(overlay, overlay.Close);
        }

        if (!IsOpen(overlay))
        {
            ImGui.CloseCurrentPopup();
            GiveBack();
        }

        ImGui.EndPopup();
    }

    // Closed with its key, or its module is gone. Only from inside can a popup be closed.
    private void Shut()
    {
        if (ImGui.BeginPopup(NameOf(_box!)))
        {
            ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }

        GiveBack();
    }

    private void GiveBack()
    {
        _box = null;
        Hand?.GiveBack();
    }

    /// <returns>Where it is, or null when it is gone.</returns>
    private (Vector2 From, Vector2 To)? DrawLine(IPanelOverlay overlay, OverlayPlace place, Vector2 corner, Vector2 size, bool isHeld, bool fades)
    {
        var (news, age) = _news.GetValueOrDefault(overlay.Id, (place.News, 0));
        age = news == place.News ? age : 0;
        var left = place.Fades is { } time ? (float)(time.TotalSeconds - age) : float.MaxValue;
        if (left <= 0)
        {
            _news.Remove(overlay.Id);
            Try(overlay, overlay.Close);
            return null;
        }

        // Several at the same edge stand one behind the other, the first nearest to it.
        var taken = _taken.GetValueOrDefault(place.Edge);
        SetPlace(place with { Distance = place.Distance + taken }, corner, size);
        if (place.Width > 0)
        {
            var width = MathF.Min(place.Width, size.X - 32);
            ImGui.SetNextWindowSizeConstraints(new Vector2(width, 0), new Vector2(width, size.Y / 2));
        }

        var theme = _theme.Current;
        ImGui.PushStyleVar(ImGuiStyleVar.Alpha, Math.Clamp(left / FadeTime, 0.02f, 1));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(Padding, 7));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, theme[ThemeSize.PopupRounding].X);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, theme[ThemeSize.PopupBorderSize].X);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, ImGui.GetStyle().Colors[(int)ImGuiCol.PopupBg]);
        ImGui.Begin(NameOf(overlay.Id), ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoSavedSettings
                                        | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.AlwaysAutoResize
                                        | (place.LetsThrough ? ImGuiWindowFlags.NoMouseInputs : ImGuiWindowFlags.None));
        _taken[place.Edge] = taken + ImGui.GetWindowHeight() + 8;
        var where = (ImGui.GetWindowPos(), ImGui.GetWindowPos() + ImGui.GetWindowSize());
        ImGui.PopStyleColor();
        ImGui.PopStyleVar(3);
        if (!ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopup))
        {
            // A panel that was clicked comes to the front. A menu that is open stays above.
            Front.Bring();
        }

        if (place.Mark is { } mark)
        {
            var at = ImGui.GetCursorScreenPos();
            ImGui.GetWindowDrawList().AddCircleFilled(at + new Vector2(4, ImGui.GetFrameHeight() / 2), 3.5f, ImGuiTheme.PackedColorOf(theme[mark], ImGui.GetStyle().Alpha));
            ImGui.Indent(18);
        }

        ImGui.BeginDisabled(isHeld);
        if (_host is PanelHost host)
        {
            host.Draw(overlay.Id, default, place.Width > 0 ? null : MathF.Max(size.X - 32 - 2 * Padding, 80));
        }
        else
        {
            _host.Draw(overlay.Id);
        }

        ImGui.EndDisabled();
        var isWatched = isHeld || !fades || ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows | ImGuiHoveredFlags.AllowWhenBlockedByActiveItem);
        ImGui.End();
        ImGui.PopStyleVar();
        _news[overlay.Id] = (place.News, isWatched ? 0 : age + ImGui.GetIO().DeltaTime);
        return where;
    }

    private static void SetPlace(OverlayPlace place, Vector2 corner, Vector2 size)
    {
        var isTop = place.Edge == OverlayEdge.Top;
        ImGui.SetNextWindowPos(corner + new Vector2(MathF.Round(size.X / 2), isTop ? place.Distance : size.Y - place.Distance), ImGuiCond.Always,
            new Vector2(0.5f, isTop ? 0 : 1));
    }

    private static string NameOf(string overlay)
    {
        return $"###overlay/{overlay}";
    }

    private bool IsOpen(IPanelOverlay overlay)
    {
        var isOpen = false;
        Try(overlay, () => isOpen = overlay.IsOpen);
        return isOpen;
    }

    private OverlayPlace PlaceOf(IPanelOverlay overlay)
    {
        var place = new OverlayPlace(OverlayEdge.Top, 84, 500);
        Try(overlay, () => place = overlay.Place);
        return place;
    }

    // Code of a module: what goes wrong there must not take the window with it.
    private void Try(IPanelOverlay overlay, Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception)
        {
            _logger.Error("The overlay {0} failed: {1}", overlay.GetType().Name, exception.ToString());
        }
    }
}
