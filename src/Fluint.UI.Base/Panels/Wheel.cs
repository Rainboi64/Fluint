//
// Wheel.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Localization;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using ImGuiNET;

namespace Fluint.UI.Base.Panels;

/// <inheritdoc cref="IWheel" />
/// <remarks>It keeps no slice from one frame to the next, because a slice belongs to a module that can be replaced meanwhile.</remarks>
public sealed class Wheel(IPanelHost host, ITheme theme, ILogger logger, ILocalizationManager? texts = null) : IWheel
{
    // In this time, in seconds, nobody has looked yet: the hand counts from where it began, also when the wheel had to move in.
    private const float Flick = 0.2f;

    // For this long after it was let go in the middle, the key again means the next page.
    private const float Again = 0.6f;

    private const float TextSize = 12, SmallestText = 9, NameSize = 13;

    // What the line below it is made of, in points.
    private const float LineGap = 8, LineHeight = 24;

    private Opened? _open;

    // It was let go in the middle a moment ago. The key once more opens this.
    private Opened? _next;

    /// <param name="Panel">Whose wheel it is.</param>
    /// <param name="Pressed">Where the mouse was.</param>
    /// <param name="Age">How long it has been open, in seconds.</param>
    /// <param name="Page">The id of the <see cref="WheelPage" />, or null for the first.</param>
    private sealed record Opened(string Panel, Vector2 Pressed, float Age, string? Page = null);

    public bool IsOpen => _open != null;

    public void Draw(WheelFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var pointer = Native(frame.Pointer);
        _next = _next is { } waits && waits.Age < Again ? waits with { Age = waits.Age + ImGui.GetIO().DeltaTime } : null;
        if (_open is { } before)
        {
            _open = before with { Age = before.Age + ImGui.GetIO().DeltaTime };
        }
        else if (frame is { IsPressed: true, IsGivenUp: false, Panel: { } panel })
        {
            var page = _next is { } next && next.Panel == panel && Vector2.Distance(next.Pressed, pointer) < WheelShape.Middle ? next.Page : null;
            (_open, _next) = (new Opened(panel, pointer, 0, page), null);
        }

        if (_open is { } open)
        {
            Follow(open, frame, pointer);
        }

        if (host is PanelHost { Hand: var hand })
        {
            hand.IsOnWheel = IsOpen;
        }
    }

    private void Follow(Opened open, WheelFrame frame, Vector2 pointer)
    {
        var all = frame.IsGivenUp ? [] : host.WheelOf(open.Panel);
        if (all.Count == 0)
        {
            _open = null; // Also when the panel or its module is gone.
            return;
        }

        // The first page is that of the slices without one, or else whichever there is.
        List<WheelPage?> pages = [.. all.Select(slice => slice.Page).DistinctBy(one => one?.Id).OrderBy(one => one != null)];
        var at = Math.Max(0, pages.FindIndex(one => one?.Id == open.Page));
        var next = pages.Count > 1 ? pages[(at + 1) % pages.Count] : null;
        IReadOnlyList<WheelSlice> slices = [.. all.Where(slice => slice.Page?.Id == pages[at]?.Id)];
        var middle = WheelShape.Fit(open.Pressed, Native(frame.Position), Native(frame.Size));
        // Beside the border the wheel is not where the hand is. A hand that has not moved has chosen nothing.
        var place = WheelShape.At(open.Pressed, pointer) is not { } way ? (WheelPlace?)null : open.Age < Flick ? way : WheelShape.At(middle, pointer);
        var chosen = slices.FirstOrDefault(slice => slice.Place == place);
        if (frame.IsHeld)
        {
            var line = pages.Count > 1 ? LineOf(frame, middle, next) : null;
            if (frame.IsClicked && line is { } button && button.Has(pointer))
            {
                // It opens again where the hand is now, so that all of it is as near as before.
                _open = new Opened(open.Panel, pointer, 0, next?.Id);
                return;
            }

            Show(frame, middle, slices, chosen, line, pointer);
            return;
        }

        _open = null;
        if (chosen == null && pages.Count > 1)
        {
            _next = open with { Age = 0, Page = next?.Id };
        }

        if (chosen?.Problem is { } problem)
        {
            frame.Refuse?.Invoke(problem);
        }
        else if (chosen != null)
        {
            Run(open.Panel, chosen);
        }
    }

    // Code of a module: what goes wrong there must not take the window with it.
    private void Run(string panel, WheelSlice slice)
    {
        try
        {
            slice.Run();
        }
        catch (Exception exception)
        {
            logger.Error("{0} on the wheel of the panel {1} failed: {2}", slice.Id, panel, exception.ToString());
        }
    }

    private void Show(WheelFrame frame, Vector2 middle, IReadOnlyList<WheelSlice> slices, WheelSlice? chosen, PageLine? line, Vector2 pointer)
    {
        Cover(frame);
        var values = theme.Current;
        var list = ImGui.GetForegroundDrawList();
        list.AddCircle(middle, (WheelShape.Inner + WheelShape.Outer) / 2, ImGuiTheme.PackedColorOf(values[ThemeColor.Raised], 0.95f), 96, WheelShape.Outer - WheelShape.Inner);
        foreach (var slice in slices)
        {
            var (angle, isChosen, isOff) = (WheelShape.AngleOf(slice.Place), slice == chosen, slice.Problem != null);
            if (isChosen)
            {
                list.PathArcTo(middle, WheelShape.Outer, angle - WheelShape.HalfAngle, angle + WheelShape.HalfAngle, 24);
                list.PathArcTo(middle, WheelShape.Inner, angle + WheelShape.HalfAngle, angle - WheelShape.HalfAngle, 12);
                list.PathFillConcave(ImGuiTheme.PackedColorOf(values[isOff ? ThemeColor.Hover : ThemeColor.AccentFill], 1));
            }

            var at = middle + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * (WheelShape.Inner + WheelShape.Outer) / 2;
            Write(list, at, slice.Title, values[isOff ? ThemeColor.Faint : ThemeColor.Text], TextSize, WheelShape.Outer - WheelShape.Inner - 8);
        }

        if (chosen != null)
        {
            // On a plate, because below it can be anything, also something light.
            var half = new Vector2(MathF.Min(ImGui.CalcTextSize(chosen.Title).X * NameSize / ImGui.GetFontSize() / 2 + 8, WheelShape.Inner - 4), 11);
            list.AddRectFilled(middle - half, middle + half, ImGuiTheme.PackedColorOf(values[ThemeColor.Raised], 0.95f), values[ThemeSize.PopupRounding].X);
            Write(list, middle, chosen.Title, values[chosen.Problem != null ? ThemeColor.Muted : ThemeColor.Text], NameSize, half.X * 2 - 8);
        }

        if (line is { } more)
        {
            list.AddRectFilled(more.From, more.From + more.Size, ImGuiTheme.PackedColorOf(values[ThemeColor.Raised], 0.95f), values[ThemeSize.PopupRounding].X);
            Write(list, more.From + more.Size / 2, more.Text, values[more.Has(pointer) ? ThemeColor.Text : ThemeColor.Muted], TextSize, more.Size.X);
        }

        if (chosen?.Problem is { } problem)
        {
            Explain(list, values, middle, line == null ? 0 : LineGap + LineHeight, problem, Native(frame.Position), Native(frame.Size));
        }
    }

    private sealed record PageLine(string Text, Vector2 From, Vector2 Size)
    {
        public bool Has(Vector2 point)
        {
            return point.X >= From.X && point.Y >= From.Y && point.X <= From.X + Size.X && point.Y <= From.Y + Size.Y;
        }
    }

    // Says what the key once more shows: below the wheel, or above it at the lower border.
    private PageLine LineOf(WheelFrame frame, Vector2 middle, WheelPage? next)
    {
        var title = next?.Title ?? texts?.Fetch("wheel.first", "Back") ?? "Back";
        var text = frame.KeyName is { Length: > 0 } key ? (texts?.Fetch("wheel.again", "{0} again: {1}") ?? "{0} again: {1}").Replace("{0}", key).Replace("{1}", title) : title;
        var size = new Vector2(MathF.Round(ImGui.CalcTextSize(text).X * TextSize / ImGui.GetFontSize()) + 20, LineHeight);
        var y = middle.Y + WheelShape.Outer + LineGap;
        y = y + LineHeight <= frame.Position.Y + frame.Size.Y ? y : middle.Y - WheelShape.Outer - LineGap - LineHeight;
        return new PageLine(text, new Vector2(MathF.Round(middle.X - size.X / 2), MathF.Round(y)), size);
    }

    // Until the hand lets go, nothing below hears of the mouse.
    private static void Cover(WheelFrame frame)
    {
        ImGui.SetNextWindowPos(Native(frame.Position));
        ImGui.SetNextWindowSize(Native(frame.Size));
        ImGui.Begin("###wheel", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoDocking
                                | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav);
        Front.Bring();
        ImGui.End();
    }

    // One line around a point. A long word gets smaller, so that it stays on its slice.
    private static void Write(ImDrawListPtr list, Vector2 at, string text, uint color, float size, float width)
    {
        var whole = ImGui.CalcTextSize(text) / ImGui.GetFontSize();
        size = Math.Clamp(width / MathF.Max(whole.X, 0.01f), SmallestText, size);
        var corner = at - whole * size / 2;
        list.AddText(ImGui.GetFont(), size, new Vector2(MathF.Round(corner.X), MathF.Round(corner.Y)), ImGuiTheme.PackedColorOf(color, 1), text);
    }

    // Why something cannot be done: below the wheel, or above it at the lower border.
    private static void Explain(ImDrawListPtr list, ThemeValues values, Vector2 middle, float line, string problem, Vector2 corner, Vector2 size)
    {
        const float wrap = 320;
        var gap = 10 + line;
        var part = NameSize / ImGui.GetFontSize();
        var padding = new Vector2(10, 6);
        var plate = ImGui.CalcTextSize(problem, false, wrap / part) * part + padding * 2;
        var below = middle.Y + WheelShape.Outer + gap;
        var at = new Vector2(middle.X - plate.X / 2, below + plate.Y <= corner.Y + size.Y ? below : middle.Y - WheelShape.Outer - gap - plate.Y);
        at = Vector2.Max(Vector2.Min(at, corner + size - plate), corner);
        list.AddRectFilled(at, at + plate, ImGuiTheme.PackedColorOf(values[ThemeColor.Raised], 0.96f), values[ThemeSize.PopupRounding].X);
        list.AddText(ImGui.GetFont(), NameSize, at + padding, ImGuiTheme.PackedColorOf(values[ThemeColor.Text], 1), problem, wrap);
    }

    private static Vector2 Native(Layer.Mathematics.Vector2 point)
    {
        return new Vector2(point.X, point.Y);
    }
}
