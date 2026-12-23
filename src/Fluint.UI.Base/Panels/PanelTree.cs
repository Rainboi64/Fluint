//
// PanelTree.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.UI.Panels;

namespace Fluint.UI.Base.Panels;

/// <summary>What can be done with an arrangement of panels, without a screen: every method gives a new one back.</summary>
internal static class PanelTree
{
    // A part that is narrower than this cannot be grabbed any more.
    private const float LeastShare = 0.05f;
    private const float LeastSize = 120;

    // Deeper than any person would build, and far from where the stack ends.
    private const int Deepest = 32;

    public static IEnumerable<string> PanelsOf(PanelArea? area)
    {
        return area switch
        {
            PanelTabs tabs => tabs.Panels,
            PanelSplit split => PanelsOf(split.First).Concat(PanelsOf(split.Second)),
            _ => []
        };
    }

    public static IEnumerable<string> PanelsOf(PanelArrangement all)
    {
        return PanelsOf(all.Main).Concat(all.Floating.SelectMany(window => PanelsOf(window.Area)));
    }

    public static bool Has(this PanelArrangement all, string panel)
    {
        return PanelsOf(all).Contains(panel);
    }

    /// <summary>The tabs a panel is one of.</summary>
    public static PanelTabs? TabsOf(PanelArrangement all, string panel)
    {
        return all.Floating.Select(window => window.Area).Append(all.Main).Select(Find).FirstOrDefault(tabs => tabs != null);

        PanelTabs? Find(PanelArea? area)
        {
            return area switch
            {
                PanelTabs tabs => tabs.Panels.Contains(panel) ? tabs : null,
                PanelSplit split => Find(split.First) ?? Find(split.Second),
                _ => null
            };
        }
    }

    /// <summary>The panel of these tabs that can be seen.</summary>
    public static string FrontOf(PanelTabs tabs)
    {
        return tabs.Front is { } front && tabs.Panels.Contains(front) ? front : tabs.Panels[0];
    }

    public static PanelArrangement Front(PanelArrangement all, string panel)
    {
        return Change(all, area => Tabs(area, tabs => tabs.Panels.Contains(panel) ? tabs with { Front = panel } : tabs));
    }

    /// <summary>Without a panel. What was beside it takes its space.</summary>
    public static PanelArrangement Without(PanelArrangement all, string panel)
    {
        return Change(all, area => Tabs(area, tabs =>
        {
            var place = tabs.Panels.ToList().IndexOf(panel);
            if (place < 0)
            {
                return tabs;
            }

            string[] left = [.. tabs.Panels.Where(other => other != panel)];
            // Like in every program with tabs: the next one comes to the front.
            return left.Length == 0 ? null
                : new PanelTabs(left, FrontOf(tabs) == panel ? left[Math.Min(place, left.Length - 1)] : tabs.Front);
        }));
    }

    /// <summary>Where a panel is, said by its neighbours. Null when it is not there.</summary>
    public static PanelSpot? SpotOf(PanelArrangement all, string panel)
    {
        if (all.Floating.FirstOrDefault(window => PanelsOf(window.Area).Contains(panel)) is { } own)
        {
            return Find(own.Area) ?? new PanelSpot(PanelSide.Float);
        }

        return all.Main is { } main && PanelsOf(main).Contains(panel) ? Find(main) ?? new PanelSpot(PanelSide.Right) : null;

        PanelSpot? Find(PanelArea area)
        {
            if (area is PanelTabs tabs)
            {
                return tabs.Panels.Count > 1 ? new PanelSpot(PanelSide.Tab, [.. tabs.Panels.Where(other => other != panel)]) : null;
            }

            var split = (PanelSplit)area;
            var isFirst = PanelsOf(split.First).Contains(panel);
            var (mine, other) = isFirst ? (split.First, split.Second) : (split.Second, split.First);
            return Find(mine) ?? new PanelSpot((split.Direction, isFirst) switch
            {
                (PanelDirection.Across, true) => PanelSide.Left,
                (PanelDirection.Across, false) => PanelSide.Right,
                (_, true) => PanelSide.Above,
                _ => PanelSide.Below
            }, [.. PanelsOf(other)], isFirst ? split.Share : 1 - split.Share);
        }
    }

    /// <summary>With a panel that was not there, at the front of its tabs.</summary>
    public static PanelArrangement With(PanelArrangement all, string panel, PanelSpot spot)
    {
        var alone = new PanelTabs([panel]);
        var there = PanelsOf(all).ToHashSet();
        // Neighbours that are closed by now do not help to find the place.
        var beside = spot.Beside?.Where(there.Contains).ToHashSet() ?? [];
        all = all with { Closed = all.Closed.Where(closed => closed.Key != panel).ToDictionary() };
        if (spot.Side == PanelSide.Float)
        {
            var step = 40 + all.Floating.Count * 28;
            return all with { Floating = [.. all.Floating, new PanelFloating(alone, step, step, 420, 460)] };
        }

        if (all.Main == null && beside.Count == 0)
        {
            return all with { Main = alone };
        }

        var isPlaced = false;
        if (beside.Count > 0)
        {
            all = Change(all, area => isPlaced || !beside.Overlaps(PanelsOf(area)) ? area : Place(area));
        }

        return isPlaced ? all : all with { Main = Beside(all.Main!) };

        // Goes down to the smallest part that has all the neighbours.
        PanelArea Place(PanelArea area)
        {
            if (area is PanelSplit split)
            {
                var (first, second) = (beside.Overlaps(PanelsOf(split.First)), beside.Overlaps(PanelsOf(split.Second)));
                if (first != second)
                {
                    return first ? split with { First = Place(split.First) } : split with { Second = Place(split.Second) };
                }
            }

            isPlaced = true;
            return Beside(area);
        }

        PanelArea Beside(PanelArea area)
        {
            var share = Limit(spot.Share);
            return spot.Side switch
            {
                PanelSide.Left => new PanelSplit(PanelDirection.Across, share, alone, area),
                PanelSide.Right => new PanelSplit(PanelDirection.Across, 1 - share, area, alone),
                PanelSide.Above => new PanelSplit(PanelDirection.Down, share, alone, area),
                PanelSide.Below => new PanelSplit(PanelDirection.Down, 1 - share, area, alone),
                _ => AsTab(area)
            };
        }

        PanelArea AsTab(PanelArea area)
        {
            return area switch
            {
                PanelTabs tabs => new PanelTabs([.. tabs.Panels, panel], panel),
                PanelSplit split when PanelsOf(split.First).Any(beside.Contains) || beside.Count == 0 => split with { First = AsTab(split.First) },
                PanelSplit split => split with { Second = AsTab(split.Second) },
                _ => area
            };
        }
    }

    /// <summary>Only one of the views, where the views are. Everything else stays.</summary>
    public static PanelArrangement Alone(PanelArrangement all, string view, Func<string, bool> isView)
    {
        var others = PanelsOf(all).Where(panel => panel != view && isView(panel)).ToList();
        if (!all.Has(view))
        {
            // In the place of a view if there is one, otherwise beside everything.
            all = With(all, view, others.Count > 0 ? new PanelSpot(PanelSide.Tab, [others[0]]) : new PanelSpot(PanelSide.Left, null, 0.7f));
        }

        return Front(others.Aggregate(all, Without), view);
    }

    /// <summary>
    ///     What was read from somewhere, with everything corrected that can be: limits, panels that are there twice, empty parts.
    ///     Null when it makes no sense.
    /// </summary>
    public static PanelArrangement? Repaired(PanelArrangement? all)
    {
        if (all == null)
        {
            return null;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            var main = Clean(all.Main, 0);
            var floating = (all.Floating ?? []).Select(window => (window, area: Clean(window.Area, 0))).Where(pair => pair.area != null)
                .Select(pair => new PanelFloating(pair.area!, Number(pair.window.X, 40), Number(pair.window.Y, 40),
                    MathF.Max(Number(pair.window.Width, 420), LeastSize), MathF.Max(Number(pair.window.Height, 460), LeastSize))).ToList();
            var closed = (all.Closed ?? new Dictionary<string, PanelSpot>()).Where(spot => spot.Value != null && !seen.Contains(spot.Key))
                .ToDictionary(spot => spot.Key, spot => spot.Value);
            return new PanelArrangement(main) { Floating = floating, Closed = closed };
        }
        catch (FormatException)
        {
            return null;
        }

        PanelArea? Clean(PanelArea? area, int depth)
        {
            switch (area)
            {
                case PanelTabs tabs:
                    string[] panels = [.. (tabs.Panels ?? []).Where(panel => !string.IsNullOrWhiteSpace(panel) && seen.Add(panel))];
                    return panels.Length == 0 ? null : new PanelTabs(panels, panels.Contains(tabs.Front) ? tabs.Front : null);
                case PanelSplit split when depth < Deepest:
                    var (first, second) = (Clean(split.First, depth + 1), Clean(split.Second, depth + 1));
                    return first == null ? second : second == null ? first
                        : split with { Share = Limit(Number(split.Share, 0.5f)), First = first, Second = second };
                case null:
                    return null;
                default:
                    throw new FormatException();
            }
        }

        static float Number(float value, float other)
        {
            return float.IsFinite(value) && MathF.Abs(value) < 100000 ? value : other;
        }
    }

    /// <summary>Whether the same panels are in the same places. Sizes do not count, and which tab is in front only when wanted.</summary>
    public static bool IsAlike(PanelArrangement one, PanelArrangement other, bool withFront)
    {
        return Alike(one.Main, other.Main) && one.Floating.Count == other.Floating.Count
                                           && one.Floating.All(window => other.Floating.Any(second => Alike(window.Area, second.Area)));

        bool Alike(PanelArea? a, PanelArea? b)
        {
            return (a, b) switch
            {
                (null, null) => true,
                (PanelTabs x, PanelTabs y) => x.Panels.SequenceEqual(y.Panels) && (!withFront || FrontOf(x) == FrontOf(y)),
                (PanelSplit x, PanelSplit y) => x.Direction == y.Direction && Alike(x.First, y.First) && Alike(x.Second, y.Second),
                _ => false
            };
        }
    }

    public static float Limit(float share)
    {
        return Math.Clamp(share, LeastShare, 1 - LeastShare);
    }

    // Changes every part, and leaves out what is empty afterwards.
    private static PanelArrangement Change(PanelArrangement all, Func<PanelArea, PanelArea?> change)
    {
        var main = all.Main is { } area ? change(area) : null;
        return all with
        {
            Main = main,
            Floating = [.. all.Floating.Select(window => (window, area: change(window.Area))).Where(pair => pair.area != null)
                .Select(pair => pair.window with { Area = pair.area! })]
        };
    }

    private static PanelArea? Tabs(PanelArea area, Func<PanelTabs, PanelTabs?> change)
    {
        if (area is PanelTabs tabs)
        {
            return change(tabs);
        }

        var split = (PanelSplit)area;
        var (first, second) = (Tabs(split.First, change), Tabs(split.Second, change));
        return first == null ? second : second == null ? first : split with { First = first, Second = second };
    }
}
