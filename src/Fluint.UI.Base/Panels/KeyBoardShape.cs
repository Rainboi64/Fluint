//
// KeyBoardShape.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;

namespace Fluint.UI.Base.Panels;

/// <summary>Where the keys of the drawn keyboard are, in units of one letter key.</summary>
internal static class KeyBoardShape
{
    /// <summary>How wide and how high all of it is. Esc stands above it.</summary>
    public const float Width = 14.5f, Height = 5;

    /// <summary>One key of the picture.</summary>
    /// <param name="Key">Which one.</param>
    /// <param name="Corner">Its upper left corner.</param>
    /// <param name="Size">How large it is, with the gap to the next one.</param>
    public sealed record Place(Key Key, Vector2 Corner, Vector2 Size);

    /// <summary>All keys, from the upper left to the lower right.</summary>
    /// <param name="isMac">Whether Cmd stands beside the space bar, and not Ctrl at the border.</param>
    public static IReadOnlyList<Place> Of(bool isMac)
    {
        var all = new List<Place>();
        Row(0, [(Key.GraveAccent, 1), .. Letters(Key.D1, Key.D2, Key.D3, Key.D4, Key.D5, Key.D6, Key.D7, Key.D8, Key.D9, Key.D0, Key.Minus, Key.Equal), (Key.Backspace, 1.5f)]);
        Row(1, [(Key.Tab, 1.5f), .. Letters(Key.Q, Key.W, Key.E, Key.R, Key.T, Key.Y, Key.U, Key.I, Key.O, Key.P, Key.LeftBracket, Key.RightBracket, Key.Backslash)]);
        Row(2, [(Key.CapsLock, 1.8f), .. Letters(Key.A, Key.S, Key.D, Key.F, Key.G, Key.H, Key.J, Key.K, Key.L, Key.Semicolon, Key.Apostrophe), (Key.Enter, 1.7f)]);
        Row(3, [(Key.LeftShift, 2.25f), .. Letters(Key.Z, Key.X, Key.C, Key.V, Key.B, Key.N, Key.M, Key.Comma, Key.Period, Key.Slash), (Key.RightShift, 2.25f)]);
        var x = Row(4, isMac
            ? [(Key.LeftControl, 1.25f), (Key.LeftAlt, 1.25f), (Key.LeftSuper, 1.5f), (Key.Space, 4.75f), (Key.RightSuper, 1.5f), (Key.RightAlt, 1.25f)]
            : [(Key.LeftControl, 1.25f), (Key.LeftSuper, 1.25f), (Key.LeftAlt, 1.25f), (Key.Space, 5.25f), (Key.RightAlt, 1.25f), (Key.RightControl, 1.25f)]);
        all.Add(new Place(Key.Left, new Vector2(x, 4), new Vector2(1, 1)));
        all.Add(new Place(Key.Up, new Vector2(x + 1, 4), new Vector2(1, 0.5f)));
        all.Add(new Place(Key.Down, new Vector2(x + 1, 4.5f), new Vector2(1, 0.5f)));
        all.Add(new Place(Key.Right, new Vector2(x + 2, 4), new Vector2(1, 1)));
        return all;

        float Row(int row, IReadOnlyList<(Key Key, float Width)> keys)
        {
            var at = 0f;
            foreach (var (key, width) in keys)
            {
                all.Add(new Place(key, new Vector2(at, row), new Vector2(width, 1)));
                at += width;
            }

            return at;
        }
    }

    private static IEnumerable<(Key, float)> Letters(params Key[] keys)
    {
        foreach (var key in keys)
        {
            yield return (key, 1);
        }
    }
}
