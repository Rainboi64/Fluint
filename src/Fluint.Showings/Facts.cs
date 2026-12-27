//
// Facts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;

namespace Fluint.Showings;

/// <summary>What a step can have changed, as far as it matters for whether somebody has done the same, however they did it.</summary>
/// <param name="Tool">What is in the hand.</param>
/// <param name="Editing">What Edit mode works on, or null outside of it.</param>
/// <param name="IsUnderWay">Whether something is being drawn or moved.</param>
/// <param name="Selected">How many objects are selected.</param>
/// <param name="Picked">How many corners, edges or faces are picked.</param>
/// <param name="View">How the view looks at the level.</param>
/// <param name="Done">How often each kind of change was made, by its name in the undo history.</param>
internal sealed record Facts(string Tool, ElementKind? Editing, bool IsUnderWay, int Selected, int Picked, MapViewInfo? View, IReadOnlyDictionary<string, int> Done)
{
    public static Facts Of(LevelSession session, MapState state, string view)
    {
        var selection = session.Selection;
        return new Facts(selection.Editing == null ? state.Tool : state.ElementTool, selection.Editing, session.History.Transaction != null, selection.Objects.Length, selection.Picked.Count(),
            state.Views.GetValueOrDefault(view), session.History.Undo.GroupBy(step => step.Label, StringComparer.Ordinal).ToDictionary(same => same.Key, same => same.Count(), StringComparer.Ordinal));
    }

    /// <summary>Whether a step that led from one to the other can be noticed at all.</summary>
    public static bool Differ(Facts before, Facts after)
    {
        return Changes(before, after).Any();
    }

    /// <summary>Whether everything that changed from one to the other is now as it was then.</summary>
    public bool Has(Facts before, Facts after)
    {
        return Changes(before, after).All(change => change(this));
    }

    private static IEnumerable<Func<Facts, bool>> Changes(Facts before, Facts after)
    {
        var made = after.Done.Where(step => step.Value > before.Done.GetValueOrDefault(step.Key)).ToList();
        foreach (var (label, count) in made)
        {
            yield return now => now.Done.GetValueOrDefault(label) >= count;
        }

        if (made.Count > 0)
        {
            yield break; // What was made is what counts. Which tool is in the hand afterwards is not.
        }

        if (before.Tool != after.Tool)
        {
            yield return now => now.Tool == after.Tool;
        }

        if (before.Editing != after.Editing)
        {
            yield return now => now.Editing == after.Editing;
        }

        if (!before.IsUnderWay && after.IsUnderWay)
        {
            yield return now => now.IsUnderWay;
        }

        if (after.Selected > before.Selected)
        {
            yield return now => now.Selected >= after.Selected;
        }

        if (after.Picked > before.Picked)
        {
            yield return now => now.Picked >= after.Picked;
        }

        if (before.View?.Direction != after.View?.Direction)
        {
            yield return now => now.View?.Direction == after.View?.Direction;
        }

        if (before.View?.Look != after.View?.Look)
        {
            yield return now => now.View?.Look == after.View?.Look;
        }

        if (before.View?.Section != after.View?.Section)
        {
            yield return now => now.View?.Section != null == (after.View?.Section != null);
        }
    }
}
