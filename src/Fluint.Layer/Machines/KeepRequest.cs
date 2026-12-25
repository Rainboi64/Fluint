//
// KeepRequest.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;

namespace Fluint.Layer.Machines;

/// <summary>What of a run to keep. Everything, when nothing is said.</summary>
public sealed record KeepChoice
{
    public bool Things
    {
        get;
        init;
    } = true;

    /// <summary>Whether to keep the values that scripts share.</summary>
    public bool Values
    {
        get;
        init;
    } = true;

    /// <summary>Names or ids of things, or null for all of them. See the operation <c>keep_things</c>.</summary>
    public IReadOnlyList<string>? Objects
    {
        get;
        init;
    }

    /// <summary>Names of shared values, or null for all of them.</summary>
    public IReadOnlyList<string>? ValueNames
    {
        get;
        init;
    }
}

/// <summary>How much of a run is other than the level says.</summary>
/// <param name="Things">What scripts have made, moved, changed or removed, and what has fallen. Something loose that falls in one piece is one thing, and so is a machine that nothing joins to the level.</param>
/// <param name="Values">The shared values that are not what they were.</param>
public readonly record struct KeepCount(int Things, int Values);

/// <summary>What to edit so that a level becomes what a run has made of it. The command and the buttons in the window do the same.</summary>
public static class KeepRequest
{
    /// <param name="document">A level that runs.</param>
    /// <param name="scripts">Knows what scripts have done. Null when no loaded module does.</param>
    /// <param name="choice">What to keep.</param>
    /// <returns>JSON for <see cref="ILevelEditor.ExecuteJson" />, which makes one undo step of it.</returns>
    public static string For(LevelDocument document, ILevelScripts? scripts, KeepChoice? choice = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        choice ??= new KeepChoice();
        var hasValues = choice.Values && (choice.ValueNames != null || document.Motion.Fields.Count + document.Motion.Values.Count > 0);
        var edits = new List<object>();

        // Whoever wants everything gets what there is. Whoever wants things hears it when there are none.
        if (choice.Things && (!hasValues || choice.Objects != null || Count(document, scripts).Things > 0))
        {
            edits.Add(new { op = "keep_things", objects = choice.Objects });
        }

        if (hasValues || (choice.Values && !choice.Things))
        {
            edits.Add(new { op = "keep_values", values = choice.ValueNames });
        }

        return LevelJson.Serialize(edits);
    }

    /// <summary>What there is to keep now. It looks at everything that scripts have to do with, so ask it a few times in a second and not for every picture.</summary>
    public static KeepCount Count(LevelDocument document, ILevelScripts? scripts)
    {
        ArgumentNullException.ThrowIfNull(document);
        var (motion, known) = (document.Motion, document.Values.All);
        if (motion.State == MotionState.Stopped)
        {
            return default;
        }

        // A group that is gone is no thing beside those that were in it, and a loose thing that was painted is one.
        var changes = (scripts?.ChangesIn(document) ?? []).Where(change => change.CanKeep && (change.Of is not { } of || document.KindOf(of) != LevelObjectKind.Group)).ToList();
        // A copy that fell apart is its pieces now.
        changes.RemoveAll(changes.Select(change => change.Whole).OfType<StageChange>().ToHashSet(ReferenceEqualityComparer.Instance).Contains);
        var changed = changes.Where(change => change.Of != null).Select(change => change.Of!.Value).ToHashSet();
        var replaced = motion.Replaced();
        // A machine that has fallen as a whole is one thing too: what carries it says where it is.
        var fallen = motion.Parts.Count(part => (part.IsLoose || part.Carries) && part.Motion != RigidMotion.None && !part.Objects.Any(changed.Contains) && !part.Objects.All(replaced.Contains));
        var values = motion.Fields.Values.Count(field => field.Version > 0 || !known.ContainsKey(field.Name))
                     + motion.Values.Count(value => !known.TryGetValue(value.Key, out var before) || before.Value.Default != value.Value);
        return new KeepCount(changes.Count + fallen, values);
    }
}
