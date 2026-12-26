//
// KeyMap.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Input;
using Fluint.Layer.Localization;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using ImGuiNET;
using Native = System.Numerics.Vector2;
using Vector2 = Fluint.Layer.Mathematics.Vector2;

namespace Fluint.UI.Base.Panels;

/// <inheritdoc cref="IKeyMap" />
/// <remarks>It keeps no action from one frame to the next, because an action belongs to a module that can be replaced meanwhile.</remarks>
public sealed class KeyMap(IPanelHost host, ITheme theme, ILogger logger, ILocalizationManager? texts = null) : IKeyMap
{
    // Whoever lets go sooner, in seconds, has tapped the key, and the picture stays.
    private const float Tap = 0.35f;

    // For so many frames, what was pressed is still what opened it from somewhere else: Enter in the search, a click in a menu.
    private const int Fresh = 2;

    // All in points. The keys are as large as the window lets them be, between these two.
    private const float SmallestKey = 30, LargestKey = 56, Gap = 4, Padding = 14, Margin = 16, FromBorder = 18;

    private const float TitleSize = 15, TextSize = 12, LineHeight = 18;

    private Opened? _open;
    private bool _isPressSpent;
    private Key? _pressedOn;

    /// <param name="Stays">Whether it waits for the next key, and does not go when its own comes up.</param>
    /// <param name="Below">What was at the lower border when it opened. It does not jump when a message there goes.</param>
    private sealed record Opened(bool Stays, float Below = 0)
    {
        public int Frames
        {
            get;
            init;
        }

        /// <summary>In seconds.</summary>
        public float Age
        {
            get;
            init;
        }

        /// <summary>What was clicked, as if it were held.</summary>
        public KeyModifiers Latched
        {
            get;
            init;
        }

        /// <summary>Whether the mouse has moved since then. Before, it is on a key only by chance.</summary>
        public bool IsPointing
        {
            get;
            init;
        }

        public bool IsFresh => Frames <= Fresh;
    }

    public bool IsOpen => _open != null;

    /// <summary>What is on the screen now, or null: for tests, which click on it.</summary>
    internal Shown? Last
    {
        get;
        private set;
    }

    /// <param name="Corner">Where the keys begin in the window.</param>
    /// <param name="Unit">How large a letter key is, with the gap to the next one.</param>
    /// <param name="Modifiers">Which layer of the keyboard it shows.</param>
    /// <param name="Content">What the keys do.</param>
    /// <param name="Lines">What is written below them.</param>
    internal sealed record Shown(Native Corner, Native Unit, KeyModifiers Modifiers, KeyMapContent Content, IReadOnlyList<string> Lines)
    {
        /// <summary>The middle of a key in the window, or null when it is not in the picture.</summary>
        public Native? MiddleOf(Key key)
        {
            return key == Key.Escape
                ? Corner - new Native(-Unit.X / 2, Unit.Y * 0.35f)
                : KeyBoardShape.Of(CommandKey.IsMac).FirstOrDefault(place => place.Key == key) is { } found
                    ? Corner + new Native((found.Corner.X + found.Size.X / 2) * Unit.X, (found.Corner.Y + found.Size.Y / 2) * Unit.Y)
                    : null;
        }
    }

    public void Toggle()
    {
        // The press on the button that opens it has closed it already.
        if (!_isPressSpent)
        {
            _open = _open == null ? new Opened(true) : null;
        }
    }

    public void Close()
    {
        if (_open != null)
        {
            _open = null;
            (host as PanelHost)?.Hand.TakeKeys();
        }
    }

    public void Draw(KeyMapFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        Last = null;
        _isPressSpent &= ImGui.IsMouseDown(ImGuiMouseButton.Left) || ImGui.IsMouseReleased(ImGuiMouseButton.Left);
        if (_open is not { } open)
        {
            if (frame is not { IsPressed: true, IsGivenUp: false })
            {
                return;
            }

            open = new Opened(false);
        }
        else if (!open.IsFresh && (frame.IsPressed || frame.IsOtherPressed || frame.IsGivenUp))
        {
            _open = null; // Whoever that key belongs to has heard of it as well.
            return;
        }

        open = open with { Frames = open.Frames + 1, Age = open.Age + (open.Frames == 0 ? 0 : ImGui.GetIO().DeltaTime), Below = open.Frames == 0 ? frame.Uncovered is var (corner, _) ? frame.Position.Y + frame.Size.Y - corner.Y : 0 : open.Below, IsPointing = open.IsPointing || (open.Frames > 0 && ImGui.GetIO().MouseDelta != Native.Zero) };
        if (!open.Stays && !frame.IsHeld)
        {
            if (open.Age > Tap)
            {
                _open = null;
                return;
            }

            open = open with { Stays = true };
        }

        _open = open;
        Show(frame, open);
    }

    private void Show(KeyMapFrame frame, Opened open)
    {
        var content = new KeyMapContent(host.ActionsOf(frame.Panel));
        var layer = frame.Modifiers | open.Latched;
        var places = KeyBoardShape.Of(CommandKey.IsMac);
        var width = MathF.Min(frame.Size.X - 2 * Margin, LargestKey * KeyBoardShape.Width + 2 * Padding);
        var lines = LinesOf(content, layer, places);
        var around = 2 * Padding + LineHeight * (lines.Count + 1) + 8;
        var room = frame.Size.Y - open.Below - FromBorder - Margin - around;
        var unit = new Native((width - 2 * Padding + Gap) / KeyBoardShape.Width, 0);
        unit.Y = Math.Clamp(MathF.Min(unit.X, room / (KeyBoardShape.Height + 0.75f)), SmallestKey, LargestKey);
        var size = new Native(width, around + unit.Y * (KeyBoardShape.Height + 0.75f));
        var at = new Native(frame.Position.X + (frame.Size.X - width) / 2, frame.Position.Y + MathF.Max(frame.Size.Y - open.Below - FromBorder - size.Y, 0));
        at = new Native(MathF.Round(at.X), MathF.Round(at.Y));

        var values = theme.Current;
        ImGui.SetNextWindowPos(at);
        ImGui.SetNextWindowSize(size);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, values[ThemeSize.PopupRounding].X);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, values[ThemeSize.PopupBorderSize].X);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, ImGui.GetStyle().Colors[(int)ImGuiCol.PopupBg]);
        ImGui.Begin("###keymap", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoSavedSettings
                                 | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav);
        ImGui.PopStyleColor();
        ImGui.PopStyleVar(2);
        Front.Bring();
        var isUnder = ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem);
        var corner = new Native(Padding, Padding + unit.Y * 0.75f);
        var canvas = new ImGuiCanvas(ImGui.GetWindowDrawList(), values, at, size, isUnder ? ImGui.GetMousePos() - at : null, false, () => false);

        Title(canvas, frame.Panel, layer, unit);
        var esc = new KeyBoardShape.Place(Key.Escape, new Vector2(0, -0.75f), new Vector2(1, 0.6f));
        Key? under = null;
        foreach (var place in places.Prepend(esc))
        {
            var from = new Vector2(corner.X + place.Corner.X * unit.X, corner.Y + place.Corner.Y * unit.Y);
            var whole = new Vector2(place.Size.X * unit.X - Gap, place.Size.Y * unit.Y - (place.Size.Y < 1 ? 1 : Gap));
            var isOver = canvas.Pointer is { } pointer && pointer.X >= from.X && pointer.Y >= from.Y && pointer.X < from.X + whole.X && pointer.Y < from.Y + whole.Y;
            under = isOver ? place.Key : under;
            DrawKey(canvas, place.Key, from, whole, content, layer, isOver && open.IsPointing);
        }

        var line = size.Y - Padding - LineHeight * lines.Count;
        foreach (var (text, color) in lines)
        {
            canvas.Text(new Vector2(Padding, line + (LineHeight - TextSize) / 2), text, color, TextSize);
            line += LineHeight;
        }

        ImGui.End();
        Last = new Shown(at + corner, unit, layer, content, [.. lines.Select(one => one.Text)]);
        Follow(frame, open, content, layer, under, isUnder);
    }

    private void Title(ICanvas canvas, string panel, KeyModifiers layer, Native unit)
    {
        var about = host.WheelOf(panel).Title is { Length: > 0 } title ? title : host.Find(panel)?.Title ?? "";
        var at = new Vector2(Padding + unit.X + 6, Padding + unit.Y * 0.3f - TitleSize / 2);
        var first = Text("title", "What the keys do now");
        canvas.Text(at, first, ThemeColor.Text, TitleSize);
        at.X += canvas.WidthOf(first, TitleSize) + 10;
        canvas.Text(at, about, ThemeColor.Muted, TitleSize);
        if (layer != KeyModifiers.None)
        {
            at.X += canvas.WidthOf(about, TitleSize) + 10;
            canvas.Text(at, Text("with", "with {0}", string.Join("+", KeyStroke.NamesOf(layer))), ThemeColor.Accent, TitleSize);
        }
    }

    private static void DrawKey(ICanvas canvas, Key key, Vector2 from, Vector2 size, KeyMapContent content, KeyModifiers layer, bool isOver)
    {
        var modifier = KeyMapContent.ModifierOf(key);
        var action = content.At(layer, KeyMapContent.LeftOf(key));
        var isDown = (modifier != KeyModifiers.None && layer.HasFlag(modifier)) || (isOver && (action?.Run != null || modifier != KeyModifiers.None));
        var look = isDown ? KeyLook.Down
            : action != null ? action.IsForNow ? KeyLook.Now : KeyLook.Plain
            : modifier != KeyModifiers.None && content.All.Any(use => use.Modifiers.HasFlag(modifier)) ? KeyLook.Plain
            : KeyLook.Dim;
        var isArrow = key is Key.Left or Key.Right or Key.Up or Key.Down;
        var isLow = size.Y < size.X * 0.6f && isArrow;
        canvas.Key(from, size, isArrow ? "" : NameOf(key), look, action == null || isLow ? null : action.Short ?? action.Title);
        if (isArrow)
        {
            Arrow(canvas, key, from + new Vector2(size.X / 2, size.Y * (action == null || isLow ? 0.5f : 0.24f)), look);
        }

        if (isOver && action != null)
        {
            ImGui.BeginTooltip(); // There is more room than on the key.
            ImGui.TextUnformatted(action.Title);
            ImGui.EndTooltip();
        }
    }

    // The fonts have no arrows.
    private static void Arrow(ICanvas canvas, Key key, Vector2 middle, KeyLook look)
    {
        const float half = 4;
        var way = key switch
        {
            Key.Left => new Vector2(-1, 0),
            Key.Right => new Vector2(1, 0),
            Key.Up => new Vector2(0, -1),
            _ => new Vector2(0, 1)
        };
        var across = new Vector2(-way.Y, way.X);
        canvas.Triangle(middle + way * half, middle - way * half * 0.6f + across * half, middle - way * half * 0.6f - across * half, look switch
        {
            KeyLook.Dim => ThemeColor.Faint,
            KeyLook.Now => ThemeColor.AccentHover,
            KeyLook.Down => ThemeColor.Backdrop,
            _ => ThemeColor.Muted
        });
    }

    private static string NameOf(Key key)
    {
        return key switch
        {
            Key.Backspace when CommandKey.IsMac => "Delete",
            Key.LeftControl or Key.RightControl => "Ctrl",
            Key.LeftSuper or Key.RightSuper => CommandKey.IsMac ? "Cmd" : "Win",
            Key.LeftAlt or Key.RightAlt => "Alt",
            Key.LeftShift or Key.RightShift => "Shift",
            Key.CapsLock => "Caps",
            _ => KeyNames.OnKeyboard(key)
        };
    }

    // What has no place in the picture, what is wrong, and how to read it.
    private IReadOnlyList<(string Text, ThemeColor Color)> LinesOf(KeyMapContent content, KeyModifiers layer, IReadOnlyList<KeyBoardShape.Place> places)
    {
        var lines = new List<(string, ThemeColor)>();
        var drawn = places.Select(place => place.Key).Append(Key.Escape).ToHashSet();
        var inLayer = content.All.Where(use => use.Modifiers == layer).ToList();
        var there = inLayer.Where(use => drawn.Contains(use.Key)).SelectMany(use => use.Does).Select(action => action.Id).ToHashSet();
        var others = inLayer.Where(use => !drawn.Contains(use.Key) && !there.Contains(use.Does[0].Id)).OrderBy(use => use.Key).ToList();
        if (others.Count > 0)
        {
            lines.Add((string.Join("    ", others.Select(use => $"{KeyNames.OnKeyboard(use.Key)}: {use.Does[0].Short ?? use.Does[0].Title}")), ThemeColor.Text));
        }

        if (content.Clashes is { Count: > 0 } clashes)
        {
            lines.Add((string.Join("    ", clashes.Select(use => Text("clash", "{0} means two things now: {1}", string.Join("+", KeyStroke.NamesOf(use.Modifiers).Append(KeyNames.OnKeyboard(use.Key))),
                string.Join(", ", use.Does.Select(action => action.Title))))), ThemeColor.Problem));
        }

        lines.Add((Text("legend", "Coloured: for what you do now. Grey: works always. Hold Shift, {0} or Alt for more. Press or click a key and it does it, Esc only closes this.", CommandKey.Name), ThemeColor.Muted));
        return lines;
    }

    // The mouse. A key does it when the button comes up, so that what begins with a click there does not end with the same one.
    private void Follow(KeyMapFrame frame, Opened open, KeyMapContent content, KeyModifiers layer, Key? under, bool isUnder)
    {
        if (open.IsFresh)
        {
            return;
        }

        if (!isUnder && (ImGui.IsMouseClicked(ImGuiMouseButton.Left) || ImGui.IsMouseClicked(ImGuiMouseButton.Right) || ImGui.IsMouseClicked(ImGuiMouseButton.Middle)))
        {
            (_open, _isPressSpent) = (null, ImGui.IsMouseClicked(ImGuiMouseButton.Left));
            return;
        }

        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            _pressedOn = under;
        }

        if (!ImGui.IsMouseReleased(ImGuiMouseButton.Left) || under is not { } key || _pressedOn != key)
        {
            return;
        }

        _pressedOn = null;
        if (content.At(layer, KeyMapContent.LeftOf(key)) is { Run: { } run } action)
        {
            _open = null;
            try
            {
                run();
            }
            catch (Exception exception)
            {
                // Code of a module: what goes wrong there must not take the window with it.
                logger.Error("The key of {0} in the panel {1} failed: {2}", action.Id, frame.Panel, exception.ToString());
            }
        }
        else if (KeyMapContent.ModifierOf(key) is var modifier and not KeyModifiers.None)
        {
            _open = open with { Latched = open.Latched ^ modifier, Stays = true };
        }
    }

    private string Text(string name, string english, params ReadOnlySpan<object> values)
    {
        var text = texts?.Fetch($"keymap.{name}", english) ?? english;
        for (var i = 0; i < values.Length; i++)
        {
            text = text.Replace($"{{{i}}}", values[i].ToString());
        }

        return text;
    }
}
