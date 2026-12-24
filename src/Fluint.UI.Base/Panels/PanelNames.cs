//
// PanelNames.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.UI.Panels;

namespace Fluint.UI.Base.Panels;

/// <summary>Which copy of a panel a name means, in one arrangement.</summary>
internal static class PanelNames
{
    /// <summary>
    ///     An arrangement in which every name is the id of a copy, and what it shows is in its state. Names of earlier versions and variants
    ///     are for those who write one by hand, and for what was saved long ago.
    /// </summary>
    /// <returns>The same object when there is nothing to do.</returns>
    public static PanelArrangement Settled(PanelArrangement all, IPanelHost host)
    {
        var ids = Everywhere(all).ToHashSet(StringComparer.Ordinal);
        var changes = new List<(string Old, PanelId Now, PanelVariant? Shows)>();
        foreach (var id in ids)
        {
            var now = PanelId.Parse(host.FormerIds.GetValueOrDefault(id, id));
            var shows = VariantOf(host, now);
            if (now.Variant != null ? shows != null : now.Copy != id)
            {
                changes.Add((id, now, shows));
            }
        }

        if (changes.Count == 0)
        {
            return all;
        }

        var taken = ids.Except(changes.Select(change => change.Old)).ToHashSet(StringComparer.Ordinal);
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var states = new Dictionary<string, JsonElement>();
        foreach (var (old, now, shows) in changes.OrderBy(change => change.Now.Number == 0).ThenBy(change => change.Now.Number)) // Those with a number first.
        {
            var copy = now.Number > 0 && !taken.Contains(now.Copy) ? now.Copy : Free(now.Panel, taken);
            taken.Add(copy);
            names[old] = copy;
            if (shows != null)
            {
                states[copy] = shows.In(all.States.TryGetValue(old, out var state) ? state : null);
            }
        }

        var renamed = PanelTree.Renamed(all, id => names.GetValueOrDefault(id, id));
        foreach (var (id, state) in renamed.States)
        {
            states.TryAdd(id, state);
        }

        return renamed with { States = states };
    }

    /// <summary>The next copy of a panel, whose id nobody has.</summary>
    public static string Free(string panel, IReadOnlySet<string> taken)
    {
        var number = 1;
        while (taken.Contains(new PanelId(panel, number).Copy))
        {
            number++;
        }

        return new PanelId(panel, number).Copy;
    }

    public static PanelVariant? VariantOf(IPanelHost host, PanelId id)
    {
        return id.Variant == null ? null
            : host.Panels.FirstOrDefault(panel => panel.Id == id.Panel)?.Variants.FirstOrDefault(variant => variant.Id.Equals(id.Variant, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Every id that has any meaning in an arrangement.</summary>
    public static IEnumerable<string> Everywhere(PanelArrangement all)
    {
        return PanelTree.PanelsOf(all).Concat(all.Closed.Keys).Concat(all.Closed.Values.SelectMany(spot => spot.Beside ?? []))
            .Concat(all.Instead.Keys).Concat(all.Instead.Values.SelectMany(one => PanelTree.PanelsOf(one.Area).Append(one.View)));
    }
}
