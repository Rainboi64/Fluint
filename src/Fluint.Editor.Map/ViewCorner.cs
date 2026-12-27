//
// ViewCorner.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map;

/// <summary>The corner of every view: a button with its direction, one with its look, and an arrow for the menu with everything else.</summary>
/// <remarks>A click on a button opens a small row with all there are. A second click or the letter beside a name chooses one, as on the wheel.</remarks>
public sealed class ViewCorner(MapController map, LookChoice looks, ViewSwitch views)
{
    private const float Left = 4, Top = 4, Height = 21, Padding = 7, Gap = 2, ArrowWidth = 16, KeyWidth = 15, KeySize = 11;

    // How close to the buttons the mouse has to be before a finished picture shows them, in points.
    private const float Near = 60;

    // Where everything was drawn the last time, by view.
    private readonly Dictionary<string, Buttons> _buttons = [];
    private readonly List<(ViewChoice Choice, Vector2 From, Vector2 To)> _row = [];
    private (string View, bool IsLook)? _open;

    private readonly record struct Buttons(float Direction, float Look, float End);

    private enum Part
    {
        None,
        Direction,
        Look,
        Menu
    }

    /// <summary>Whether the row of a view is open.</summary>
    public bool IsOpen => _open != null;

    /// <summary>How much of the top of a view the buttons take.</summary>
    internal float WidthIn(string view)
    {
        return _buttons.GetValueOrDefault(view).End;
    }

    /// <summary>Whether a point of a view is on a button or on the open row, so that the mouse is not for the level there.</summary>
    internal bool IsAt(string view, Vector2 point)
    {
        return PartAt(view, point) != Part.None || ChoiceAt(view, point) != null;
    }

    internal void Close()
    {
        _open = null;
    }

    /// <summary>The letters of the open row. Everybody else hears nothing of the keys meanwhile.</summary>
    /// <returns>Whether the row was open.</returns>
    internal bool Type(InputFrame frame)
    {
        if (_open is not { } open)
        {
            return false;
        }

        if (!map.State.Panes.ContainsKey(open.View))
        {
            Close();
            return false;
        }

        if (!frame.KeyboardAvailable || frame.Raw.IsCommandHeld() || frame.Raw.IsAltHeld())
        {
            return true;
        }

        if (map.Keys.IsPressed(frame, MapKeys.Cancel, true))
        {
            Close();
        }
        else
        {
            foreach (var choice in ChoicesOf(open.View, open.IsLook))
            {
                if (frame.IsKeyJustPressed(choice.Letter))
                {
                    Close();
                    choice.Run();
                    break;
                }
            }
        }

        frame.ConsumeKeyboard();
        return true;
    }

    /// <summary>What the keys do while a row is open: its letters, and nothing else. Null when none is.</summary>
    internal IReadOnlyList<PanelAction>? ActionsNow()
    {
        return _open is not { } open ? null :
        [
            ToolKeys.Of(map, "escape", map.Texts.Text("now.escape.row", "Close the row"), MapKeys.Cancel, map.Texts.Text("now.escape.row.short", "Close")),
            .. ChoicesOf(open.View, open.IsLook).Where(choice => choice.Letter != Key.Unknown).Select(choice => new PanelAction($"row.{choice.Name}", choice.Title, () =>
            {
                Close();
                choice.Run();
            }) { Keys = [KeyStroke.Of(choice.Letter)], IsForNow = true })
        ];
    }

    /// <summary>A click with the left button. The right one opens the menu, wherever it was in the corner.</summary>
    /// <returns>Whether the menu with everything opens.</returns>
    internal bool Click(string view, Vector2 point)
    {
        if (ChoiceAt(view, point) is { } choice)
        {
            Close();
            choice.Run();
            return false;
        }

        var part = PartAt(view, point);
        (string, bool)? wanted = part is Part.Direction or Part.Look ? (view, part == Part.Look) : null;
        _open = _open == wanted ? null : wanted;
        return part == Part.Menu;
    }

    private IReadOnlyList<ViewChoice> ChoicesOf(string view, bool isLook)
    {
        return isLook ? views.Looks(view) : views.Directions(view);
    }

    private Part PartAt(string view, Vector2 point)
    {
        if (point.X < Left || point.Y < Top || point.Y >= Top + Height || !_buttons.TryGetValue(view, out var buttons))
        {
            return Part.None;
        }

        return point.X < buttons.Direction ? Part.Direction : point.X < buttons.Look ? Part.Look : point.X < buttons.End ? Part.Menu : Part.None;
    }

    private ViewChoice? ChoiceAt(string view, Vector2 point)
    {
        if (_open?.View == view)
        {
            foreach (var (choice, from, to) in _row)
            {
                if (point.X >= from.X && point.Y >= from.Y && point.X < to.X && point.Y < to.Y)
                {
                    return choice;
                }
            }
        }

        return null;
    }

    /// <summary>
    ///     Draws it. The words of the view that the keys work in are brighter. In a finished picture there is only something while the mouse is near.
    /// </summary>
    internal void Draw(ICanvas canvas, string view, string title, bool isActive)
    {
        var look = looks.TitleOf(looks.ShownIn(view));
        var first = Left + Padding + canvas.WidthOf(title) + Padding;
        var second = first + Gap + Padding + canvas.WidthOf(look) + Padding;
        _buttons[view] = new Buttons(first, second, second + Gap + ArrowWidth);
        var end = second + Gap + ArrowWidth;
        var isPointed = map.PointedView == view;
        var isOpen = _open?.View == view;
        if (looks.IsFinished(view) && !isOpen && !(isPointed && map.Pointer.X < end + Near && map.Pointer.Y < Top + Height + Near))
        {
            return;
        }

        var hot = isPointed ? PartAt(view, map.Pointer) : Part.None;
        Button(Part.Direction, Left, first, title, isActive ? ThemeColor.Text : ThemeColor.Muted);
        Button(Part.Look, first + Gap, second, look, looks.IsWrong(view) ? ThemeColor.Problem : ThemeColor.Muted);
        Button(Part.Menu, second + Gap, end, null, ThemeColor.Muted);
        if (isOpen)
        {
            Row(canvas, view, _open!.Value.IsLook, _open.Value.IsLook ? first + Gap : Left);
        }

        return;

        // The plate makes the words readable over a bright wall as well.
        void Button(Part part, float from, float to, string? text, ThemeColor color)
        {
            var isHot = hot == part || (isOpen && part == (_open!.Value.IsLook ? Part.Look : Part.Direction));
            canvas.Fill(new Vector2(from, Top), new Vector2(to, Top + Height), isHot ? ThemeColor.Hover : ThemeColor.Backdrop, isHot ? 0.95f : 0.6f, 2);
            color = isHot && color != ThemeColor.Problem ? ThemeColor.Text : color;
            if (text != null)
            {
                canvas.Text(new Vector2(from + Padding, Top + 3), text, color);
                return;
            }

            var middle = new Vector2((from + to) / 2, Top + Height / 2);
            canvas.Triangle(middle + new Vector2(-3.5f, -2), middle + new Vector2(3.5f, -2), middle + new Vector2(0, 2.5f), color);
        }
    }

    // The names with their letters, side by side, and in a second line what does not fit.
    private void Row(ICanvas canvas, string view, bool isLook, float left)
    {
        _row.Clear();
        var at = new Vector2(left, Top + Height + 3);
        foreach (var choice in ChoicesOf(view, isLook))
        {
            var width = Padding + KeyWidth + 5 + canvas.WidthOf(choice.Title) + Padding;
            if (at.X + width > canvas.Size.X - Left && at.X > left)
            {
                at = new Vector2(left, at.Y + Height + Gap);
            }

            _row.Add((choice, at, at + new Vector2(width, Height)));
            at.X += width + Gap;
        }

        foreach (var (choice, from, to) in _row)
        {
            var isHot = map.PointedView == view && map.Pointer.X >= from.X && map.Pointer.Y >= from.Y && map.Pointer.X < to.X && map.Pointer.Y < to.Y;
            canvas.Fill(from, to, isHot ? ThemeColor.Hover : ThemeColor.Field, 0.95f, 2);
            var key = from + new Vector2(Padding - 2, 3);
            canvas.Fill(key, key + new Vector2(KeyWidth, Height - 6), ThemeColor.Pressed, 1, 2);
            var letter = choice.Letter == Key.Unknown ? "" : KeyNames.OnKeyboard(choice.Letter);
            canvas.Text(key + new Vector2((KeyWidth - canvas.WidthOf(letter, KeySize)) / 2, 1), letter, ThemeColor.Muted, KeySize);
            canvas.Text(from + new Vector2(Padding + KeyWidth + 5, 3), choice.Title, choice.IsSet == true ? ThemeColor.Accent : isHot ? ThemeColor.Text : ThemeColor.Muted);
        }
    }
}
