//
// Findings.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;

namespace Fluint.Levels.Commands;

/// <summary>What the commands about problems share.</summary>
internal static class Findings
{
    /// <summary>Tells which findings are about these objects, or about what is in these groups. It can be asked on another thread.</summary>
    /// <param name="level">The level.</param>
    /// <param name="objects">Null for all findings.</param>
    /// <param name="only">Whether nothing else may be in it: both of two that overlap have to be among them.</param>
    public static Func<LevelFinding, bool> AreAbout(LevelDocument level, IEnumerable<Entity>? objects, bool only = false)
    {
        if (objects == null)
        {
            return _ => true;
        }

        var all = objects.SelectMany(entity => level.AllMembersOf(entity).Prepend(entity)).ToList();
        var (names, ids) = (all.Select(level.NameOf).ToHashSet(), all.Select(level.IdOf).ToHashSet());
        return only ? finding => finding.About.Count > 0 && finding.About.All(ids.Contains)
            : finding => finding.Objects.Any(names.Contains) || finding.About.Any(ids.Contains);
    }

    /// <summary>What to write behind a problem about its repairs, with a space in front. Empty without any.</summary>
    public static string Repairs(LevelFinding finding, IReadOnlyList<LevelRepair> repairs)
    {
        return repairs.Count == 0 ? "" : $" level-repair {finding.Code} can repair it: {string.Join(", ", repairs.Select(repair => $"{repair.Id} (\"{repair.Title}\")"))}.";
    }
}
