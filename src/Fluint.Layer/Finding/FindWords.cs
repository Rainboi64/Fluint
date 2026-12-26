//
// FindWords.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Fluint.Layer.Finding;

/// <summary>What was typed, ready to be compared with many names. The same for every source, so that results can be compared.</summary>
/// <remarks>
///     A name fits when every typed word is in it, in any order: at the beginning, at the beginning of a word, as first letters
///     ("sg" for Select group), in the middle, or almost, with a letter wrong, missing, too many or swapped. Other words
///     for the same thing find it too. Safe to use on several
///     threads.
/// </remarks>
public sealed class FindWords
{
    private const double Whole = 100, Start = 90, Word = 80, WordStart = 70, FirstLetters = 60, Inside = 50, OtherWord = 40, Almost = 30, Elsewhere = 20;

    // What was chosen before is lifted by less than one step, so that it wins only against what fits about as well.
    private const double Recent = 9;

    // Longer than any word that somebody types to find something. The rest is compared without mistakes.
    private const int LongestMistake = 24;

    private readonly (string Text, ulong Letters)[] _words;

    public FindWords(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Text = text.Trim();
        _words = [.. Split(Text).Select(word => (word, LettersOf(word)))];
    }

    /// <summary>What was typed, without the spaces around it.</summary>
    public string Text
    {
        get;
    }

    /// <summary>Whether there is nothing to search for.</summary>
    public bool IsEmpty => _words.Length == 0;

    /// <summary>Compares it with a name.</summary>
    /// <param name="name">What the thing is called.</param>
    /// <param name="more">What else is known about it and counts less, such as a description or a folder. It gets no marks.</param>
    /// <param name="otherWords">What else somebody might call it, with spaces between. A name that has the word always counts more. It gets no marks.</param>
    /// <returns>Null when it does not fit.</returns>
    public FindMatch? In(string name, string? more = null, string? otherWords = null)
    {
        var marks = new List<(int At, int Length)>();
        return ScoreOf(name, more, otherWords, marks) is > 0 and var score ? new FindMatch(score, Positions(marks)) : null;
    }

    /// <summary>What something is worth more because it was chosen before.</summary>
    /// <param name="later">How many other things were chosen after it, or a negative number when it never was.</param>
    public static double LiftOf(int later)
    {
        return later < 0 ? 0 : Recent / (1 + later * 0.2);
    }

    /// <summary>The score alone, for many names of which only the best are shown. 0 when it does not fit.</summary>
    public double ScoreOf(string name, string? more = null, string? otherWords = null)
    {
        return ScoreOf(name, more, otherWords, null);
    }

    /// <summary>Whether a score means that every word is the beginning of a word in the name, or nearly: what somebody means who knows what it is called.</summary>
    public static bool IsNamed(double score)
    {
        return score > WordStart - 5;
    }

    private double ScoreOf(string name, string? more, string? otherWords, List<(int At, int Length)>? marks)
    {
        if (IsEmpty || string.IsNullOrEmpty(name))
        {
            return 0;
        }

        var letters = LettersOf(name);
        var sum = 0.0;
        foreach (var (word, wanted) in _words)
        {
            // Most names are out after this one line, which is what makes a search in many thousands of them quick.
            var missing = BitOperations.PopCount(wanted & ~letters);
            var marked = marks?.Count ?? 0;
            var best = missing > MistakesIn(word) ? default : Compare(word, name, missing == 0, marks);
            if (best < OtherWord && otherWords != null && BeginsWord(word, otherWords))
            {
                best = OtherWord;
                marks?.RemoveRange(marked, marks.Count - marked);
            }

            if (best <= 0)
            {
                best = more?.Contains(word, StringComparison.OrdinalIgnoreCase) == true ? Elsewhere : 0;
            }

            if (best <= 0)
            {
                return 0;
            }

            sum += best;
        }

        var score = sum / _words.Length;
        if (_words.Length > 1 && name.StartsWith(Text, StringComparison.OrdinalIgnoreCase))
        {
            score = name.Length == Text.Length ? Whole : Math.Max(score, Start);
        }

        // Of two names that fit equally, the shorter one has less in it that was not asked for.
        return score - Math.Min(name.Length, 80) / 20.0;
    }

    private static double Compare(string word, string name, bool hasAllLetters, List<(int, int)>? marks)
    {
        if (hasAllLetters)
        {
            var (at, score) = (-1, 0.0);
            for (var i = name.IndexOf(word, StringComparison.OrdinalIgnoreCase); i >= 0 && i < name.Length;
                 i = name.IndexOf(word, i + 1, StringComparison.OrdinalIgnoreCase))
            {
                var end = i + word.Length;
                var isWhole = end == name.Length || StartsWord(name, end) || !char.IsLetterOrDigit(name[end]);
                var here = i == 0 ? end == name.Length ? Whole : isWhole ? Start + 1 : Start
                    : StartsWord(name, i) ? isWhole ? Word : WordStart
                    : Inside;
                (at, score) = here > score ? (i, here) : (at, score);
            }

            if (score > Inside)
            {
                marks?.Add((at, word.Length));
                return score;
            }

            if (word.Length > 1 && IsFirstLetters(word, name, marks))
            {
                return FirstLetters;
            }

            if (score > 0)
            {
                marks?.Add((at, word.Length));
                return score;
            }
        }

        var most = MistakesIn(word);
        if (most == 0 || word.Length > LongestMistake)
        {
            return 0;
        }

        var (found, length, fewest) = (-1, 0, most + 1);
        for (var i = 0; i < name.Length; i++)
        {
            if (!StartsWord(name, i))
            {
                continue;
            }

            var end = i + 1;
            while (end < name.Length && char.IsLetterOrDigit(name[end]) && !StartsWord(name, end))
            {
                end++;
            }

            // The rest of the word may not be typed yet.
            var mistakes = Mistakes(word, name.AsSpan(i, end - i), most);
            if (mistakes < fewest)
            {
                (found, length, fewest) = (i, end - i, mistakes);
            }
        }

        if (found < 0)
        {
            return 0;
        }

        marks?.Add((found, Math.Min(length, word.Length)));
        return Almost + 5 - fewest * 5;
    }

    private static bool BeginsWord(string word, string text)
    {
        for (var at = text.IndexOf(word, StringComparison.OrdinalIgnoreCase); at >= 0; at = text.IndexOf(word, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            if (at == 0 || !char.IsLetterOrDigit(text[at - 1]))
            {
                return true;
            }
        }

        return false;
    }

    // "sg" is Select group, and "mpb" is Make plain blocks.
    private static bool IsFirstLetters(string word, string name, List<(int, int)>? marks)
    {
        var next = 0;
        var first = marks?.Count ?? 0;
        for (var i = 0; i < name.Length && next < word.Length; i++)
        {
            if (!StartsWord(name, i))
            {
                continue;
            }

            if (char.ToLowerInvariant(name[i]) == word[next])
            {
                marks?.Add((i, 1));
                next++;
            }
            else if (next > 0)
            {
                break;
            }
        }

        if (next == word.Length)
        {
            return true;
        }

        marks?.RemoveRange(first, marks.Count - first);
        return false;
    }

    // Letters that are wrong, missing, too many or swapped with the next one, between a word and the beginning of another one.
    private static int Mistakes(string word, ReadOnlySpan<char> other, int most)
    {
        if (other.Length < word.Length - most)
        {
            return most + 1;
        }

        other = other[..Math.Min(other.Length, word.Length + most)];
        Span<int> before = stackalloc int[LongestMistake + 4];
        Span<int> last = stackalloc int[LongestMistake + 4];
        Span<int> row = stackalloc int[LongestMistake + 4];
        for (var j = 0; j <= other.Length; j++)
        {
            last[j] = j;
        }

        for (var i = 1; i <= word.Length; i++)
        {
            row[0] = i;
            var least = i;
            for (var j = 1; j <= other.Length; j++)
            {
                var letter = char.ToLowerInvariant(other[j - 1]);
                var cost = letter == word[i - 1] ? 0 : 1;
                row[j] = Math.Min(Math.Min(last[j], row[j - 1]) + 1, last[j - 1] + cost);
                if (i > 1 && j > 1 && letter == word[i - 2] && char.ToLowerInvariant(other[j - 2]) == word[i - 1])
                {
                    row[j] = Math.Min(row[j], before[j - 2] + 1);
                }

                least = Math.Min(least, row[j]);
            }

            if (least > most)
            {
                return most + 1;
            }

            var free = before;
            before = last;
            last = row;
            row = free;
        }

        var fewest = most + 1;
        for (var j = 0; j <= other.Length; j++)
        {
            fewest = Math.Min(fewest, last[j]);
        }

        return fewest;
    }

    private static int MistakesIn(string word)
    {
        return word.Length < 4 ? 0 : word.Length < 8 ? 1 : 2;
    }

    // After a space or a sign, a capital after a small letter, and a digit after a letter.
    private static bool StartsWord(string name, int at)
    {
        if (!char.IsLetterOrDigit(name[at]))
        {
            return false;
        }

        if (at == 0 || !char.IsLetterOrDigit(name[at - 1]))
        {
            return true;
        }

        return (char.IsUpper(name[at]) && char.IsLower(name[at - 1])) || (char.IsDigit(name[at]) && !char.IsDigit(name[at - 1]));
    }

    private static IEnumerable<string> Split(string text)
    {
        // The signs that names are put together with, so that "level open" is also level-open and the other way round.
        return text.ToLowerInvariant().Split([' ', '\t', '-', '_', '/', '.', ',', ':'], StringSplitOptions.RemoveEmptyEntries);
    }

    // One bit for each letter and digit, and one of the others for everything else.
    private static ulong LettersOf(string text)
    {
        var letters = 0ul;
        foreach (var letter in text)
        {
            var small = char.ToLowerInvariant(letter);
            letters |= 1ul << (small is >= 'a' and <= 'z' ? small - 'a' : small is >= '0' and <= '9' ? 26 + small - '0' : 36 + small % 28);
        }

        return letters;
    }

    private static int[] Positions(List<(int At, int Length)> marks)
    {
        return [.. marks.SelectMany(mark => Enumerable.Range(mark.At, mark.Length)).Distinct().Order()];
    }
}

/// <summary>How a name fits what was typed.</summary>
/// <param name="Score">Higher is better, and 100 is about the most.</param>
/// <param name="Marked">The letters of the name that were typed, by their number from 0.</param>
public sealed record FindMatch(double Score, IReadOnlyList<int> Marked);
