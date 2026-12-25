//
// Prefabs.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Levels.Editor;

/// <summary>Reads prefabs and decides which of them can be shown.</summary>
/// <remarks>
///     First all files are read, with those they refer to, and the links are followed on paper. Only when it is known that nothing
///     goes in circles or grows without end, <see cref="PrefabContent" /> puts the objects together.
/// </remarks>
/// <param name="project">Where the files are. Null when no loaded module provides it: then every copy is a placeholder.</param>
/// <param name="grower">Null when no loaded module grows living objects: then they are placeholders.</param>
public sealed class Prefabs(IVirtualFileSystem? project = null, IGrower? grower = null) : IPrefabs
{
    private const int DeepestNesting = 8;
    private const int MostFiles = 1000;
    private const long LargestFile = 20_000_000;
    private const long MostInPrefab = 20_000;
    private const long MostInLevel = 1_000_000;

    public bool Update(LevelDocument document, TimeSpan patience = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        var clock = Stopwatch.StartNew();
        var hasChanged = Update(document, null);
        while (grower != null && patience > clock.Elapsed && LivingIn(document).Any(level => level.Growths.HasAny))
        {
            // What has grown can use prefabs that nobody has read yet, and something may live in those.
            var isDone = LivingIn(document).ToList().TrueForAll(level => grower.Wait(level, patience == TimeSpan.MaxValue ? patience : patience - clock.Elapsed));
            var isNew = Update(document, null);
            hasChanged |= isNew;
            if (!isDone || !isNew)
            {
                break;
            }
        }

        return hasChanged;
    }

    public PrefabContent Require(LevelDocument document, string path)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Update(document, path);
        // A cycle first: a file that already contains this one has more to say than "contains itself".
        if (document.Path is { } own && LevelFiles.IsPrefab(own))
        {
            CheckCycle(document, own, path);
        }

        var content = document.Prefabs.Contents.GetValueOrDefault(path);
        return content switch
        {
            { Problem: null } => content,
            { Problem: { } problem, Fingerprint: "" } => throw new LevelEditException("unknown_prefab", problem, Known()),
            _ => throw new LevelEditException("unusable_prefab", content?.Problem ?? $"\"{path}\" cannot be read.")
        };
    }

    public void CheckCycle(LevelDocument document, string path)
    {
        ArgumentNullException.ThrowIfNull(document);
        Update(document, null);
        foreach (var link in LinksIn(document))
        {
            CheckCycle(document, path, link);
        }
    }

    public void CheckUsable(LevelDocument document, string path)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var links = LinksIn(document);
        var files = ReadAll(links, null, document.Prefabs.Contents, false);
        files[path] = new PrefabFile(path, "", document, [.. links], null);
        if (Resolve(files, ImmutableDictionary<string, PrefabContent>.Empty)[path].Problem is { } problem)
        {
            throw new LevelEditException("unusable_prefab", problem, "Make several smaller prefabs, or take the copies out that lead back to it.");
        }
    }

    private bool Update(LevelDocument document, string? also)
    {
        var state = document.Prefabs;
        // Asked for before the files are read: what changes meanwhile is seen the next time.
        var revision = project?.Revision ?? 0;
        var isNewProject = revision != state.SeenProject;
        var hasGrown = false;
        foreach (var level in LivingIn(document).ToList())
        {
            hasGrown |= grower?.Update(level) == true;
        }

        if (!hasGrown && !isNewProject && state.SeenDocument == document.Revision && (also == null || state.Contents.ContainsKey(also)))
        {
            return false;
        }

        var links = LinksIn(document).Union(LivingIn(document).SelectMany(level => level.Growths.Prefabs)).ToList();
        var contents = state.Contents;
        if (also != null && !links.Contains(also))
        {
            links.Add(also);
        }

        if (links.Count == 0)
        {
            contents = ImmutableDictionary<string, PrefabContent>.Empty;
        }
        // Those that nobody uses any more stay until something new is read, unless there are too many: then it matters which.
        else if (isNewProject || contents.Count > MostFiles || links.Exists(path => !contents.ContainsKey(path)) || contents.Values.Any(IsOutgrown))
        {
            contents = Resolve(ReadAll(links, isNewProject ? null : contents, contents, document.Sharing is { Me: not LevelSharing.HostNumber }), contents);
        }

        (state.SeenProject, state.SeenDocument) = (revision, document.Revision);
        var excess = ExcessIn(document, contents);
        ForgetSizes(document, contents);
        if (IsSame(contents, state.Contents) && excess.Count == state.Excess.Count && excess.Keys.All(state.Excess.ContainsKey))
        {
            return hasGrown;
        }

        // A prefab finds those inside of it the same way as a level does.
        foreach (var source in contents.Values.Select(content => content.Source).OfType<LevelDocument>())
        {
            source.Prefabs.Replace(contents, ImmutableDictionary<Layer.Ecs.StableId, string>.Empty);
            if (source.Growths.HasAny)
            {
                grower?.Update(source); // One that was just read starts to grow now.
            }
        }

        state.Replace(contents, excess);
        return true;
    }

    /// <summary>The level itself, and the prefabs in it that have something living in them.</summary>
    private static IEnumerable<LevelDocument> LivingIn(LevelDocument document)
    {
        return document.Prefabs.Contents.Values.Select(content => content.Source).OfType<LevelDocument>().Where(source => source.Growths.HasAny).Prepend(document);
    }

    private static bool IsOutgrown(PrefabContent content)
    {
        return content.Source is { } source && source.Growths.Version != content.GrowthVersion;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Reading
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>These prefabs and all inside of them, each once.</summary>
    /// <param name="paths">Where to start.</param>
    /// <param name="current">What is known to be up to date and is not read again.</param>
    /// <param name="former">What was read before. A file that is still the same is not taken apart again.</param>
    /// <param name="isGuest">Whether the level is somebody else's, whose project has files that this one may not have.</param>
    private Dictionary<string, PrefabFile> ReadAll(IEnumerable<string> paths, IReadOnlyDictionary<string, PrefabContent>? current,
        IReadOnlyDictionary<string, PrefabContent> former, bool isGuest)
    {
        var files = new Dictionary<string, PrefabFile>();
        var waiting = new Queue<string>(paths);
        while (waiting.TryDequeue(out var path))
        {
            if (files.ContainsKey(path))
            {
                continue;
            }

            var file = files.Count >= MostFiles
                ? new PrefabFile(path, "", null, [], $"\"{Shorten(path)}\" is not read, because the level uses more than {MostFiles} different prefabs.")
                : current?.GetValueOrDefault(path) is { } known && (known.Source != null || known.Problem == Missing(path, isGuest))
                    ? new PrefabFile(path, known.Fingerprint, known.Source, known.Links, known.Problem)
                    : Read(path, former.GetValueOrDefault(path), isGuest);
            files.Add(path, file);
            foreach (var link in file.Links)
            {
                waiting.Enqueue(link);
            }
        }

        return files;
    }

    private PrefabFile Read(string path, PrefabContent? former, bool isGuest)
    {
        var fingerprint = "";
        try
        {
            if (path.Length > LevelFiles.LongestPrefabPath)
            {
                return Refused($"\"{Shorten(path)}\" is too long for a path.");
            }

            if (!LevelFiles.IsPrefab(path))
            {
                return Refused($"\"{path}\" is not a prefab: it does not end in {LevelFiles.PrefabExtension}.");
            }

            if (project?.Find(path) is not { IsFolder: false } entry)
            {
                return Refused(Missing(path, isGuest));
            }

            if (entry.Size > LargestFile)
            {
                return Refused($"\"{path}\" is larger than {LargestFile / 1_000_000} MB.");
            }

            var bytes = project.Read(path);
            fingerprint = LevelReader.FingerprintOf(bytes);
            if (former?.Source is { } same && former.Fingerprint == fingerprint)
            {
                return new PrefabFile(path, fingerprint, same, former.Links, null);
            }

            var source = LevelReader.Read(path, bytes);
            source.Path = path;
            if (!IsComplete(source))
            {
                return Refused($"\"{path}\" is damaged: something in it has no value.");
            }

            return new PrefabFile(path, fingerprint, source, [.. LinksIn(source)], null);
        }
        catch (LevelEditException exception)
        {
            return Refused(exception.Message);
        }
        // This runs on every frame, and the path or the file can come from anybody. A placeholder is better than no program.
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return Refused($"\"{path}\" cannot be read. {exception.Message}");
        }

        PrefabFile Refused(string problem)
        {
            return new PrefabFile(path, fingerprint, null, [], problem);
        }
    }

    private static string Missing(string path, bool isGuest)
    {
        return isGuest ? $"Your project has no \"{path}\". Copies of it are shown as a block until the file is there." : $"There is no prefab \"{path}\".";
    }

    private static string Shorten(string path)
    {
        return path.Length <= 100 ? path : path[..100] + "…";
    }

    // JSON can leave out what a type says is always there.
    private static bool IsComplete(LevelDocument source)
    {
        foreach (var row in source.Registry.View<SolidShape>())
        {
            if (row.Item1.Solid == null)
            {
                return false;
            }
        }

        foreach (var row in source.Registry.View<ObjectName>())
        {
            if (row.Item1.Value == null)
            {
                return false;
            }
        }

        foreach (var row in source.Registry.View<EntityClass>())
        {
            if (row.Item1 is not { ClassName: not null, Properties: not null })
            {
                return false;
            }
        }

        return true;
    }

    private static List<string> LinksIn(LevelDocument document)
    {
        var links = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var row in document.Registry.View<PrefabLink>())
        {
            links.Add(row.Item1.Path ?? "");
        }

        return [.. links];
    }

    // ---------------------------------------------------------------------------------------------------------
    // Deciding
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Goes from the innermost prefabs outwards, so that everything about the inner ones is known.</summary>
    private static Dictionary<string, PrefabContent> Resolve(Dictionary<string, PrefabFile> files, IReadOnlyDictionary<string, PrefabContent> former)
    {
        var contents = new Dictionary<string, PrefabContent>();
        var depths = new Dictionary<string, int>();
        var open = files.Values.OrderBy(file => file.Path, StringComparer.Ordinal).ToList();
        while (open.Count > 0)
        {
            var ready = open.FindAll(file => file.Links.All(contents.ContainsKey));
            if (ready.Count == 0)
            {
                // Everything that is left leads into a circle. Take away what only leads there; the rest contains itself.
                var circle = open.ToDictionary(file => file.Path);
                while (circle.Keys.Except(circle.Values.SelectMany(file => file.Links)).ToList() is { Count: > 0 } outside)
                {
                    outside.ForEach(path => circle.Remove(path));
                }

                foreach (var file in circle.Values)
                {
                    Add(file, $"\"{file.Path}\" contains itself: {ChainFrom(file, circle)}.");
                }

                open.RemoveAll(file => circle.ContainsKey(file.Path));
                continue;
            }

            foreach (var file in ready)
            {
                Decide(file);
            }

            open.RemoveAll(file => contents.ContainsKey(file.Path));
        }

        return contents;

        void Decide(PrefabFile file)
        {
            depths[file.Path] = 1 + file.Links.Select(link => depths.GetValueOrDefault(link)).DefaultIfEmpty().Max();
            var weight = file.Source == null ? 1 : WeightOf(file.Source, contents);
            Add(file, file.Problem
                      ?? (depths[file.Path] > DeepestNesting ? $"\"{file.Path}\" has prefabs inside prefabs more than {DeepestNesting} deep."
                          : weight > MostInPrefab ? string.Create(CultureInfo.InvariantCulture, $"\"{file.Path}\" has more than {MostInPrefab:#,0} objects, with those of the prefabs in it.")
                          : null), weight);
        }

        void Add(PrefabFile file, string? problem, long weight = 1)
        {
            // Copies of what has not changed need not be drawn again, and they see that by getting the same object.
            var isSame = former.TryGetValue(file.Path, out var old) && old.Fingerprint == file.Fingerprint && old.Problem == problem
                         && file.Links.All(link => contents.TryGetValue(link, out var inner) && ReferenceEquals(inner, former.GetValueOrDefault(link)))
                         && !IsOutgrown(old) && (old.Source?.Growths.Prefabs.All(link => files.GetValueOrDefault(link)?.Fingerprint == former.GetValueOrDefault(link)?.Fingerprint) ?? true);
            contents[file.Path] = isSame ? old!
                : problem != null ? new PrefabContent(file.Path, file.Fingerprint, file.Links, problem)
                : new PrefabContent(file.Path, file.Fingerprint, file.Source!, file.Links, weight) { GrowthVersion = file.Source!.Growths.Version };
        }
    }

    private static string ChainFrom(PrefabFile start, Dictionary<string, PrefabFile> circle)
    {
        return string.Join(" → ", FindChain(start.Path, start.Path, path => circle.TryGetValue(path, out var file) ? file.Links : []) ?? [start.Path]);
    }

    private static long WeightOf(LevelDocument source, Dictionary<string, PrefabContent> contents)
    {
        long weight = 0;
        foreach (var row in source.Registry.View<PrefabLink>())
        {
            weight += contents[row.Item1.Path ?? ""].Weight; // Each is at most MostInPrefab, so this does not overflow.
        }

        foreach (var row in source.Registry.View<SolidShape>())
        {
            weight += row.Item1.Solid.Faces.Sum(face => (long)face.Vertices.Length) / 100;
        }

        foreach (var row in source.Registry.View<Grown>())
        {
            weight += source.Growths.WeightOf(source.IdOf(row.Entity), contents);
        }

        foreach (var row in source.Registry.View<Repeat>())
        {
            weight += Math.Min(source.Repeats.WeightOf(row.Entity, contents), MostInPrefab + 1);
        }

        return weight + source.Registry.EntityCount;
    }

    private static Dictionary<Layer.Ecs.StableId, string> ExcessIn(LevelDocument document, IReadOnlyDictionary<string, PrefabContent> contents)
    {
        var excess = new Dictionary<Layer.Ecs.StableId, string>();
        var copies = new List<(Layer.Ecs.StableId Id, string Path, long Weight)>();
        long total = 0;
        foreach (var row in document.Registry.View<PrefabLink>())
        {
            var content = contents[row.Item1.Path ?? ""];
            total += content.Weight;
            copies.Add((document.IdOf(row.Entity), content.Path, content.Weight));
        }

        foreach (var row in document.Registry.View<Grown>())
        {
            var (id, weight) = (document.IdOf(row.Entity), document.Growths.WeightOf(document.IdOf(row.Entity), contents));
            total += weight;
            copies.Add((id, row.Item1.Script, weight));
        }

        if (total <= MostInLevel)
        {
            return excess;
        }

        total = 0;
        foreach (var (id, path, weight) in copies.OrderBy(copy => copy.Id))
        {
            total += weight;
            if (total > MostInLevel)
            {
                excess.Add(id, string.Create(CultureInfo.InvariantCulture,
                    $"{(LevelFiles.IsPrefab(path) ? "This copy" : "What has grown")} of \"{path}\" is not shown, because all copies and living objects together have more than {MostInLevel:#,0} objects."));
            }
        }

        return excess;
    }

    private static void ForgetSizes(LevelDocument document, IReadOnlyDictionary<string, PrefabContent> contents)
    {
        if (contents.Count == 0)
        {
            return;
        }

        var used = new HashSet<PrefabLink>();
        foreach (var row in document.Registry.View<PrefabLink>())
        {
            used.Add(row.Item1);
        }

        foreach (var content in contents.Values)
        {
            content.KeepSizes(used);
        }
    }

    private static bool IsSame(IReadOnlyDictionary<string, PrefabContent> a, IReadOnlyDictionary<string, PrefabContent> b)
    {
        return ReferenceEquals(a, b)
               || (a.Count == b.Count && a.All(pair => b.TryGetValue(pair.Key, out var other) && ReferenceEquals(pair.Value, other)));
    }

    // ---------------------------------------------------------------------------------------------------------
    // Circles
    // ---------------------------------------------------------------------------------------------------------

    private static void CheckCycle(LevelDocument document, string own, string link)
    {
        var contents = document.Prefabs.Contents;
        var chain = link == own ? [link]
            : FindChain(link, own, path => contents.TryGetValue(path, out var content) ? content.Links : []);
        if (chain != null)
        {
            throw new LevelEditException("prefab_cycle", $"\"{own}\" would contain itself: {string.Join(" → ", chain.Prepend(own))}.",
                "Take the copy out of one of them first.");
        }
    }

    /// <summary>The shortest way from one prefab into another, both included, or null when there is none. It has at least one step.</summary>
    private static List<string>? FindChain(string from, string to, Func<string, ImmutableArray<string>> linksOf)
    {
        var cameFrom = new Dictionary<string, string>();
        var waiting = new Queue<string>([from]);
        while (waiting.TryDequeue(out var current))
        {
            foreach (var link in linksOf(current))
            {
                if (link == to)
                {
                    var chain = new List<string> { to, current };
                    while (current != from)
                    {
                        chain.Add(current = cameFrom[current]);
                    }

                    chain.Reverse();
                    return chain;
                }

                if (link != from && cameFrom.TryAdd(link, current))
                {
                    waiting.Enqueue(link);
                }
            }
        }

        return null;
    }

    private string Known()
    {
        var names = project == null ? [] : LevelFiles.Everywhere(project).Select(file => file.Path).Where(LevelFiles.IsPrefab).Take(20).ToList();
        return names.Count > 0 ? $"There are: {string.Join(", ", names)}." : "The project has no prefabs yet. make_prefab makes one from objects.";
    }

    private sealed record PrefabFile(string Path, string Fingerprint, LevelDocument? Source, ImmutableArray<string> Links, string? Problem);
}
