//
// Keeper.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Levels;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Browser;

/// <summary>
///     Keeps what somebody is doing, so that it is there again after the page was closed: the files of the project, and every open level with what is not
///     saved in it. The undo steps are not kept.
/// </summary>
/// <param name="workspace">What is open.</param>
/// <param name="documents">Writes levels.</param>
/// <param name="files">Says when a file of the project has changed.</param>
/// <param name="keep">Gets everything as one archive, which <see cref="Projects.Prepare" /> opens again under <see cref="Name" />.</param>
internal sealed class Keeper(LevelWorkspace workspace, ILevelDocuments documents, IVirtualFileSystem files, Action<byte[]> keep)
{
    /// <summary>What such an archive is called.</summary>
    public const string Name = "kept.zip";

    // Not reachable as a file of the project, because of the dot.
    private const string Folder = ".kept", Index = Folder + "/open.json";

    /// <summary>It waits until the hand rests, but not longer than <see cref="Longest" />.</summary>
    internal static readonly TimeSpan Rest = TimeSpan.FromSeconds(1.5), Longest = TimeSpan.FromSeconds(15);

    private (long Files, long Levels) _kept, _seen;
    private TimeSpan _changed, _firstChange;
    private bool _isWaiting;

    /// <summary>What is open now needs no keeping: it was just opened.</summary>
    public void Begin()
    {
        _kept = _seen = Now();
        _isWaiting = false;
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

        if (_isWaiting && (time - _changed >= Rest || time - _firstChange >= Longest))
        {
            _isWaiting = false;
            if (_seen != _kept)
            {
                _kept = _seen;
                keep(Pack());
            }
        }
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

    /// <summary>Everything as one archive.</summary>
    public byte[] Pack()
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            var root = workspace.ProjectFolder;
            foreach (var path in Directory.Exists(root) ? Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories) : [])
            {
                Add(Path.GetRelativePath(root, path).Replace('\\', '/'), File.ReadAllBytes(path));
            }

            var open = workspace.Documents.Select((document, number) =>
            {
                string? draft = null;
                if (document.IsModified || document.Path == null)
                {
                    draft = $"{Folder}/{number}{(document.IsPrefab ? LevelFiles.PrefabExtension : LevelFiles.Extension)}";
                    Add(draft, documents.ToBytes(document));
                }

                return new Kept(document.Path, draft, document.FileFingerprint, document.IsModified);
            }).ToArray();
            Add(Index, JsonSerializer.SerializeToUtf8Bytes(new KeptLevels(open, Math.Max(workspace.Documents.IndexOf(workspace.Current!), 0))));

            void Add(string name, byte[] content)
            {
                // It stays on this computer, so there is no reason to spend time on making it small.
                using var entry = archive.CreateEntry(name, CompressionLevel.NoCompression).Open();
                entry.Write(content);
            }
        }

        return stream.ToArray();
    }

    /// <summary>Opens the levels as they were, in a project folder that has everything of such an archive.</summary>
    /// <returns>At least one level, and which of them was in front.</returns>
    public static (IReadOnlyList<LevelDocument> Levels, int Current) Restore(ILevelDocuments documents, string folder)
    {
        var index = Path.Combine(folder, Index);
        var open = JsonSerializer.Deserialize<KeptLevels>(File.ReadAllBytes(index))!;
        // The folder is hidden from everybody else, so its files have to come out of it for a moment.
        var levels = open.Levels.Select(kept =>
        {
            if (kept.Draft == null)
            {
                return documents.Open(kept.Path!);
            }

            var name = "kept-draft" + Path.GetExtension(kept.Draft);
            var draft = Path.Combine(folder, name);
            File.Move(Path.Combine(folder, kept.Draft), draft);
            var level = documents.Open(name);
            File.Delete(draft);
            var isPrefab = level.IsPrefab;
            (level.Path, level.FileFingerprint) = (kept.Path, kept.Fingerprint);
            level.IsPrefab = isPrefab;
            level.SavedRevision = kept.IsModified ? -1 : level.Revision;
            return level;
        }).ToList();
        Directory.Delete(Path.Combine(folder, Folder), true);
        return levels.Count > 0 ? (levels, Math.Clamp(open.Current, 0, levels.Count - 1)) : ([documents.Create()], 0);
    }

    internal sealed record KeptLevels(IReadOnlyList<Kept> Levels, int Current);

    /// <param name="Path">Its file in the project, if it has one.</param>
    /// <param name="Draft">Where it is in the archive as it was, when its file does not have all of it.</param>
    /// <param name="Fingerprint">Of its file when it was opened.</param>
    /// <param name="IsModified">Whether there was something to save.</param>
    internal sealed record Kept(string? Path, string? Draft, string? Fingerprint, bool IsModified);
}
