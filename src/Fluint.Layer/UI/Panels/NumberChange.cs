//
// NumberChange.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;

namespace Fluint.Layer.UI.Panels;

/// <summary>
///     What somebody typed into a field for a number, as something to do to a number: <c>2.5+0.25</c> makes every one 2.75, <c>+1</c>
///     adds 1 to each, and <c>*2</c> doubles each. So one field can change many things that have different values.
/// </summary>
/// <param name="Times">The old number is multiplied by this. 0 when it does not matter any more.</param>
/// <param name="Plus">And this is added.</param>
public readonly record struct NumberChange(double Times, double Plus)
{
    // Of brackets in brackets. Nobody needs as many, and without a limit a long text could end the program.
    private const int Deepest = 20;

    /// <summary>One number for all.</summary>
    public static NumberChange To(double number)
    {
        return new NumberChange(0, number);
    }

    /// <summary>Whether a text has something to calculate in it, rather than one number.</summary>
    public static bool IsSum(string text)
    {
        return !double.TryParse(text.Replace(',', '.'), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite
            | NumberStyles.AllowExponent | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _) || text.TrimStart().StartsWith('+');
    }

    /// <summary>What becomes of a number.</summary>
    public double Of(double before)
    {
        return Times == 0 ? Plus : before * Times + Plus;
    }

    /// <inheritdoc cref="Of(double)" />
    public float Of(float before)
    {
        // Through text, because 0.1f as a double is 0.10000000149, and a person would see that in the sum.
        return (float)(Times == 0 ? Plus : Math.Round(Of(double.Parse(before.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)), 6));
    }

    /// <summary>
    ///     Reads a number or a sum with <c>+ - * /</c> and brackets. One that begins with <c>+</c>, <c>*</c> or <c>/</c> goes on from the
    ///     old number; <c>-1</c> is a number below zero.
    /// </summary>
    /// <param name="text">What was typed. A comma counts as a point.</param>
    /// <param name="unit">May stand behind each number, or null.</param>
    /// <param name="change">What it says.</param>
    /// <returns>False when it is something else, or divides by nothing.</returns>
    public static bool TryParse(string text, string? unit, out NumberChange change)
    {
        change = default;
        var words = new List<(char Sign, double Number)>();
        if (!Split(text, unit, words) || words.Count == 0)
        {
            return false;
        }

        var place = 0;
        var isMore = words[0].Sign is '+' or '*' or '/';
        if (Sum(words, ref place, isMore ? new NumberChange(1, 0) : null, 0) is not { } result || place < words.Count
            || !double.IsFinite(result.Times) || !double.IsFinite(result.Plus))
        {
            return false;
        }

        change = result;
        return true;
    }

    private static bool Split(string text, string? unit, List<(char Sign, double Number)> words)
    {
        // A comma is what a German or Arabic keyboard has beside the zero.
        text = text.Replace(',', '.');
        for (var i = 0; i < text.Length;)
        {
            if (char.IsWhiteSpace(text[i]))
            {
                i++;
            }
            else if (text[i] is '+' or '-' or '*' or '/' or '(' or ')')
            {
                words.Add((text[i++], 0));
            }
            else
            {
                var end = i;
                while (end < text.Length && (char.IsAsciiDigit(text[end]) || text[end] == '.'))
                {
                    end++;
                }

                // 1e-3, but not the unit that a number may have behind it.
                if (end > i && end < text.Length && text[end] is 'e' or 'E')
                {
                    var power = end + 1 < text.Length && text[end + 1] is '+' or '-' ? end + 2 : end + 1;
                    if (power < text.Length && char.IsAsciiDigit(text[power]))
                    {
                        for (end = power; end < text.Length && char.IsAsciiDigit(text[end]);)
                        {
                            end++;
                        }
                    }
                }

                if (!double.TryParse(text.AsSpan(i, end - i), NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                {
                    return false;
                }

                words.Add((' ', number));
                i = end;
                var behind = text.AsSpan(i).TrimStart();
                if (unit is { Length: > 0 } && behind.StartsWith(unit, StringComparison.OrdinalIgnoreCase))
                {
                    i = text.Length - behind.Length + unit.Length;
                }
            }
        }

        return true;
    }

    // Every part of a sum is again "the old number times this, plus that", so it can be calculated without knowing that number.
    private static NumberChange? Sum(List<(char Sign, double Number)> words, ref int place, NumberChange? first, int depth)
    {
        var sum = Product(words, ref place, first, depth);
        while (sum is { } left && place < words.Count && words[place].Sign is '+' or '-')
        {
            var sign = words[place++].Sign == '+' ? 1 : -1;
            sum = Product(words, ref place, null, depth) is { } right ? new NumberChange(left.Times + sign * right.Times, left.Plus + sign * right.Plus) : null;
        }

        return sum;
    }

    private static NumberChange? Product(List<(char Sign, double Number)> words, ref int place, NumberChange? first, int depth)
    {
        var product = first ?? One(words, ref place, depth);
        while (product is { } left && place < words.Count && words[place].Sign is '*' or '/')
        {
            var isTimes = words[place++].Sign == '*';
            // Only the first part can have the old number in it.
            product = One(words, ref place, depth) is not { } right || (!isTimes && right.Plus == 0) ? null
                : isTimes ? new NumberChange(left.Times * right.Plus, left.Plus * right.Plus)
                : new NumberChange(left.Times / right.Plus, left.Plus / right.Plus);
        }

        return product;
    }

    private static NumberChange? One(List<(char Sign, double Number)> words, ref int place, int depth)
    {
        if (place >= words.Count || depth > Deepest)
        {
            return null;
        }

        var (sign, number) = words[place++];
        switch (sign)
        {
            case ' ':
                return To(number);
            case '-':
                return One(words, ref place, depth + 1) is { } other ? To(-other.Plus) : null;
            case '(' when Sum(words, ref place, null, depth + 1) is { } inside && place < words.Count && words[place].Sign == ')':
                place++;
                return inside;
            default:
                return null;
        }
    }
}

/// <summary>One of the numbers that <see cref="IPanelUi.Numbers" /> shows side by side.</summary>
/// <param name="Id">Unique in the panel. An agent uses it like any other number.</param>
/// <param name="Letter">What stands in front of it and can be dragged: a letter, or a very short word.</param>
/// <param name="Value">The number, or null when the things it belongs to have different ones.</param>
/// <param name="Label">What it is, in words, for the hint and for agents.</param>
public sealed record PanelNumber(string Id, string Letter, double? Value, string Label)
{
    /// <summary>The colour of the letter.</summary>
    public ThemeColor Color
    {
        get;
        init;
    } = ThemeColor.Muted;

    /// <summary>The lowest it can be.</summary>
    public double? Min
    {
        get;
        init;
    }

    /// <summary>The highest it can be.</summary>
    public double? Max
    {
        get;
        init;
    }

    /// <summary>How much one point of a drag changes.</summary>
    public double Step
    {
        get;
        init;
    } = 0.05;

    /// <summary>Such as "m". It can be typed after the number, and an agent is told.</summary>
    public string? Unit
    {
        get;
        init;
    }

    /// <summary>Shown when the mouse rests on it, after the label.</summary>
    public string? Hint
    {
        get;
        init;
    }
}
