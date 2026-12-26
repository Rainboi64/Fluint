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
using Fluint.Layer.Input;
using Fluint.Layer.Localization;
using Fluint.Layer.Storage;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using ImGuiNET;

namespace Fluint.UI.Base.Panels;

/// <inheritdoc cref="IWheel" />
/// <remarks>It keeps no slice from one frame to the next, because a slice belongs to a module that can be replaced meanwhile.</remarks>
public sealed class Wheel(IPanelHost host, ITheme theme, ILogger logger, ILocalizationManager? texts = null, IApplicationStorage? storage = null) : IWheel
{
    // In this time, in seconds, nobody has looked yet: the hand counts from where it began, also when the wheel had to move in.
    private const float Flick = 0.2f;

    // It comes this quickly, in seconds. Whoever types the letters is done before.
    private const float Coming = 0.08f;

    // Somebody who has had the wheel open for so long, in seconds, has read what is below it.
    private const float Reading = 2;

    private const float NameSize = 13, KeySize = 11, MiddleSize = 11, SmallestText = 9;

    // The box around a key.
    private const float KeyHeight = 16, KeyWidth = 17;

    // How far from the middle the words are, on the ring and behind it.
    private const float NamesAt = 86, NamesBehindAt = 170;

    private const string StoredIn = "wheel", ToldKey = "told";

    private Opened? _open;
    private bool? _isTold;

    /// <param name="Panel">Whose wheel it is.</param>
    /// <param name="Pressed">Where the mouse was.</param>
    /// <param name="Age">How long it has been open, in seconds.</param>
    /// <param name="Below">What was at the lower border when it opened. It does not jump when a message there goes.</param>
    private sealed record Opened(string Panel, Vector2 Pressed, float Age, float Below)
    {
        /// <summary>Where the mouse was when a letter was typed last. Until it goes on from there, only letters count.</summary>
        public Vector2 Still
        {
            get;
            init;
        } = Pressed;

        public bool HasMoved
        {
            get;
            init;
        }

        /// <summary>The key was only tapped, so the wheel stays until something is chosen.</summary>
        public bool Stays
        {
            get;
            init;
        }

        /// <summary>The id of the slice whose others are shown, or null.</summary>
        public string? Behind
        {
            get;
            init;
        }

        /// <summary>A letter has opened that, and not the hand. So the hand can come from the middle.</summary>
        public bool IsByLetter
        {
            get;
            init;
        }
    }

    public bool IsOpen => _open != null;

    public IReadOnlyList<WheelWay> WaysIn(string panel)
    {
        ArgumentNullException.ThrowIfNull(panel);
        var key = host.WheelKeys?.WheelKey is { Length: > 0 } name ? new[] { name } : [];
        return [.. host.WheelOf(panel).Ways().Select(way => new WheelWay(way.Slice, [.. key, .. way.Letters.Select(KeyNames.OnKeyboard)]))];
    }

    public void Draw(WheelFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var pointer = Native(frame.Pointer);
        if (_open is { } before)
        {
            _open = frame.IsPressed ? null : before with { Age = before.Age + ImGui.GetIO().DeltaTime }; // The key once more closes it.
        }
        else if (frame is { IsPressed: true, IsGivenUp: false, Panel: { } panel })
        {
            _open = new Opened(panel, pointer, 0, frame.Below);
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
        var content = frame.IsGivenUp ? WheelContent.Empty : host.WheelOf(open.Panel);
        if (content.First.Count == 0)
        {
            _open = null; // Also when the panel or its module is gone.
            return;
        }

        if (Typed(content, open, frame, pointer) is not { } now)
        {
            return;
        }

        var middle = WheelShape.Fit(now.Pressed, Native(frame.Position), Room(frame, now), content.First.Any(slice => content.BehindOf(slice.Id).Count > 0) ? WheelShape.FanOuter : WheelShape.Outer, content.Aside.Count > 0);
        now = now with { HasMoved = now.HasMoved || Vector2.Distance(pointer, now.Still) >= WheelShape.Shake };
        (now, var chosen) = Pointed(content, now, now.Age < Flick ? pointer - now.Pressed : pointer - middle);
        var isLetGo = !now.Stays && !frame.IsHeld;
        if (isLetGo && !now.HasMoved)
        {
            now = now with { Stays = true };
        }
        else if (isLetGo || (now.Stays && frame.IsClicked))
        {
            // What is only there for what is behind it shows that and waits.
            if (chosen is not { Run: null, Problem: null })
            {
                _open = null;
                Do(open.Panel, chosen, frame);
                return;
            }

            now = now with { Stays = true, Behind = chosen.Id, IsByLetter = true, HasMoved = false, Still = pointer };
        }

        _open = now;
        Show(frame, middle, content, chosen, now);
    }

    // The letters, also several in one frame. Null when one of them has chosen something, or when it closed.
    private Opened? Typed(WheelContent content, Opened open, WheelFrame frame, Vector2 pointer)
    {
        var own = host.WheelKeys?.WheelKey;
        List<Key> letters = [.. frame.Letters.Where(letter => KeyNames.OnKeyboard(letter) != own)];
        while (letters.Count > 0)
        {
            var ring = open.Behind is { } id && content.BehindOf(id) is { Count: > 0 } behind ? behind : content.First;
            if (ring.FirstOrDefault(slice => letters.Contains(slice.Letter)) is not { } hit)
            {
                break;
            }

            letters.Remove(hit.Letter);
            if (ReferenceEquals(ring, content.First) && hit.Problem == null && content.BehindOf(hit.Id).Count > 0)
            {
                open = open with { Behind = hit.Id, IsByLetter = true, HasMoved = false, Still = pointer };
                continue;
            }

            _open = null;
            Tell();
            Do(open.Panel, hit, frame);
            return null;
        }

        return open;
    }

    // What the hand means, and whether it opens or closes what is behind a slice.
    private static (Opened Open, WheelSlice? Chosen) Pointed(WheelContent content, Opened open, Vector2 way)
    {
        if (!open.HasMoved)
        {
            return (open, null);
        }

        // A quick movement goes in a direction, however far. Whoever is on one of those below has aimed at it.
        if (open.Age >= Flick && WheelShape.AsideUnder(way, content.Aside.Count) is { } below)
        {
            return (open with { Behind = content.Aside[below].Id, IsByLetter = true }, content.Aside[below]);
        }

        if (WheelShape.At(way, open.Age < Flick ? WheelShape.Middle : WheelShape.Inner) is not { } place)
        {
            return (open.IsByLetter ? open : open with { Behind = null }, null);
        }

        if (open.Behind != null && content.First.FirstOrDefault(slice => slice.Id == open.Behind) is { Place: { } from } shown && content.BehindOf(shown.Id) is { Count: > 0 } others)
        {
            if (WheelShape.Behind(way, from, others, true) is { } index)
            {
                return (open with { IsByLetter = false }, others[index]);
            }
        }

        var chosen = content.Ring.FirstOrDefault(slice => slice.Place == place);
        if (chosen is { Problem: null } && content.BehindOf(chosen.Id) is { Count: > 0 } behind)
        {
            if (WheelShape.Behind(way, place, behind, false) is { } index)
            {
                return (open with { Behind = chosen.Id, IsByLetter = false }, behind[index]);
            }

            if (open.IsByLetter && open.Behind == chosen.Id)
            {
                return (open, chosen);
            }
        }

        return (open with { Behind = null, IsByLetter = false }, chosen);
    }

    private void Do(string panel, WheelSlice? slice, WheelFrame frame)
    {
        if (slice?.Problem is { } problem)
        {
            frame.Refuse?.Invoke(problem);
            return;
        }

        try
        {
            slice?.Run?.Invoke();
        }
        catch (Exception exception)
        {
            // Code of a module: what goes wrong there must not take the window with it.
            logger.Error("{0} on the wheel of the panel {1} failed: {2}", slice!.Id, panel, exception.ToString());
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Drawing
    // ---------------------------------------------------------------------------------------------------------

    private void Show(WheelFrame frame, Vector2 middle, WheelContent content, WheelSlice? chosen, Opened open)
    {
        Cover(frame);
        var pen = new Pen(ImGui.GetForegroundDrawList(), theme.Current, middle, Math.Min(open.Age / Coming, 1));
        pen.Disc(WheelShape.Inner - 3, ThemeColor.Panel, 0.85f);
        pen.Ring(WheelShape.Inner, WheelShape.Outer, 0, MathF.Tau, ThemeColor.Field, 0.95f);
        var parent = open.Behind == null ? null : content.First.FirstOrDefault(slice => slice.Id == open.Behind);
        var behind = parent == null ? [] : content.BehindOf(parent.Id);
        var isBehind = chosen != null && behind.Contains(chosen);
        var lit = isBehind || (chosen == null && behind.Count > 0) ? parent : chosen;
        foreach (var slice in content.Ring)
        {
            var angle = WheelShape.AngleOf(slice.Place!.Value);
            if (slice == lit)
            {
                pen.Ring(WheelShape.Inner, WheelShape.Outer, angle - WheelShape.HalfAngle, angle + WheelShape.HalfAngle, ThemeColor.Hover, 1);
                if (behind.Count == 0)
                {
                    pen.Edge(WheelShape.Outer - 1, angle, WheelShape.HalfAngle, 2.5f, slice.Problem == null ? ThemeColor.Accent : ThemeColor.Faint, 1);
                }
            }
            else if (content.BehindOf(slice.Id).Count > 0)
            {
                pen.Edge(WheelShape.Outer - 3, angle, 0.09f, 2, ThemeColor.Accent, 0.5f);
            }

            pen.Name(slice, angle, NamesAt, WheelShape.Outer - WheelShape.Inner - 8, slice == lit && behind.Count == 0, parent != null && slice != parent);
        }

        if (parent != null && behind.Count > 0)
        {
            var (step, place) = (WheelShape.StepOf(behind.Count), parent.Place!.Value);
            pen.Ring(WheelShape.FanInner, WheelShape.FanOuter, WheelShape.AngleOf(place, behind, 0) - step / 2, WheelShape.AngleOf(place, behind, behind.Count - 1) + step / 2, ThemeColor.Field, 0.95f);
            for (var i = 0; i < behind.Count; i++)
            {
                var (angle, isChosen) = (WheelShape.AngleOf(place, behind, i), isBehind && behind[i] == chosen);
                if (isChosen)
                {
                    pen.Ring(WheelShape.FanInner, WheelShape.FanOuter, angle - step / 2, angle + step / 2, ThemeColor.Hover, 1);
                    pen.Edge(WheelShape.FanOuter - 1, angle, step / 2, 2.5f, behind[i].Problem == null ? ThemeColor.Accent : ThemeColor.Faint, 1);
                }

                pen.Name(behind[i], angle, NamesBehindAt, step * NamesBehindAt - 6, isChosen, false);
            }
        }

        for (var i = 0; i < content.Aside.Count; i++)
        {
            pen.Aside(content.Aside[i], WheelShape.AsideOf(i, content.Aside.Count), content.Aside[i] == lit);
        }

        // Two short lines say what it is for.
        var words = content.Title.Split(' ', 2);
        for (var i = 0; i < words.Length; i++)
        {
            pen.Text(middle + new Vector2(0, words.Length == 1 ? 0 : i * 14 - 7), words[i], ThemeColor.Muted, MiddleSize, WheelShape.Inner * 2 - 14);
        }

        // What cannot be done says why, below the wheel or above it at the lower border.
        if ((chosen?.Problem ?? Hint(open)) is { } text)
        {
            Explain(pen, content.Aside.Count > 0 ? WheelShape.AsideAt + WheelShape.AsideHeight / 2 : behind.Count > 0 ? WheelShape.FanOuter : WheelShape.Outer, behind.Count > 0 ? WheelShape.FanOuter : WheelShape.Outer, text, chosen?.Problem != null ? ThemeColor.Text : ThemeColor.Muted, Native(frame.Position), Room(frame, open));
        }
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

    private static void Explain(Pen pen, float below, float above, string text, ThemeColor color, Vector2 corner, Vector2 size)
    {
        const float wrap = 320, gap = 10;
        var part = NameSize / ImGui.GetFontSize();
        var padding = new Vector2(10, 6);
        var plate = ImGui.CalcTextSize(text, false, wrap / part) * part + padding * 2;
        below += pen.Middle.Y + gap;
        var at = new Vector2(pen.Middle.X - plate.X / 2, below + plate.Y <= corner.Y + size.Y ? below : pen.Middle.Y - above - gap - plate.Y);
        pen.Plate(Vector2.Max(Vector2.Min(at, corner + size - plate), corner), plate, padding, text, color, wrap);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Said once
    // ---------------------------------------------------------------------------------------------------------

    // Nobody would guess that letters work. It says so until somebody has read it, and never again.
    private string? Hint(Opened open)
    {
        if (_isTold ??= WasTold())
        {
            return null;
        }

        if (open.Age > Reading)
        {
            Tell();
        }

        return (texts?.Fetch("wheel.hint", "Tap {0} and type the letters, or hold it and flick") ?? "Tap {0} and type the letters, or hold it and flick")
            .Replace("{0}", host.WheelKeys?.WheelKey ?? "");
    }

    private bool WasTold()
    {
        try
        {
            return storage?.State.TryGet<bool>(StoredIn, ToldKey, out var told) == true && told;
        }
        catch (Exception exception)
        {
            logger.Warning("[{0}] {1}", "Wheel", $"What was said once cannot be read: {exception.Message}");
            return false;
        }
    }

    private void Tell()
    {
        if (_isTold ??= WasTold())
        {
            return;
        }

        _isTold = true;
        try
        {
            storage?.State.Set(StoredIn, ToldKey, true);
        }
        catch (Exception exception)
        {
            logger.Warning("[{0}] {1}", "Wheel", $"What was said once cannot be kept: {exception.Message}");
        }
    }

    private static Vector2 Room(WheelFrame frame, Opened open)
    {
        return new Vector2(frame.Size.X, frame.Size.Y - open.Below);
    }

    private static Vector2 Native(Layer.Mathematics.Vector2 point)
    {
        return new Vector2(point.X, point.Y);
    }

    /// <summary>Draws around the middle, as strongly as the wheel is there already.</summary>
    private readonly struct Pen(ImDrawListPtr list, ThemeValues values, Vector2 middle, float strength)
    {
        public Vector2 Middle => middle;

        private uint Color(ThemeColor color, float opacity = 1)
        {
            return ImGuiTheme.PackedColorOf(values[color], opacity * strength);
        }

        private Vector2 On(float angle, float radius)
        {
            return middle + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
        }

        public void Disc(float radius, ThemeColor color, float opacity)
        {
            list.AddCircleFilled(middle, radius, Color(color, opacity), 48);
        }

        // As one thick line: a filled shape with a hole in it is more than ImGui can draw.
        public void Ring(float inner, float outer, float from, float to, ThemeColor color, float opacity)
        {
            if (to - from >= MathF.Tau)
            {
                list.AddCircle(middle, (inner + outer) / 2, Color(color, opacity), 96, outer - inner);
                return;
            }

            list.PathArcTo(middle, outer, from, to, 40);
            list.PathArcTo(middle, inner, to, from, 40);
            list.PathFillConcave(Color(color, opacity));
        }

        public void Edge(float radius, float angle, float half, float thickness, ThemeColor color, float opacity)
        {
            list.PathArcTo(middle, radius, angle - half, angle + half, 24);
            list.PathStroke(Color(color, opacity), ImDrawFlags.None, thickness);
        }

        // The name, and its key in a small box below. The key is brighter when it does the same without the wheel.
        public void Name(WheelSlice slice, float angle, float radius, float width, bool isChosen, bool isAway)
        {
            var at = On(angle, radius);
            var isOff = slice.Problem != null;
            var key = slice.Letter == Key.Unknown ? "" : KeyNames.OnKeyboard(slice.Letter);
            var color = isAway || isOff ? ThemeColor.Faint : isChosen ? ThemeColor.Hovered : slice.IsSet == true ? ThemeColor.Accent : ThemeColor.Text;
            Text(at - new Vector2(0, key.Length > 0 ? 8 : 0), slice.Title, color, NameSize, width);
            if (key.Length == 0)
            {
                return;
            }

            var half = new Vector2(MathF.Max(KeyWidth, ImGui.CalcTextSize(key).X * KeySize / ImGui.GetFontSize() + 9) / 2, KeyHeight / 2);
            var box = at + new Vector2(0, 3 + KeyHeight / 2);
            var isLit = isChosen && !isOff;
            list.AddRectFilled(box - half, box + half, Color(isLit ? ThemeColor.Accent : ThemeColor.Pressed, isAway || isOff ? 0.5f : 1), Math.Min(values[ThemeSize.FrameRounding].X, 3));
            Text(box, key, isLit ? ThemeColor.Backdrop : isAway || isOff ? ThemeColor.Faint : slice.Shortcut == key ? ThemeColor.AccentHover : ThemeColor.Muted, KeySize, half.X * 2);
        }

        // Smaller than the ring, with the key in front of the name.
        public void Aside(WheelSlice slice, Vector2 way, bool isChosen)
        {
            var (at, half) = (middle + way, new Vector2(WheelShape.AsideWidth / 2 - 3, WheelShape.AsideHeight / 2));
            list.AddRectFilled(at - half, at + half, Color(isChosen ? ThemeColor.Hover : ThemeColor.Field, 0.95f), values[ThemeSize.PopupRounding].X);
            var box = at - new Vector2(half.X - 5 - KeyWidth / 2, 0);
            var size = new Vector2(KeyWidth, KeyHeight) / 2;
            list.AddRectFilled(box - size, box + size, Color(isChosen ? ThemeColor.Accent : ThemeColor.Pressed), Math.Min(values[ThemeSize.FrameRounding].X, 3));
            Text(box, slice.Letter == Key.Unknown ? "" : KeyNames.OnKeyboard(slice.Letter), isChosen ? ThemeColor.Backdrop : ThemeColor.Muted, KeySize, KeyWidth);
            Text(at + new Vector2(KeyWidth / 2 + 2, 0), slice.Title, isChosen ? ThemeColor.Hovered : ThemeColor.Muted, NameSize, half.X * 2 - KeyWidth - 14);
        }

        // One line around a point. A long word gets smaller, and one that is still too long is cut.
        public void Text(Vector2 at, string text, ThemeColor color, float size, float width)
        {
            var whole = ImGui.CalcTextSize(text) / ImGui.GetFontSize();
            size = Math.Clamp(width / MathF.Max(whole.X, 0.01f), SmallestText, size);
            if (whole.X * size > width)
            {
                var length = text.Length;
                while (length > 1 && ImGui.CalcTextSize(text[..length] + "…").X / ImGui.GetFontSize() * size > width)
                {
                    length--;
                }

                text = text[..length] + "…";
                whole = ImGui.CalcTextSize(text) / ImGui.GetFontSize();
            }

            var corner = at - whole * size / 2;
            list.AddText(ImGui.GetFont(), size, new Vector2(MathF.Round(corner.X), MathF.Round(corner.Y)), Color(color), text);
        }

        public void Plate(Vector2 at, Vector2 size, Vector2 padding, string text, ThemeColor color, float wrap)
        {
            list.AddRectFilled(at, at + size, Color(ThemeColor.Field, 0.95f), values[ThemeSize.PopupRounding].X);
            list.AddText(ImGui.GetFont(), NameSize, at + padding, Color(color), text, wrap);
        }
    }
}
