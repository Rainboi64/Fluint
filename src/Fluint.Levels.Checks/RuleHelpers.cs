//
// RuleHelpers.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Checks;

internal static class RuleHelpers
{
    public static string Text(FormattableString text)
    {
        return FormattableString.Invariant(text);
    }

    public static Vector3 Rounded(Vector3 point)
    {
        return new Vector3(MathF.Round(point.X, 2) + 0f, MathF.Round(point.Y, 2) + 0f, MathF.Round(point.Z, 2) + 0f);
    }

    /// <summary>One id for a problem of parts of the same object, or both.</summary>
    public static IReadOnlyList<StableId> About(StableId first, StableId second)
    {
        return first == second ? [first] : [first, second];
    }

    /// <summary>The names of these objects, with the name of a group in place of its members when all of them are there.</summary>
    public static List<string> Names(this LevelDocument document, IReadOnlyCollection<Entity> entities)
    {
        var inside = entities.ToHashSet();
        var names = new List<string>();
        foreach (var entity in entities)
        {
            var shown = entity;
            while (document.GroupOf(shown) is { } group && document.AllMembersOf(group).All(member =>
                       inside.Contains(member) || document.KindOf(member) is not (LevelObjectKind.Solid or LevelObjectKind.Copy or LevelObjectKind.Repeat)))
            {
                shown = group;
            }

            var name = document.NameOf(shown);
            if (!names.Contains(name))
            {
                names.Add(name);
            }
        }

        return names;
    }

    public static string List(IReadOnlyList<string> names)
    {
        const int most = 6;
        return string.Join(", ", names.Take(most)) + (names.Count > most ? $" and {names.Count - most} more" : "");
    }

    /// <summary>A door's leaf may be in the doorway. Known by its class or by the last part of its name.</summary>
    public static bool IsDoorLeaf(this LevelRuleSolid solid)
    {
        var last = solid.Name[(solid.Name.LastIndexOfAny(['.', '/']) + 1)..];
        return solid.Role?.ClassName.Contains("door", StringComparison.OrdinalIgnoreCase) == true
               || last.Contains("door", StringComparison.OrdinalIgnoreCase) || last.Contains("leaf", StringComparison.OrdinalIgnoreCase);
    }
}
