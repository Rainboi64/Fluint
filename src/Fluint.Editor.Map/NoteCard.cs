//
// NoteCard.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;

namespace Fluint.Editor.Map;

/// <summary>A small card that stands above or below something in a view: a sentence and a row of buttons. What it says never changes, so it is laid out once.</summary>
internal sealed class NoteCard
{
    /// <summary>The size of the words beside the sentence.</summary>
    public const float Small = 12;

    private const float Most = 250, Padding = 10, Line = 17, ButtonHeight = 22, ButtonGap = 4, CloseWidth = 16, Tip = 6, Gap = 10;

    // The name of the view and the buttons for its look are above it.
    private const float Top = 30;

    private readonly List<string> _sentence = [];
    private readonly List<Button> _buttons = [];

    private sealed record Button(string Id, string Text, bool IsMain, Vector2 From, float Width);

    /// <summary>Where it is in a view.</summary>
    public readonly record struct Place(NoteCard Card, Vector2 From, bool IsAbove, float Middle);

    /// <param name="sentence">What it says.</param>
    /// <param name="buttons">By id. The ones that do something come first.</param>
    /// <param name="main">How many of them do something and stand out.</param>
    /// <param name="close">The id of the little cross.</param>
    /// <param name="widthOf">Measures text.</param>
    public NoteCard(string sentence, IReadOnlyList<(string Id, string Text)> buttons, int main, string close, Func<string, float, float> widthOf)
    {
        var width = 0f;
        foreach (var word in sentence.Split(' '))
        {
            if (_sentence.Count > 0 && widthOf($"{_sentence[^1]} {word}", 13) <= Most - Padding * 2 - CloseWidth)
            {
                _sentence[^1] = $"{_sentence[^1]} {word}";
            }
            else
            {
                _sentence.Add(word);
            }

            width = Math.Max(width, widthOf(_sentence[^1], 13) + CloseWidth);
        }

        var at = new Vector2(Padding, Padding + _sentence.Count * Line + 5);
        for (var i = 0; i < buttons.Count; i++)
        {
            // A button without a surface begins where the sentence does.
            var isMain = i < main;
            var own = widthOf(buttons[i].Text, Small) + 16;
            var from = at.X <= Padding && !isMain ? at with { X = Padding - 8 } : at;
            if (from.X > Padding && from.X + own > Most - Padding)
            {
                from = new Vector2(isMain ? Padding : Padding - 8, at.Y + ButtonHeight + ButtonGap);
            }

            _buttons.Add(new Button(buttons[i].Id, buttons[i].Text, isMain, from, own));
            at = new Vector2(from.X + own + ButtonGap, from.Y);
            width = Math.Max(width, from.X + own - Padding);
        }

        Size = new Vector2(MathF.Ceiling(width + Padding * 2), at.Y + ButtonHeight + Padding - 3);
        _buttons.Add(new Button(close, "", false, new Vector2(Size.X - CloseWidth - 4, 5), CloseWidth));
    }

    public Vector2 Size
    {
        get;
    }

    /// <summary>Above an object, or below it when there is no room, and always inside the view.</summary>
    /// <param name="view">The view.</param>
    /// <param name="least">The corner of the object on the screen with the smallest numbers.</param>
    /// <param name="most">The opposite corner.</param>
    public Place In(MapView view, Vector2 least, Vector2 most)
    {
        var middle = Math.Clamp((least.X + most.X) / 2, 8, Math.Max(8, view.Size.X - 8));
        var isAbove = least.Y - Gap - Size.Y >= Top || most.Y + Gap + Size.Y > view.Size.Y - 40;
        var from = new Vector2(middle - Size.X / 2, isAbove ? least.Y - Gap - Size.Y : most.Y + Gap);
        return new Place(this, new Vector2(MathF.Round(Math.Clamp(from.X, 8, Math.Max(8, view.Size.X - Size.X - 8))), MathF.Round(Math.Clamp(from.Y, Top, Math.Max(Top, view.Size.Y - Size.Y - 40)))), isAbove, middle);
    }

    /// <summary>The id of the button at a point of the card, or null.</summary>
    public string? At(Vector2 point)
    {
        foreach (var button in _buttons)
        {
            if (point.X >= button.From.X && point.Y >= button.From.Y && point.X < button.From.X + button.Width && point.Y < button.From.Y + ButtonHeight)
            {
                return button.Id;
            }
        }

        return null;
    }

    public void Draw(IMapPainter painter, Place place, string? hot)
    {
        var (from, to) = (place.From, place.From + Size);
        // A line around it, so that it does not melt into what is behind.
        painter.Fill(from - new Vector2(1, 1), to + new Vector2(1, 1), ThemeColor.Border, 1, 4);
        var tip = Math.Clamp(place.Middle, from.X + 12, to.X - 12);
        var (edge, end) = place.IsAbove ? (to.Y, to.Y + Tip) : (from.Y, from.Y - Tip);
        painter.Triangle(new Vector2(tip - Tip, edge), new Vector2(tip + Tip, edge), new Vector2(tip, end), ThemeColor.Raised);
        painter.Fill(from, to, ThemeColor.Raised, 1, 3);
        for (var i = 0; i < _sentence.Count; i++)
        {
            painter.Text(from + new Vector2(Padding, Padding - 2 + i * Line), _sentence[i], ThemeColor.Text);
        }

        foreach (var button in _buttons)
        {
            var (corner, isHot) = (from + button.From, button.Id == hot);
            var color = button.IsMain ? ThemeColor.Accent : isHot ? ThemeColor.Text : ThemeColor.Muted;
            if (button.Text.Length == 0)
            {
                var middle = corner + new Vector2(button.Width / 2, button.Width / 2);
                painter.Line(middle - new Vector2(3, 3), middle + new Vector2(3, 3), color, 1.2f);
                painter.Line(middle + new Vector2(-3, 3), middle + new Vector2(3, -3), color, 1.2f);
                continue;
            }

            if (button.IsMain || isHot)
            {
                painter.Fill(corner, corner + new Vector2(button.Width, ButtonHeight), button.IsMain ? ThemeColor.Accent : ThemeColor.Hover, button.IsMain ? isHot ? 0.3f : 0.18f : 1, 3);
            }

            painter.Text(corner + new Vector2(8, (ButtonHeight - Small) / 2 - 1), button.Text, color, Small);
        }
    }
}
