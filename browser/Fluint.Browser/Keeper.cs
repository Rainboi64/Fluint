//
// Keeper.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Levels;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Browser;

/// <summary>
///     Keeps what somebody is doing, so that it is there again after the page was closed: the files of the project, and every open level with what is not
///     saved in it. Only what has changed goes to the store. The undo steps are not kept.
/// </summary>
/// <param name="workspace">What is open.</param>
/// <param name="documents">Writes levels.</param>
/// <param name="files">Says when a file of the project has changed.</param>
/// <param name="store">Where it goes.</param>
internal sealed class Keeper(LevelWorkspace workspace, ILevelDocuments documents, IVirtualFileSystem files, IProjectStore store)
{
    /// <summary>What an older version of the page has kept is called so: one archive with everything.</summary>
    public const string Name = "kept.zip";

    /// <summary>Not reachable as a file of the project, because of the dot.</summary>
    public const string Folder = ".kept";

    private const string Index = Folder + "/open.json";

    /// <summary>It waits until the hand rests, but not longer than <see cref="Longest" />. What did not work is tried again after <see cref="Again" />.</summary>
    internal static readonly TimeSpan Rest = TimeSpan.FromSeconds(1.5), Longest = TimeSpan.FromSeconds(15), Again = TimeSpan.FromSeconds(30);

    // What the store has, or for a project that is not there yet what it began with.
    private Dictionary<string, (long Length, DateTime Changed)> _files = [];
    private HashSet<string> _drafts = [];

    private (long Files, long Levels) _kept, _seen;
    private Sent? _sent;
    private TimeSpan _changed, _firstChange, _failed;
    private bool _isWaiting;

    /// <summary>What it is called in the store.</summary>
    public string Id
    {
        get;
        private set;
    } = "";

    public string Title
    {
        get;
        set;
    } = "";

    /// <summary>Whether the store has it. A sample that nobody has changed is not worth it.</summary>
    public bool IsStored
    {
        get;
        private set;
    }

    public bool IsFolder
    {
        get;
        private set;
    }

    private int _version;

    /// <summary>Why the last attempt did not work, as in <see cref="Saved.Result" />, or null.</summary>
    public string? Problem
    {
        get;
        private set;
    }

    /// <summary>Whether the store has everything, or there is nothing yet that would be a loss.</summary>
    public bool IsKept => _sent == null && _kept == Now();

    /// <summary>A project was just opened.</summary>
    /// <param name="id">Of a new one, or of one that the store has.</param>
    /// <param name="title">What the person calls it.</param>
    /// <param name="version">In the store. Null when it is not there.</param>
    /// <param name="isFolder">Whether it is a folder of the computer.</param>
    /// <param name="isWorth">Whether it goes to the store before anybody has changed something.</param>
    /// <param name="drafts">What the store has of the levels that were open.</param>
    public void Begin(string id, string title, int? version = null, bool isFolder = false, bool isWorth = false, IEnumerable<string>? drafts = null)
    {
        (Id, Title, IsStored, IsFolder, _version, Problem, _sent) = (id, title, version != null, isFolder, version ?? 0, null, null);
        (_files, _drafts) = (Look(), [.. drafts ?? []]);
        _seen = Now();
        _kept = isWorth ? (-1, -1) : _seen;
        _isWaiting = isWorth;
        (_changed, _firstChange) = (TimeSpan.MinValue / 2, TimeSpan.MinValue / 2);
    }

    /// <summary>What is open is somebody else's by now, so it goes to the store as another project.</summary>
    public void BeginAgain(string id, string title)
    {
        Begin(id, title, isWorth: true);
    }

    /// <summary>Call it once per frame.</summary>
    /// <param name="time">Of any clock.</param>
    public void Update(TimeSpan time)
    {
        var now = Now();
        if (now != _seen)
        {
            (_seen, _changed) = (now, time);
            if (!_isWaiting)
            {
                (_isWaiting, _firstChange) = (true, time);
            }
        }

        if (_sent == null && _isWaiting && (time - _changed >= Rest || time - _firstChange >= Longest) && (Problem == null || time - _failed >= Again))
        {
            _failed = time; // In case it does not work.
            Save();
        }
    }

    /// <summary>Without waiting for the hand to rest.</summary>
    public void KeepNow()
    {
        if (_sent == null && Now() != _kept)
        {
            Save();
        }
    }

    /// <summary>What came of it. See <see cref="Saved.Result" />.</summary>
    public void Answer(Saved saved)
    {
        if (_sent is not { } sent || saved.Id != Id)
        {
            return; // Of the project before.
        }

        _sent = null;
        if (saved.Result == "ok")
        {
            (_files, _drafts, _kept, IsStored, Problem) = (sent.Files, sent.Drafts, sent.State, true, null);
            _version++;
        }
        else
        {
            // What was sent is not there, so the next time it is sent once more with what has changed until then.
            (Problem, _isWaiting) = (saved.Result == "again" ? null : saved.Result, true);
        }
    }

    /// <summary>Another program has changed a file, and so did somebody here or not.</summary>
    public bool IsChanged(string path)
    {
        return StateOf(Path.Combine(workspace.ProjectFolder, path)) != (_files.TryGetValue(path, out var known) ? known : ((long, DateTime)?)null);
    }

    /// <summary>The store has the file as it is now.</summary>
    public void Knows(string path)
    {
        if (StateOf(Path.Combine(workspace.ProjectFolder, path)) is { } state)
        {
            _files[path] = state;
        }
        else
        {
            _files.Remove(path);
        }
    }

    private void Save()
    {
        _isWaiting = false;
        var state = Now();
        var there = Look();
        // What begins with a dot is written by Fluint itself, for Git, and nobody would miss it.
        if (state.Item2 == _kept.Levels && there.Concat(_files).Where(file => IsStored || !file.Key.StartsWith('.'))
                .All(file => there.TryGetValue(file.Key, out var now) && _files.TryGetValue(file.Key, out var known) && now == known))
        {
            // Somebody has looked for changes, and there were none.
            _kept = state;
            return;
        }

        var (changed, contents) = (new List<StoredFile>(), new List<byte[]>());
        foreach (var (path, file) in there)
        {
            if (!IsStored || !_files.TryGetValue(path, out var known) || known != file)
            {
                Add(path, File.ReadAllBytes(Path.Combine(workspace.ProjectFolder, path)), file.Changed);
            }
        }

        string[] deleted = IsStored ? [.. _files.Keys.Where(path => !there.ContainsKey(path))] : [];
        var drafts = new HashSet<string>();
        var open = workspace.Documents.Select((document, number) =>
        {
            string? draft = null;
            if (document.IsModified || document.Path == null)
            {
                draft = $"{Folder}/{number}{(document.IsPrefab ? LevelFiles.PrefabExtension : LevelFiles.Extension)}";
                drafts.Add(draft);
                Add(draft, documents.ToBytes(document), DateTime.UtcNow);
            }

            return new Kept(document.Path, draft, document.FileFingerprint, document.IsModified);
        }).ToArray();
        Add(Index, JsonSerializer.SerializeToUtf8Bytes(new KeptLevels(open, Math.Max(workspace.Documents.IndexOf(workspace.Current!), 0))), DateTime.UtcNow);
        _sent = new Sent(state, there, drafts);
        store.Save(new Saving(Id, Title, _version, !IsStored, IsFolder, changed, [.. deleted, .. _drafts.Where(draft => !drafts.Contains(draft))]), Together(contents));

        void Add(string path, byte[] content, DateTime time)
        {
            changed.Add(new StoredFile(path, (time - DateTime.UnixEpoch).TotalMilliseconds, content.Length));
            contents.Add(content);
        }
    }

    private static byte[] Together(List<byte[]> contents)
    {
        var all = new byte[contents.Sum(content => (long)content.Length)];
        var at = 0;
        foreach (var content in contents)
        {
            content.CopyTo(all, at);
            at += content.Length;
        }

        return all;
    }

    private (long, long) Now()
    {
        var levels = 17L;
        foreach (var document in workspace.Documents)
        {
            levels = (levels * 31) + document.Revision;
            levels = (levels * 31) + document.SavedRevision;
            levels = (levels * 31) + (ReferenceEquals(document, workspace.Current) ? 1 : 0);
        }

        return (files.Revision, levels);
    }

    private Dictionary<string, (long Length, DateTime Changed)> Look()
    {
        var root = new DirectoryInfo(workspace.ProjectFolder);
        return !root.Exists ? [] : root.EnumerateFiles("*", SearchOption.AllDirectories)
            .ToDictionary(file => Path.GetRelativePath(root.FullName, file.FullName).Replace('\\', '/'), file => (file.Length, file.LastWriteTimeUtc));
    }

    private static (long, DateTime)? StateOf(string file)
    {
        return new FileInfo(file) is { Exists: true } there ? (there.Length, there.LastWriteTimeUtc) : null;
    }

    /// <summary>Whether the levels that were open are written down there.</summary>
    public static bool IsIn(string folder)
    {
        return File.Exists(Path.Combine(folder, Index));
    }

    /// <summary>Opens the levels as they were, in a project folder that has everything that was kept.</summary>
    /// <returns>At least one level, and which of them was in front.</returns>
    public static (IReadOnlyList<LevelDocument> Levels, int Current) Restore(ILevelDocuments documents, string folder)
    {
        var index = Path.Combine(folder, Index);
        var open = JsonSerializer.Deserialize<KeptLevels>(File.ReadAllBytes(index))!;
        var levels = open.Levels.Select(kept =>
        {
            if (kept.Draft == null)
            {
                return documents.Open(kept.Path!);
            }

            var level = documents.FromBytes(File.ReadAllBytes(Path.Combine(folder, kept.Draft)));
            (level.Path, level.FileFingerprint, level.IsPrefab) = (kept.Path, kept.Fingerprint, LevelFiles.IsPrefab(kept.Draft));
            level.SavedRevision = kept.IsModified ? -1 : level.Revision;
            return level;
        }).ToList();
        Directory.Delete(Path.Combine(folder, Folder), true);
        return levels.Count > 0 ? (levels, Math.Clamp(open.Current, 0, levels.Count - 1)) : ([documents.Create()], 0);
    }

    private sealed record Sent((long, long) State, Dictionary<string, (long Length, DateTime Changed)> Files, HashSet<string> Drafts);

    internal sealed record KeptLevels(IReadOnlyList<Kept> Levels, int Current);

    /// <param name="Path">Its file in the project, if it has one.</param>
    /// <param name="Draft">Where it is in the archive as it was, when its file does not have all of it.</param>
    /// <param name="Fingerprint">Of its file when it was opened.</param>
    /// <param name="IsModified">Whether there was something to save.</param>
    internal sealed record Kept(string? Path, string? Draft, string? Fingerprint, bool IsModified);
}
