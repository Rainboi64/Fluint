//
// Colors.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;

namespace Fluint.Editor.Map.Others;

/// <summary>Finds a colour for somebody else that nobody takes for the person's own things, whatever the theme is.</summary>
/// <remarks>
///     Distances are measured in Oklab, where the same number looks like about the same difference between any two colours:
///     0.02 can just be seen beside each other, and 0.1 is clearly another colour.
/// </remarks>
internal static class Colors
{
    /// <summary>How far a colour has to be from what is the person's own, from the ground of the views, and from everybody else.</summary>
    public const float FromOwn = 0.13f, FromGround = 0.2f, FromOthers = 0.09f;

    /// <summary>What the editor uses for the person's own things: the selection, what they are building, and what a click would take.</summary>
    public static readonly ThemeColor[] Own =
        [ThemeColor.Accent, ThemeColor.AccentHover, ThemeColor.AccentPressed, ThemeColor.Pending, ThemeColor.Hovered];

    // After the colour that the theme has for others. The later ones are darker, for a theme with a light ground.
    private static readonly uint[] More =
    [
        0x6FB7FF, 0xFF8A5C, 0xD8E35A, 0x9C8CFF, 0x1F8A8A, 0xC77A1E, 0x5E8F2E, 0x3D7BE8, 0xE0483E, 0xB3264A, 0x8A5BE0, 0xB8860B,
        0xFF6FB0, 0x7EE0FF, 0xE34FE0, 0x2ECC9A
    ];

    /// <summary>The first colour that fits, or the one that comes closest to it.</summary>
    /// <param name="wanted">What the host of a shared level gave them, so that they look the same to everybody whose theme allows it.</param>
    public static uint Choose(ThemeValues theme, IReadOnlyCollection<uint> taken, uint? wanted = null)
    {
        var own = Own.Select(role => InOklab(theme[role])).ToList();
        var ground = InOklab(theme[ThemeColor.Pane]);
        var others = taken.Select(InOklab).ToList();
        uint[] all = wanted is { } first ? [first, theme[ThemeColor.Other], .. More] : [theme[ThemeColor.Other], .. More];

        // 1 and more fits. MaxBy takes the first of those that are equally good, so the order of the list counts.
        return all.MaxBy(color =>
        {
            var lab = InOklab(color);
            var fit = Math.Min(own.Min(one => Vector3.Distance(lab, one)) / FromOwn, Vector3.Distance(lab, ground) / FromGround);
            return others.Aggregate(Math.Min(fit, 1), (least, one) => Math.Min(least, Vector3.Distance(lab, one) / FromOthers));
        });
    }

    /// <summary>How different two colours look.</summary>
    public static float Between(uint a, uint b)
    {
        return Vector3.Distance(InOklab(a), InOklab(b));
    }

    /// <summary>What can be read best on a colour: the theme has one very dark and one very light role, whichever way round.</summary>
    public static ThemeColor InkOn(uint color, ThemeValues theme)
    {
        var light = InOklab(color).X;
        return Math.Abs(InOklab(theme[ThemeColor.Text]).X - light) > Math.Abs(InOklab(theme[ThemeColor.Backdrop]).X - light)
            ? ThemeColor.Text : ThemeColor.Backdrop;
    }

    // https://bottosson.github.io/posts/oklab/
    private static Vector3 InOklab(uint color)
    {
        var (r, g, b) = (Linear(color >> 16), Linear(color >> 8), Linear(color));
        var l = MathF.Cbrt(0.4122215f * r + 0.5363325f * g + 0.0514460f * b);
        var m = MathF.Cbrt(0.2119035f * r + 0.6806995f * g + 0.1073970f * b);
        var s = MathF.Cbrt(0.0883025f * r + 0.2817188f * g + 0.6299787f * b);
        return new Vector3(0.2104543f * l + 0.7936178f * m - 0.0040720f * s, 1.9779985f * l - 2.4285922f * m + 0.4505937f * s,
            0.0259040f * l + 0.7827718f * m - 0.8086758f * s);

        static float Linear(uint part)
        {
            var value = (part & 255) / 255f;
            return value <= 0.04045f ? value / 12.92f : MathF.Pow((value + 0.055f) / 1.055f, 2.4f);
        }
    }
}
