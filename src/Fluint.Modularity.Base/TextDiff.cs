//
// TextDiff.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Fluint.Layer.Approvals;

namespace Fluint.Modularity.Base;

/// <summary>Which files and lines are different between two versions, for a person to read before they allow the new one.</summary>
/// <remarks>
///     The text was written by somebody the reader may not trust. Characters that are invisible or that change the order of
///     the letters around them are written out as <c>&lt;U+202E&gt;</c>, so that code cannot look like something else.
/// </remarks>
internal static class TextDiff
{
    private const int Context = 3;

    // Comparing takes lines times lines. Above this, everything between the first and the last difference counts as changed.
    private const long LargestComparison = 4_000_000;

    public static IReadOnlyList<ApprovalChange> Compare(IReadOnlyDictionary<string, byte[]> old, IReadOnlyDictionary<string, byte[]> @new)
    {
        var changes = new List<ApprovalChange>();
        foreach (var path in old.Keys.Union(@new.Keys).Order(StringComparer.Ordinal))
        {
            var before = old.GetValueOrDefault(path);
            var after = @new.GetValueOrDefault(path);
            if (before is null || after is null || !before.AsSpan().SequenceEqual(after))
            {
                changes.Add(Compare(Visible(path), before, after));
            }
        }

        return changes;
    }

    /// <summary>One line of text as it really is.</summary>
    public static string Visible(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value == '\t')
            {
                result.Append("    ");
            }
            else if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator
                     or UnicodeCategory.ParagraphSeparator or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned)
            {
                result.Append(CultureInfo.InvariantCulture, $"<U+{rune.Value:X4}>");
            }
            else
            {
                result.Append(rune.ToString());
            }
        }

        return result.ToString();
    }

    private static ApprovalChange Compare(string path, byte[]? before, byte[]? after)
    {
        if (LinesOf(before) is not { } old || LinesOf(after) is not { } @new)
        {
            return new ApprovalChange(path,
                [new ApprovalLine(ApprovalMark.Note, $"Not text, so its content cannot be shown: {after?.Length ?? 0} bytes.")], 0, 0);
        }

        var lines = Shorten(Lines(old, @new));
        return new ApprovalChange(path, lines, lines.Count(line => line.Mark == ApprovalMark.Added),
            lines.Count(line => line.Mark == ApprovalMark.Removed));
    }

    // Null for something that is not text. A file that is not there has no lines.
    private static string[]? LinesOf(byte[]? content)
    {
        if (content is null || content.Length == 0)
        {
            return [];
        }

        try
        {
            var text = new UTF8Encoding(false, true).GetString(content);
            if (text.Contains('\0'))
            {
                return null;
            }

            // The end of the last line does not begin another one.
            text = text.TrimStart('\uFEFF').Replace("\r\n", "\n");
            text = text.EndsWith('\n') ? text[..^1] : text;
            // C# also ends a line at these, so code after them is not part of a comment.
            return [.. text.Split('\n', '\r', '\u0085', '\u2028', '\u2029').Select(Visible)];
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    private static List<ApprovalLine> Lines(string[] old, string[] @new)
    {
        var start = 0;
        while (start < old.Length && start < @new.Length && old[start] == @new[start])
        {
            start++;
        }

        var end = 0;
        while (end < old.Length - start && end < @new.Length - start && old[^(end + 1)] == @new[^(end + 1)])
        {
            end++;
        }

        var result = new List<ApprovalLine>();
        result.AddRange(old[..start].Select(line => new ApprovalLine(ApprovalMark.Same, line)));
        Middle(old[start..^end], @new[start..^end], result);
        result.AddRange(old[^end..].Select(line => new ApprovalLine(ApprovalMark.Same, line)));
        return result;
    }

    private static void Middle(string[] old, string[] @new, List<ApprovalLine> result)
    {
        var (i, j) = (0, 0);
        if ((long)old.Length * @new.Length <= LargestComparison)
        {
            // How many lines the rests have in common, from each pair of positions on.
            var common = new int[old.Length + 1, @new.Length + 1];
            for (var a = old.Length - 1; a >= 0; a--)
            {
                for (var b = @new.Length - 1; b >= 0; b--)
                {
                    common[a, b] = old[a] == @new[b] ? common[a + 1, b + 1] + 1 : Math.Max(common[a + 1, b], common[a, b + 1]);
                }
            }

            while (i < old.Length && j < @new.Length)
            {
                if (old[i] == @new[j])
                {
                    result.Add(new ApprovalLine(ApprovalMark.Same, old[i++]));
                    j++;
                }
                else if (common[i + 1, j] >= common[i, j + 1])
                {
                    result.Add(new ApprovalLine(ApprovalMark.Removed, old[i++]));
                }
                else
                {
                    result.Add(new ApprovalLine(ApprovalMark.Added, @new[j++]));
                }
            }
        }

        result.AddRange(old[i..].Select(line => new ApprovalLine(ApprovalMark.Removed, line)));
        result.AddRange(@new[j..].Select(line => new ApprovalLine(ApprovalMark.Added, line)));
    }

    // Leaves out the long stretches in which nothing changed.
    private static IReadOnlyList<ApprovalLine> Shorten(List<ApprovalLine> lines)
    {
        var isNear = new bool[lines.Count];
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].Mark != ApprovalMark.Same)
            {
                Array.Fill(isNear, true, Math.Max(i - Context, 0), Math.Min(i + Context + 1, lines.Count) - Math.Max(i - Context, 0));
            }
        }

        var result = new List<ApprovalLine>();
        var skipped = 0;
        for (var i = 0; i <= lines.Count; i++)
        {
            if (i < lines.Count && !isNear[i])
            {
                skipped++;
                continue;
            }

            if (skipped > 0)
            {
                result.Add(new ApprovalLine(ApprovalMark.Note, $"{skipped} line(s) without a change"));
                skipped = 0;
            }

            if (i < lines.Count)
            {
                result.Add(lines[i]);
            }
        }

        // The bytes differ but the lines do not: other line ends, or a mark at the start of the file.
        return lines.TrueForAll(line => line.Mark == ApprovalMark.Same)
            ? [new ApprovalLine(ApprovalMark.Note, "Only the line ends are different.")]
            : result;
    }
}
