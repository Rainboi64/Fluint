//
// TypedNumber.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Localization;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Tools;

/// <summary>A number that is typed while the mouse is doing something, with no text field anywhere.</summary>
internal sealed class TypedNumber
{
    private const int Longest = 12;

    private static readonly (Key Key, char Sign)[] Keys =
    [
        .. Enumerable.Range(0, 10).SelectMany(digit => ((Key, char)[])[(Key.D0 + digit, (char)('0' + digit)), (Key.KeyPad0 + digit, (char)('0' + digit))]),
        (Key.Period, '.'), (Key.Comma, '.'), (Key.KeyPadDecimal, '.'), (Key.Minus, '-'), (Key.KeyPadSubtract, '-'), (Key.Backspace, '\b')
    ];

    /// <summary>What was typed so far, for showing it. Empty when nothing was.</summary>
    public string Text
    {
        get;
        private set;
    } = "";

    /// <summary>The number, or null when nothing was typed. Half a number, such as "-", is 0.</summary>
    public float? Value => Text.Length == 0 ? null
        : float.TryParse(Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : 0;

    public void Clear()
    {
        Text = "";
    }

    /// <summary>What its keys do, for <see cref="Fluint.Layer.Levels.Map.IMapTool.ActionsOf" />.</summary>
    /// <param name="texts">The translations.</param>
    /// <param name="title">What the number is for.</param>
    /// <param name="brief">The same in a word.</param>
    /// <param name="isPositive">When a minus means nothing here.</param>
    public IEnumerable<PanelAction> Actions(ILocalizationManager? texts, string title, string brief, bool isPositive = false)
    {
        yield return new PanelAction("digits", title, null) { Short = brief, IsForNow = true, Keys = [.. Keys.Where(key => key.Sign != '\b' && !(isPositive && key.Sign == '-')).Select(key => KeyStroke.Of(key.Key))] };
        if (Text.Length > 0)
        {
            yield return new PanelAction("digits.back", texts.Text("now.digit_back", "Take the last digit back"), null) { Short = texts.Text("now.digit_back.short", "Digit back"), IsForNow = true, Keys = [KeyStroke.Of(Key.Backspace)] };
        }
    }

    /// <summary>Takes the digits of this frame. True when there were any, or a Backspace that had something to take away.</summary>
    /// <param name="input">Its keyboard is not marked as used.</param>
    /// <param name="isPositive">When a minus means nothing here.</param>
    public bool Take(InputFrame input, bool isPositive = false)
    {
        var before = Text;
        if (input.Raw.IsCommandHeld())
        {
            return false; // Cmd+1 opens a panel.
        }

        foreach (var (key, sign) in Keys)
        {
            if (input.IsKeyJustPressed(key) && !(isPositive && sign == '-'))
            {
                Text = sign switch
                {
                    '-' => Text.StartsWith('-') ? Text[1..] : "-" + Text,
                    '\b' => Text.Length > 0 ? Text[..^1] : "",
                    '.' when Text.Contains('.') => Text,
                    _ => Text.Length < Longest ? Text + sign : Text
                };
            }
        }

        return Text != before;
    }
}
