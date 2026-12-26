//
// WheelChoices.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Input;

namespace Fluint.Layer.UI.Panels;

/// <summary>Values to choose from behind one slice of the <see cref="IWheel" />.</summary>
public static class WheelChoices
{
    /// <summary>One slice for each value. The one that is set now is marked.</summary>
    /// <param name="behind">The id of the slice that they are behind. Theirs begins with it.</param>
    /// <param name="values">What each is called, never translated and as the person reads it, its letter, and the value.</param>
    /// <param name="isSet">Whether a value is what is set now.</param>
    /// <param name="set">Sets a value.</param>
    public static IEnumerable<WheelSlice> Of<T>(string behind, IEnumerable<(string Name, string Title, Key Letter, T Value)> values, Func<T, bool> isSet, Action<T> set)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(isSet);
        ArgumentNullException.ThrowIfNull(set);
        return values.Select(value => new WheelSlice($"{behind}.{value.Name}", value.Title, value.Letter, () => set(value.Value)) { Behind = behind, IsSet = isSet(value.Value) });
    }

    /// <summary>Whole numbers to choose from. The letter of each is its first digit that is still free.</summary>
    /// <param name="behind">The id of the slice that they are behind.</param>
    /// <param name="numbers">The numbers.</param>
    /// <param name="now">What is set now.</param>
    /// <param name="set">Sets one.</param>
    public static IEnumerable<WheelSlice> Of(string behind, IReadOnlyList<int> numbers, int? now, Action<int> set)
    {
        List<string> names = [.. numbers.Select(number => number.ToString(CultureInfo.InvariantCulture))];
        var letters = LettersOf(names);
        return Of(behind, numbers.Select((number, index) => (names[index], names[index], letters[index], number)), number => number == now, set);
    }

    /// <summary>A letter for each of some names that nobody has given one, such as those of materials: one that is in the name, as far as there is one that is free.</summary>
    /// <param name="names">What they are called. The first ones choose first.</param>
    /// <param name="taken">Letters that others in the same ring have.</param>
    public static IReadOnlyList<Key> LettersOf(IEnumerable<string> names, params ReadOnlySpan<Key> taken)
    {
        ArgumentNullException.ThrowIfNull(names);
        var used = new HashSet<Key>();
        foreach (var key in taken)
        {
            used.Add(key);
        }

        var letters = new List<Key>();
        foreach (var name in names)
        {
            var letter = Key.Unknown;
            foreach (var key in name.ToUpperInvariant().Where(char.IsAsciiLetterOrDigit).Select(character => (Key)character).Concat(Enumerable.Range((int)Key.D1, 9).Append((int)Key.D0).Select(number => (Key)number)))
            {
                if (used.Add(key))
                {
                    letter = key;
                    break;
                }
            }

            letters.Add(letter);
        }

        return letters;
    }
}
