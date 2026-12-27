//
// WheelContent.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Input;

namespace Fluint.Layer.UI.Panels;

/// <summary>What a panel or a tool has for the <see cref="IWheel" /> now.</summary>
/// <param name="Title">What it is for, in one or two words, such as <c>Block selected</c>, in the language of the person. It stands in the middle.</param>
/// <param name="Slices">In any order. Of all that want the same place, or the same letter in one ring, the first one has it.</param>
public sealed record WheelOffer(string Title, IReadOnlyList<WheelSlice> Slices);

/// <summary>What the person has set for the wheel, from whoever has the key bindings.</summary>
public interface IWheelKeys
{
    /// <summary>The key of the wheel, or null when it has none.</summary>
    KeyStroke? WheelKey
    {
        get;
    }

    /// <summary>The letter of a slice: that of the person, or else its own.</summary>
    Key LetterOf(WheelSlice slice);

    /// <summary>What does an action at this moment without the wheel, the usual one first.</summary>
    IReadOnlyList<KeyStroke> KeysOf(string action);
}

/// <summary>All that is on the <see cref="IWheel" /> now, and what is behind what.</summary>
public sealed class WheelContent
{
    /// <summary>More than this behind one slice nobody can aim at.</summary>
    public const int MostBehind = 12;

    private readonly Dictionary<string, IReadOnlyList<WheelSlice>> _behind = new(StringComparer.Ordinal);

    /// <param name="offer">What there is.</param>
    /// <param name="keys">What the person has set. Null for what the slices say themselves.</param>
    public WheelContent(WheelOffer offer, IWheelKeys? keys = null)
    {
        ArgumentNullException.ThrowIfNull(offer);
        Title = offer.Title;
        var all = keys == null ? offer.Slices
            : [.. offer.Slices.Select(slice => slice with { Letter = keys.LetterOf(slice), Shortcut = slice.Shortcut ?? (slice.Action is { } action ? keys.KeysOf(action) is [var usual, ..] ? usual.Name : null : null) })];
        var ring = all.Where(slice => slice is { Behind: null, Place: not null, IsAside: false }).DistinctBy(slice => slice.Place).DistinctBy(slice => slice.Id).OrderBy(slice => slice.Place).ToList();
        var aside = all.Where(slice => slice is { Behind: null, Place: not null, IsAside: true }).DistinctBy(slice => slice.Id).ToList();
        foreach (var slice in aside.Concat(ring))
        {
            var others = all.Where(other => other.Behind == slice.Id).DistinctBy(other => other.Id).ToList();
            if (others.Count == 0)
            {
                continue;
            }

            if (slice.Run != null && others.All(other => other.Id != slice.Id))
            {
                others.Insert(others.Count / 2, slice with { IsUsual = true });
            }

            _behind[slice.Id] = Lettered(others.Take(MostBehind));
        }

        // What does nothing and has nothing behind it would only be in the way.
        // Those beside the ring are there in every context, so their letters come first.
        First = Lettered(aside.Concat(ring).Where(slice => slice.Run != null || slice.Problem != null || _behind.ContainsKey(slice.Id)));
        Ring = [.. First.Where(slice => !slice.IsAside)];
        Aside = [.. First.Where(slice => slice.IsAside)];
    }

    /// <summary>Nothing at all.</summary>
    public static WheelContent Empty
    {
        get;
    } = new(new WheelOffer("", []));

    /// <summary>What it is for, in the language of the person.</summary>
    public string Title
    {
        get;
    }

    /// <summary>The slices around the mouse, clockwise from the top.</summary>
    public IReadOnlyList<WheelSlice> Ring
    {
        get;
    }

    /// <summary>What stands below the ring, from left to right. See <see cref="WheelSlice.IsAside" />.</summary>
    public IReadOnlyList<WheelSlice> Aside
    {
        get;
    }

    /// <summary>The ring and what stands below it: all that one letter leads to.</summary>
    public IReadOnlyList<WheelSlice> First
    {
        get;
    }

    /// <summary>What is behind a slice of the ring or beside it, or nothing.</summary>
    public IReadOnlyList<WheelSlice> BehindOf(string id)
    {
        return _behind.GetValueOrDefault(id, []);
    }

    /// <summary>Which of several that are behind a slice is straight on.</summary>
    public static int UsualOf(IReadOnlyList<WheelSlice> behind)
    {
        ArgumentNullException.ThrowIfNull(behind);
        for (var i = 0; i < behind.Count; i++)
        {
            if (behind[i].IsUsual)
            {
                return i;
            }
        }

        return (behind.Count - 1) / 2;
    }

    /// <summary>Everything that can be done with it, and which letters do it, one after the other. What has no letter is not in it.</summary>
    public IEnumerable<(WheelSlice Slice, IReadOnlyList<Key> Letters)> Ways()
    {
        foreach (var slice in First.Where(slice => slice.Letter != Key.Unknown))
        {
            var behind = BehindOf(slice.Id);
            if (behind.Count == 0)
            {
                yield return (slice, [slice.Letter]);
            }

            foreach (var other in behind.Where(other => other.Letter != Key.Unknown))
            {
                yield return (other, [slice.Letter, other.Letter]);
            }
        }
    }

    private static IReadOnlyList<WheelSlice> Lettered(IEnumerable<WheelSlice> slices)
    {
        var taken = new HashSet<Key>();
        return [.. slices.Select(slice => slice.Letter == Key.Unknown || taken.Add(slice.Letter) ? slice : slice with { Letter = Key.Unknown })];
    }
}
