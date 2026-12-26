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

/// <summary>What the commands that look for mistakes share.</summary>
internal static class Findings
{
    /// <summary>Tells which findings are about these objects, or about what is in these groups. It can be asked on another thread.</summary>
    public static Func<LevelFinding, bool> About(LevelDocument level, IEnumerable<Entity> objects)
    {
        var all = objects.SelectMany(entity => level.AllMembersOf(entity).Prepend(entity)).ToList();
        var (names, ids) = (all.Select(level.NameOf).ToHashSet(), all.Select(level.IdOf).ToHashSet());
        return finding => finding.Objects.Any(names.Contains) || finding.About.Any(ids.Contains);
    }
}
