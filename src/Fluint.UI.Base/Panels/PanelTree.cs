//
// PanelTree.cs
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

    /// <summary>With a panel in the place of all views but one, which stays beside it. What had to go is kept in the result.</summary>
    /// <param name="all">An arrangement without the panel.</param>
    /// <param name="panel">The panel.</param>
    /// <param name="view">The view that stays.</param>
    /// <param name="isView">Whether a panel is a view.</param>
    /// <param name="home">Where the view belongs when it is closed.</param>
    public static PanelArrangement WithBeside(PanelArrangement all, string panel, string view, Func<string, bool> isView, PanelSpot? home)
    {
        // A view in a window of its own is in nobody's way.
        var others = PanelsOf(all.Main).Where(other => other != view && isView(other)).ToList();
        var area = others.Count == 0 ? null : Smallest(all.Main!, [.. others, .. PanelsOf(all.Main).Where(other => other == view)]);
        if (!all.Has(view))
        {
            all = With(all, view, others.Count > 0 ? new PanelSpot(PanelSide.Tab, [others[0]])
                : all.Closed.GetValueOrDefault(view) ?? home ?? new PanelSpot(PanelSide.Left, null, 0.7f));
        }

        all = With(Front(others.Aggregate(all, Without), view), panel, new PanelSpot(PanelSide.Left, [view]));
        return area == null ? all : all with { Instead = all.Instead.Append(new KeyValuePair<string, PanelInstead>(panel, new PanelInstead(view, area))).ToDictionary() };
    }

    /// <summary>Without a panel that <see cref="WithBeside" /> put there, and with what had to go for it.</summary>
    public static PanelArrangement WithoutBeside(PanelArrangement all, string panel)
    {
        var (view, area) = all.Instead[panel];
        var old = PanelsOf(area).ToHashSet();
        if (!old.Contains(view))
        {
            all = Without(all, view); // It was opened only for this.
        }

        var without = Without(all, panel) with { Instead = all.Instead.Where(other => other.Key != panel).ToDictionary() };

        var there = PanelsOf(without).ToHashSet();
        string[] stayed = [.. PanelsOf(without.Main).Where(old.Contains)];
        if (stayed.Length > 0 && Smallest(without.Main!, stayed) is var part && Only(area, there.Contains) is { } rest && IsAlike(part, rest, false))
        {
            // Nothing was moved meanwhile, so everything comes back to where it was.
            return Clear(without with { Main = Replace(without.Main!, part, area) });
        }

        // Otherwise whatever is open stays where the person has put it, and the rest comes back around the view that stayed.
        var anchor = there.Contains(view) ? view : null;
        if (Only(area, id => id == anchor || (id != view && !there.Contains(id))) is not { } missing || PanelsOf(missing).All(id => id == anchor))
        {
            return without;
        }

        if (anchor != null && PanelsOf(without.Main).Contains(anchor))
        {
            var tabs = TabsOf(without, anchor)!;
            // Other tabs that lie there stay with the view.
            return Clear(without with { Main = Replace(without.Main!, tabs, Tabs(missing, one => one.Panels.Contains(anchor)
                ? new PanelTabs([.. tabs.Panels, .. one.Panels.Where(id => id != anchor)], anchor) : one)!) });
        }

        missing = Only(missing, id => id != anchor)!;
        if (PanelsOf(all.Main).Contains(panel))
        {
            var tabs = TabsOf(all, panel)!;
            string[] left = [.. tabs.Panels.Where(id => id != panel)];
            var main = Replace(all.Main!, tabs, left.Length == 0 ? missing : new PanelSplit(PanelDirection.Down, 0.5f, missing, new PanelTabs(left)));
            return Clear(without with { Main = main });
        }

        return Clear(without with { Main = without.Main is { } main2 ? new PanelSplit(PanelDirection.Across, 0.5f, missing, main2) : missing });

        // What is open again is not closed.
        static PanelArrangement Clear(PanelArrangement all)
        {
            var open = PanelsOf(all).ToHashSet();
            return all with { Closed = all.Closed.Where(closed => !open.Contains(closed.Key)).ToDictionary() };
        }
    }

    // The smallest part that has all of these.
    private static PanelArea Smallest(PanelArea area, IReadOnlyCollection<string> panels)
    {
        while (area is PanelSplit split)
        {
            if (panels.All(PanelsOf(split.First).Contains))
            {
                area = split.First;
            }
            else if (panels.All(PanelsOf(split.Second).Contains))
            {
                area = split.Second;
            }
            else
            {
                break;
            }
        }

        return area;
    }

    private static PanelArea Replace(PanelArea area, PanelArea old, PanelArea next)
    {
        return ReferenceEquals(area, old) ? next
            : area is PanelSplit split ? split with { First = Replace(split.First, old, next), Second = Replace(split.Second, old, next) } : area;
    }

    public static PanelArrangement Only(PanelArrangement all, Func<string, bool> wanted)
    {
        return Change(all, area => Only(area, wanted));
    }

    /// <summary>With a panel that also has the space of those above and below it. A part with a view in it keeps its space.</summary>
    public static PanelArrangement Tall(PanelArrangement all, string panel, Func<string, bool> isView)
    {
        return all.Main is { } main && PanelsOf(main).Contains(panel) ? all with { Main = Grown(main) } : all;

        PanelArea Grown(PanelArea area)
        {
            if (area is not PanelSplit split)
            {
                return area;
            }

            var isFirst = PanelsOf(split.First).Contains(panel);
            var (mine, other) = isFirst ? (Grown(split.First), split.Second) : (Grown(split.Second), split.First);
            return split.Direction == PanelDirection.Down && !PanelsOf(other).Any(isView) ? mine
                : isFirst ? split with { First = mine } : split with { Second = mine };
        }
    }

    /// <summary>
    ///     What the person changed while the screen showed only a part of an arrangement, in the whole of it: how large the parts are, and
    ///     which tabs are in front.
    /// </summary>
    /// <param name="all">The whole arrangement.</param>
    /// <param name="before">The part of it that was on the screen.</param>
    /// <param name="now">The same part after the change.</param>
    public static PanelArrangement Updated(PanelArrangement all, PanelArrangement before, PanelArrangement now)
    {
        var shown = PanelsOf(now).ToHashSet();
        if (now.Main is { } main && before.Main is { } old)
        {
            Compare(old, main);
        }

        return all;

        void Compare(PanelArea one, PanelArea other)
        {
            if (one is PanelTabs was && other is PanelTabs tabs && FrontOf(was) != FrontOf(tabs))
            {
                all = Front(all, FrontOf(tabs));
            }
            else if (one is PanelSplit a && other is PanelSplit b)
            {
                if (MathF.Abs(a.Share - b.Share) > 0.0005f && all.Main is { } area)
                {
                    all = all with { Main = Sized(area, b) };
                }

                Compare(a.First, b.First);
                Compare(a.Second, b.Second);
            }
        }

        PanelArea Sized(PanelArea area, PanelSplit wanted)
        {
            return area is not PanelSplit split ? area
                : split.Direction == wanted.Direction && IsSame(split.First, wanted.First) && IsSame(split.Second, wanted.Second) ? split with { Share = wanted.Share }
                : split with { First = Sized(split.First, wanted), Second = Sized(split.Second, wanted) };
        }

        bool IsSame(PanelArea area, PanelArea part)
        {
            return PanelsOf(area).Where(shown.Contains).ToHashSet().SetEquals(PanelsOf(part));
        }
    }

    private static PanelArea? Only(PanelArea area, Func<string, bool> wanted)
    {
        return Tabs(area, tabs => tabs.Panels.All(wanted) ? tabs : tabs.Panels.Where(wanted).ToArray() is { Length: > 0 } left ? new PanelTabs(left, tabs.Front) : null);
    }

    /// <summary>Only one panel, where the views are. Everything else stays. Without any view it is the only panel at all.</summary>
    /// <param name="all">An arrangement with the panel.</param>
    /// <param name="panel">The panel. When it is somewhere else, it comes to where the views are.</param>
    /// <param name="isAmong">Whether a panel has its place among the views.</param>
    public static PanelArrangement Alone(PanelArrangement all, string panel, Func<string, bool> isAmong)
    {
        var others = PanelsOf(all.Main).Where(other => other != panel && isAmong(other)).ToList();
        if (!isAmong(panel) || !PanelsOf(all.Main).Contains(panel))
        {
            if (others.Count == 0)
            {
                return all with { Main = new PanelTabs([panel]), Floating = [] };
            }

            all = With(Without(all, panel), panel, new PanelSpot(PanelSide.Tab, [others[0]]));
        }

        return Front(others.Aggregate(all, Without), panel);
    }

    /// <summary>With a panel in the place of another one, between the same tabs.</summary>
    /// <param name="all">An arrangement without the panel.</param>
    /// <param name="old">The one that goes.</param>
    /// <param name="panel">The one that comes, at the front.</param>
    public static PanelArrangement InPlaceOf(PanelArrangement all, string old, string panel)
    {
        return Change(all, area => Tabs(area, tabs => tabs.Panels.Contains(old) ? new PanelTabs([.. tabs.Panels.Select(id => id == old ? panel : id)], panel) : tabs));
    }

    /// <summary>With other views in the place of all that are there now. Whatever is not among the views stays.</summary>
    /// <param name="all">What is there now.</param>
    /// <param name="views">The part with the new ones, or null for none.</param>
    /// <param name="among">The panels that have to go for them.</param>
    public static PanelArrangement WithViews(PanelArrangement all, PanelArea? views, IReadOnlyCollection<string> among)
    {
        string[] docked = [.. PanelsOf(all.Main).Where(among.Contains)];
        if (docked.Length == 0 || views == null)
        {
            var rest = among.Aggregate(all, Without);
            return views == null ? rest : rest with { Main = rest.Main is { } main ? new PanelSplit(PanelDirection.Across, 0.7f, views, main) : views };
        }

        // One of them keeps the place for the new ones. Tabs that lay in front of it stay beside them.
        all = among.Where(panel => panel != docked[0]).Aggregate(all, Without);
        var tabs = TabsOf(all, docked[0])!;
        string[] left = [.. tabs.Panels.Where(panel => panel != docked[0])];
        return all with { Main = Replace(all.Main!, tabs, left.Length == 0 ? views : new PanelSplit(PanelDirection.Across, 0.7f, views, new PanelTabs(left))) };
    }

    /// <summary>The part of a window with only some of its panels. Null when none of them is in it.</summary>
    public static PanelArea? Only(PanelArea? area, IReadOnlyCollection<string> panels)
    {
        return area == null ? null : Only(area, panels.Contains);
    }

    /// <summary>The same places with other names for the panels.</summary>
    public static PanelArrangement Renamed(PanelArrangement all, Func<string, string> name)
    {
        return all with
        {
            Main = all.Main == null ? null : In(all.Main),
            Floating = [.. all.Floating.Select(window => window with { Area = In(window.Area) })],
            Closed = Keys(all.Closed, spot => spot with { Beside = spot.Beside?.Select(name).ToArray() }),
            Instead = Keys(all.Instead, one => new PanelInstead(name(one.View), In(one.Area))),
            States = Keys(all.States, state => state),
            Notes = Keys(all.Notes, note => note),
            AmongViews = [.. all.AmongViews.Select(name).Distinct()]
        };

        PanelArea In(PanelArea area)
        {
            return Tabs(area, tabs => new PanelTabs([.. tabs.Panels.Select(name)], tabs.Front == null ? null : name(tabs.Front)))!;
        }

        IReadOnlyDictionary<string, T> Keys<T>(IReadOnlyDictionary<string, T> of, Func<T, T> value)
        {
            var renamed = new Dictionary<string, T>();
            foreach (var (id, one) in of)
            {
                renamed.TryAdd(name(id), value(one));
            }

            return renamed;
        }
    }

    /// <summary>Whether both have every panel at the same place and size, because nothing was done to the places of one of them.</summary>
    public static bool HasSamePlaces(PanelArrangement one, PanelArrangement other)
    {
        return ReferenceEquals(one.Main, other.Main) && ReferenceEquals(one.Floating, other.Floating);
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
            // Where nobody is any more, nothing has to come back.
            var instead = new Dictionary<string, PanelInstead>();
            foreach (var (panel, one) in all.Instead ?? new Dictionary<string, PanelInstead>())
            {
                var open = seen;
                seen = new HashSet<string>(StringComparer.Ordinal) { panel };
                if (open.Contains(panel) && one?.View != null && Clean(one.Area, 0) is { } area)
                {
                    instead[panel] = one with { Area = area };
                }

                seen = open;
            }

            return new PanelArrangement(main)
            {
                Floating = floating, Closed = closed, Instead = instead,
                States = all.States ?? new Dictionary<string, JsonElement>(), Notes = all.Notes ?? new Dictionary<string, JsonElement>(),
                AmongViews = [.. (all.AmongViews ?? []).Where(seen.Contains)]
            };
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
        return IsAlike(one.Main, other.Main, withFront) && one.Floating.Count == other.Floating.Count
                                                        && one.Floating.All(window => other.Floating.Any(second => IsAlike(window.Area, second.Area, withFront)));
    }

    private static bool IsAlike(PanelArea? one, PanelArea? other, bool withFront)
    {
        return (one, other) switch
        {
            (null, null) => true,
            (PanelTabs x, PanelTabs y) => x.Panels.SequenceEqual(y.Panels) && (!withFront || FrontOf(x) == FrontOf(y)),
            (PanelSplit x, PanelSplit y) => x.Direction == y.Direction && IsAlike(x.First, y.First, withFront) && IsAlike(x.Second, y.Second, withFront),
            _ => false
        };
    }

    /// <summary>Whether the borders between the parts of two arrangements that are alike are at the same places, as far as anybody can see.</summary>
    public static bool HasSameSizes(PanelArea? one, PanelArea? other)
    {
        return one is not PanelSplit a || other is not PanelSplit b
                                       || (MathF.Abs(a.Share - b.Share) < 0.01f && HasSameSizes(a.First, b.First) && HasSameSizes(a.Second, b.Second));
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
