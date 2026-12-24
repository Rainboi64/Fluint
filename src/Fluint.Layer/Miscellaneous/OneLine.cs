//
// OneLine.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Globalization;
using System.Text;

namespace Fluint.Layer.Miscellaneous;

/// <summary>Makes a text from outside, such as the name an agent gives itself, fit to be shown between other texts.</summary>
public static class OneLine
{
    /// <summary>
    ///     The text on one line, without characters that cannot be seen. Those can hide a part of it, or turn the direction
    ///     of what stands next to it.
    /// </summary>
    /// <param name="text">May be null.</param>
    /// <param name="longest">In characters. A longer text is cut and ends with "...".</param>
    public static string Of(string? text, int longest)
    {
        var line = new StringBuilder();
        foreach (var rune in (text ?? "").EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune))
            {
                if (line.Length > 0 && line[^1] != ' ')
                {
                    line.Append(' ');
                }
            }
            else if (rune != Rune.ReplacementChar && Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.Control or UnicodeCategory.Format
                         or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned))
            {
                line.Append(rune.ToString());
            }

            // Whoever sends a megabyte does not get to have it read to the end.
            if (line.Length > longest)
            {
                var end = longest - 3;
                return line.ToString(0, char.IsHighSurrogate(line[end - 1]) ? end - 1 : end).TrimEnd() + "...";
            }
        }

        return line.ToString().TrimEnd();
    }
}
