//
// EditAnswers.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;

namespace Fluint.Levels.Commands;

/// <summary>Edit results in few words.</summary>
/// <remarks>
///     An agent pays for every character of an answer, and it knows what it has just asked for. So by default it gets
///     names, ids and counts, with a group standing for its members, and whatever it does not know: names that were
///     chosen for it, warnings and problems.
/// </remarks>
internal static class EditAnswers
{
    private const int MostListed = 25;

    /// <summary>The result as data, without the full description of every object.</summary>
    public static object Brief(this EditResult result, LevelDocument document)
    {
        var problems = result.Created.Concat(result.Changed).Where(info => info.Problems != null)
            .Select(info => new { info.Name, Problem = info.Problems![0].Message }).ToList();
        var created = Outermost(result.Created, document);
        var changed = Outermost(result.Changed, document);
        var deleted = result.Deleted.Select(info => new Item(info.Id, info.Name, 0)).ToList();
        return new
        {
            result.Ok,
            result.Operation,
            Label = result.Label == result.Operation ? null : result.Label,
            Counts = new { Created = result.Created.Count, Changed = result.Changed.Count, Deleted = result.Deleted.Count },
            Created = List(created),
            Changed = List(changed),
            Deleted = List(deleted),
            NotListed = NotListed(created) + NotListed(changed) + NotListed(deleted) is > 0 and var more ? more : (int?)null,
            Problems = problems.Count > 0 ? problems : null,
            Warnings = result.Warnings.Count > 0 ? result.Warnings : null,
            InTransaction = result.InTransaction ? true : (bool?)null
        };

        static object? List(List<Item> items)
        {
            return items.Count == 0 ? null
                : items.Take(MostListed).Select(item => new { item.Id, item.Name, Members = item.Members > 0 ? item.Members : (int?)null });
        }

        static int NotListed(List<Item> items)
        {
            return System.Math.Max(0, items.Count - MostListed);
        }
    }

    public static string Summary(this EditResult result, LevelDocument document)
    {
        var parts = new List<string>();
        Add("created", Outermost(result.Created, document));
        Add("changed", Outermost(result.Changed, document));
        Add("deleted", result.Deleted.Select(info => new Item(info.Id, info.Name, 0)).ToList());
        var what = result.Label == null || result.Label == result.Operation ? result.Operation : $"{result.Operation} \"{result.Label}\"";
        var text = parts.Count == 0 ? "Nothing changed." : $"{what}: {string.Join("; ", parts)}.";
        return string.Join('\n', [text, .. result.Warnings.Select(warning => $"Warning: {warning}")]);

        void Add(string verb, List<Item> items)
        {
            if (items.Count > 0)
            {
                var names = items.Take(12).Select(item => item.Members == 0 ? item.Name
                    : string.Create(CultureInfo.InvariantCulture, $"{item.Name} (with {item.Members} in it)"));
                parts.Add($"{verb} {string.Join(", ", names)}{(items.Count > 12 ? $" and {items.Count - 12} more" : "")}");
            }
        }
    }

    /// <summary>
    ///     Leaves out members of a group when everything in the group is in the list, and puts the group in their
    ///     place, whether it was in the list itself or not.
    /// </summary>
    private static List<Item> Outermost(IReadOnlyList<LevelObjectInfo> infos, LevelDocument document)
    {
        var listed = new HashSet<Entity>();
        foreach (var info in infos)
        {
            if (document.Registry.TryGetEntity(info.Id, out var entity))
            {
                listed.Add(entity);
            }
        }

        var members = new Dictionary<Entity, int>();
        var items = new List<Item>();
        var seen = new HashSet<Entity>();
        foreach (var info in infos)
        {
            if (!document.Registry.TryGetEntity(info.Id, out var shown))
            {
                continue;
            }

            var walked = new HashSet<Entity>(); // Two users can put groups into each other.
            for (var group = document.GroupOf(shown); group is { } outer && walked.Add(outer) && IsWhole(outer); group = document.GroupOf(outer))
            {
                shown = outer;
            }

            if (seen.Add(shown))
            {
                _ = info.Kind is LevelObjectKind.Group or LevelObjectKind.Repeat && IsWhole(shown); // Counts what is in it.
                items.Add(new Item(document.IdOf(shown), document.NameOf(shown), members.GetValueOrDefault(shown)));
            }
        }

        return items;

        bool IsWhole(Entity group)
        {
            if (!members.TryGetValue(group, out var count))
            {
                var all = document.AllMembersOf(group).Where(member => document.KindOf(member) != LevelObjectKind.Group).ToList();
                members[group] = count = all.TrueForAll(listed.Contains) ? all.Count : 0;
            }

            return count > 0;
        }
    }

    private sealed record Item(StableId Id, string Name, int Members);
}
