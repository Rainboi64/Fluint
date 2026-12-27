//
// KeyDrawing.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.UI.Panels;

/// <summary>What a drawn key says about itself.</summary>
public enum KeyLook
{
    /// <summary>It does nothing now.</summary>
    Dim,

    /// <summary>It works, as always.</summary>
    Plain,

    /// <summary>It belongs to this moment.</summary>
    Now,

    /// <summary>It is down.</summary>
    Down
}

/// <summary>Draws the keys of a keyboard on a canvas. Everybody who draws keys larger than beside a name does it with this, so that a key looks the same everywhere.</summary>
public static class KeyDrawing
{
    // Of the height of a key: the letter alone, the letter above what it does, and what it does.
    private const float Letter = 0.5f, SmallLetter = 0.32f, Does = 0.24f;

    private const float SmallestText = 9;

    /// <summary>How wide a key has to be for its name. Never narrower than it is high.</summary>
    public static float WidthOfKey(this ICanvas canvas, string name, float height)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        return MathF.Max(height, MathF.Ceiling(canvas.WidthOf(name, height * Letter) + height * 0.6f));
    }

    /// <summary>One key.</summary>
    /// <param name="canvas">Where to draw.</param>
    /// <param name="corner">Its upper left corner.</param>
    /// <param name="size">How large it is.</param>
    /// <param name="name">What is on it, see <see cref="Input.KeyNames" />.</param>
    /// <param name="look">How it stands out.</param>
    /// <param name="does">What it does, in one or two words below its name, or null. Words that do not fit are cut.</param>
    /// <param name="opacity">From 0 to 1.</param>
    public static void Key(this ICanvas canvas, Vector2 corner, Vector2 size, string name, KeyLook look = KeyLook.Plain, string? does = null, float opacity = 1)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        var (plate, text) = look switch
        {
            KeyLook.Dim => (ThemeColor.Field, ThemeColor.Faint),
            KeyLook.Now => (ThemeColor.Pressed, ThemeColor.AccentHover),
            KeyLook.Down => (ThemeColor.Accent, ThemeColor.Backdrop),
            _ => (ThemeColor.Pressed, ThemeColor.Muted)
        };
        canvas.Fill(corner, corner + size, plate, opacity, MathF.Min(size.Y * 0.14f, 6));
        var letter = MathF.Max(size.Y * (does == null ? Letter : SmallLetter), SmallestText);
        var middle = corner + size / 2;
        Write(canvas, new Vector2(middle.X, does == null ? middle.Y : corner.Y + size.Y * 0.32f), size.X - 4, name, text, letter, opacity);
        if (does != null)
        {
            Write(canvas, new Vector2(middle.X, corner.Y + size.Y * 0.72f), size.X - 6, does, look == KeyLook.Plain ? ThemeColor.Text : text, MathF.Max(size.Y * Does, SmallestText), opacity);
        }
    }

    /// <summary>Keys side by side, with their middle at a point.</summary>
    /// <returns>How wide all of them are.</returns>
    public static float Keys(this ICanvas canvas, Vector2 middle, IReadOnlyList<(string Name, KeyLook Look)> keys, float height, float opacity = 1)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(keys);
        var gap = height * 0.2f;
        var width = keys.Sum(key => canvas.WidthOfKey(key.Name, height)) + gap * Math.Max(keys.Count - 1, 0);
        var at = middle - new Vector2(width / 2, height / 2);
        foreach (var (name, look) in keys)
        {
            var size = new Vector2(canvas.WidthOfKey(name, height), height);
            canvas.Key(at, size, name, look, opacity: opacity);
            at.X += size.X + gap;
        }

        return width;
    }

    private static void Write(ICanvas canvas, Vector2 middle, float width, string text, ThemeColor color, float size, float opacity)
    {
        var whole = canvas.WidthOf(text, size);
        if (whole > width)
        {
            size = MathF.Max(size * width / whole, SmallestText);
            while (text.Length > 1 && canvas.WidthOf(text, size) > width)
            {
                text = text.EndsWith('…') ? text[..^2] + "…" : text[..^1] + "…";
            }
        }

        CanvasColor shown = color;
        canvas.Text(middle - new Vector2(canvas.WidthOf(text, size), size) / 2, text, shown with { Opacity = opacity }, size);
    }
}
