//
// LevelDescribe.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO.Enumeration;
using System.Linq;
using System.Text;
using Fluint.Layer.Commands;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Threading;

namespace Fluint.Levels.Commands;

[CommandThread(CommandThread.Caller)]
[Command("level-describe", "Describes the current level. Without parameters: a summary with the size, counts, groups, materials and problems. " +
                           "With problems, group, name or kind: one line per object that fits. With objects: everything about those. " +
                           "Set geometry to get their face and vertex ids for editing them.",
    Access = CommandAccess.Read)]
public sealed class LevelDescribe(LevelWorkspace? workspace = null, ILevelQueries? queries = null, ILevelEditor? editor = null, IPrefabs? prefabs = null,
    IMainThreadDispatcher? dispatcher = null)
    : LevelCommand<LevelDescribe.Arguments>(workspace, prefabs, dispatcher)
{
    private const int MostWithGeometry = 10;
    private const int MostInSummary = 40;

    public enum Kinds
    {
        Any,
        Solid,
        Entity,
        Group,
        Layer,
        Copy,
        Repeat,
        Living,
        Joint,
        Guide,
        Dimension
    }

    protected override bool IsSlow => true;

    protected override CommandResult Execute(Arguments arguments)
    {
        var filtered = arguments.Problems || arguments.Group != null || arguments.Name != null || arguments.Kind != Kinds.Any;
        if (arguments.Objects.Length > 0)
        {
            return OnMain(() =>
            {
                var chosen = Need(editor).Find(Session, arguments.Objects);
                PointAt(chosen);
                return Describe(Level, chosen, arguments.Group is { } name ? Need(editor).Find(Session, name)[0] : null, arguments);
            });
        }

        // All of a large level takes long, and the window does not wait for it. An object has another handle in the copy, but the same id.
        var (level, groupId) = OnMain(() =>
        {
            var group = arguments.Group is { } name ? Need(editor).Find(Session, name) : [];
            PointAt(group);
            return (Level.CopyToRead(), group.Count > 0 ? Level.IdOf(group[0]) : (StableId?)null);
        });
        return !filtered && !arguments.Full && !arguments.Geometry ? Summary(level)
            : Describe(level, level.Objects(), groupId is { } id && level.Registry.TryGetEntity(id, out var entity) ? entity : null, arguments);
    }

    private CommandResult Describe(LevelDocument level, IReadOnlyList<Entity> chosen, Entity? group, Arguments arguments)
    {
        var infos = Filter(level, chosen, group, arguments).Select(entity => Need(queries).Describe(level, entity)).ToList();
        if (arguments.Problems)
        {
            infos = infos.Where(info => ProblemOf(info) != null).ToList();
        }

        var headline = arguments.Problems && infos.Count == 0 ? "No object has a geometry problem. level-check looks at how they fit together."
            : $"{infos.Count} objects";
        if (arguments.Objects.Length == 0 && !arguments.Full && !arguments.Geometry)
        {
            var shown = infos.Take(arguments.Limit).ToList();
            return Answer(new
            {
                infos.Count,
                Objects = shown.Select(Line),
                NotListed = infos.Count > shown.Count ? infos.Count - shown.Count : (int?)null
            }, TextFor(headline, () => $"{Table(shown)}{headline}"));
        }

        if (arguments.Geometry)
        {
            if (infos.Count > MostWithGeometry)
            {
                // An agent reads every character of the answer, and all faces of a small house are 50,000 of them.
                throw new LevelEditException("too_much", $"The geometry of all {infos.Count} objects is too long to read.",
                    "Name the objects you need, or leave geometry off.");
            }

            infos = infos.Select(info => level.Registry.TryGetEntity(info.Id, out var entity)
                ? Need(queries).Describe(level, entity, true)
                : info).ToList();
        }

        return Answer(new { Objects = infos }, TextFor(headline, () => $"{Table(infos)}{headline}"));
    }

    private static IEnumerable<Entity> Filter(LevelDocument level, IReadOnlyList<Entity> objects, Entity? group, Arguments arguments)
    {
        IEnumerable<Entity> found = objects;
        if (group is { } holder)
        {
            if (level.KindOf(holder) is not (LevelObjectKind.Group or LevelObjectKind.Repeat))
            {
                throw new LevelEditException("not_a_group", $"{arguments.Group} is not a group.", "To see one object, give its name as objects.");
            }

            found = found.Intersect(level.AllMembersOf(holder));
        }

        if (arguments.Name is { } pattern)
        {
            // A word without a star is a part of a name: "door" finds front-door.frame.
            var whole = pattern.Contains('*') || pattern.Contains('?') ? pattern : $"*{pattern}*";
            found = found.Where(entity => FileSystemName.MatchesSimpleExpression(whole, level.NameOf(entity)));
        }

        return arguments.Kind == Kinds.Any
            ? found
            : found.Where(entity => level.KindOf(entity).ToString() == arguments.Kind.ToString());
    }

    private CommandResult Summary(LevelDocument document)
    {
        var level = Need(queries).Describe(document);
        var byId = level.Objects.ToDictionary(info => info.Id);
        var groups = new List<GroupLine>();
        var single = new List<string>();
        foreach (var info in level.Objects.Where(info => info.Group == null && info.Kind != LevelObjectKind.Layer))
        {
            if (info.Kind is LevelObjectKind.Group or LevelObjectKind.Repeat && document.Registry.TryGetEntity(info.Id, out var group))
            {
                groups.Add(new GroupLine(info.Name, document.AllMembersOf(group).Count(member =>
                    byId[document.IdOf(member)].Kind != LevelObjectKind.Group), info.Bounds));
            }
            else
            {
                single.Add(info.Name);
            }
        }

        var counts = level.Objects.GroupBy(info => info.Kind).OrderBy(kind => kind.Key)
            .ToDictionary(kind => kind.Key.ToString().ToLowerInvariant(), kind => kind.Count());
        var colors = level.Materials.Keys.Where(name => document.ColorSetFor(name) != null).ToDictionary(name => name, name => document.ColorSetFor(name)!.Value.ToString());
        var problems = level.Objects.Where(info => info.Problems != null).Select(info => new { info.Name, Problem = info.Problems![0].Message }).ToList();
        var prefabFiles = new SortedDictionary<string, int>(level.Objects.Select(info => info.Prefab).OfType<string>().GroupBy(path => path)
            .ToDictionary(group => group.Key, group => group.Count()), StringComparer.Ordinal);
        var prefabProblems = document.PrefabProblems().Select(item => item.Problem)
            .Concat(document.Objects().Where(document.Registry.Has<Grown>).Select(document.Growths.LostText).OfType<string>()).Distinct().ToList();
        var headline = $"{level.Objects.Count} objects ({string.Join(", ", counts.Select(pair => $"{pair.Value} {pair.Key}"))}), {problems.Count} with geometry problems.";
        return Answer(new
        {
            level.Axes,
            level.Bounds,
            Counts = counts,
            Hidden = level.Objects.Count(info => info.Hidden == true) is > 0 and var hidden ? hidden : (int?)null,
            Groups = groups.Take(MostInSummary).Select(group => new { group.Name, Objects = group.Members, group.Bounds }),
            Ungrouped = single.Take(MostInSummary),
            NotListed = Math.Max(0, groups.Count - MostInSummary) + Math.Max(0, single.Count - MostInSummary) is > 0 and var more ? more : (int?)null,
            Copies = prefabFiles.Count > 0 ? prefabFiles : null,
            level.Materials,
            Colors = colors.Count > 0 ? colors : null,
            Problems = problems.Take(MostInSummary),
            PrefabProblems = prefabProblems.Count > 0 ? prefabProblems : null
        }, TextFor(headline, Text));

        string Text()
        {
            var text = new StringBuilder(headline);
            if (level.Bounds is { } all)
            {
                text.Append($"\nFrom {Corners(all)}");
            }

            foreach (var group in groups.Take(MostInSummary))
            {
                text.Append($"\n{group.Name} ({group.Members} objects)  {(group.Bounds is { } box ? Corners(box) : "")}");
            }

            text.Append(single.Count == 0 ? "" : $"\nWithout a group: {string.Join(", ", single.Take(MostInSummary))}{(single.Count > MostInSummary ? " …" : "")}");
            text.Append(prefabFiles.Count == 0 ? "" : $"\nCopies of prefabs: {string.Join(", ", prefabFiles.Select(pair => $"{pair.Value} of {pair.Key}"))}");
            text.Append(level.Materials.Count == 0 ? "" : $"\nMaterials: {string.Join(", ", level.Materials.Keys.Select(name => name.Length == 0 ? "(none)" : name))}");
            foreach (var problem in problems.Take(MostInSummary))
            {
                text.Append($"\nPROBLEM: {problem.Name}: {problem.Problem}");
            }

            foreach (var problem in prefabProblems)
            {
                text.Append($"\nPROBLEM: {problem}");
            }

            return text.ToString();
        }
    }

    private static object Line(LevelObjectInfo info)
    {
        return new
        {
            info.Id,
            info.Name,
            Kind = info.Kind == LevelObjectKind.Solid ? (LevelObjectKind?)null : info.Kind,
            info.Class,
            info.Group,
            info.Hidden,
            info.Prefab,
            info.Repeat,
            Script = info.Living?.Script,
            info.Living?.Growing,
            info.Height,
            info.Piece,
            info.PieceState,
            Position = info.Kind is LevelObjectKind.Entity or LevelObjectKind.Copy or LevelObjectKind.Living or LevelObjectKind.Piece ? info.Position : null,
            info.Bounds,
            Problem = ProblemOf(info)
        };
    }

    private static string Table(IReadOnlyList<LevelObjectInfo> objects)
    {
        var text = new StringBuilder();
        foreach (var info in objects)
        {
            text.Append($"{info.Name} ({info.Kind.ToString().ToLowerInvariant()}{(info.Class == null ? "" : " " + info.Class)}{(info.Prefab == null ? "" : " of " + info.Prefab)}{(info.Repeat == null ? "" : string.Create(CultureInfo.InvariantCulture, $", {info.Repeat.Kind.ToString().ToLowerInvariant()}, {info.Repeat.Total} times"))}{(info.Height == null ? "" : $", as high as \"{info.Height}\"")}{(info.Living == null ? "" : " from " + info.Living.Script + (info.Living.Growing is { } done ? string.Create(CultureInfo.InvariantCulture, $", growing, {done:0%}") : ""))}{(info.Piece == null ? "" : $" \"{info.Piece}\" of {info.Group}{(info.PieceState == null ? "" : ", " + info.PieceState)}")}{(info.Hidden == true ? ", hidden" : "")})");
            if (info.Bounds is { } box)
            {
                text.Append($"  {Corners(box)}");
            }

            text.AppendLine(ProblemOf(info) is { } problem ? $"  PROBLEM: {problem}" : "");
        }

        return text.ToString();
    }

    private static string? ProblemOf(LevelObjectInfo info)
    {
        return info.Problems is { Count: > 0 } problems ? problems[0].Message : info.PrefabProblem;
    }

    private static string Corners(LevelBounds box)
    {
        return string.Create(CultureInfo.InvariantCulture,
            $"{box.Min.X:0.###} {box.Min.Y:0.###} {box.Min.Z:0.###} to {box.Max.X:0.###} {box.Max.Y:0.###} {box.Max.Z:0.###}");
    }

    private sealed record GroupLine(string Name, int Members, LevelBounds? Bounds);

    public sealed class Arguments
    {
        [Parameter("Names or ids to describe completely. Left out: the whole level, in short.")]
        public string[] Objects
        {
            get;
            init;
        } = [];

        [Parameter("Only objects whose geometry has a problem, and copies whose prefab cannot be shown.")]
        public bool Problems
        {
            get;
            init;
        }

        [Parameter("Only what is in this group, also through groups inside it.")]
        public string? Group
        {
            get;
            init;
        }

        [Parameter("Only names that contain this. With * and ? it must fit the whole name: \"*.frame\".")]
        public string? Name
        {
            get;
            init;
        }

        [Parameter("Only this kind of object.")]
        public Kinds Kind
        {
            get;
            init;
        }

        [Parameter("Everything about each object (materials, volume, properties, members) instead of one line.")]
        public bool Full
        {
            get;
            init;
        }

        [Parameter("Include every face (side, normal, area, material, texture mapping) and vertex. Long, so name the objects.")]
        public bool Geometry
        {
            get;
            init;
        }

        [Parameter("How many lines at most.", Minimum = 1, Maximum = 100000)]
        public int Limit
        {
            get;
            init;
        } = 100;
    }
}
