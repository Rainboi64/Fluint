//
// LevelPictures.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Levels;
using Fluint.Layer.Threading;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Editor.Map.Panels;

/// <summary>Small drawings of the levels and prefabs in a project. One file at a time is opened for it, and closed when it is drawn.</summary>
/// <remarks>
///     For the main thread, to which levels belong. A file is only read when a frame shows it, and a large one never: that would stop the
///     frame it is read in.
/// </remarks>
internal sealed class LevelPictures(ILevelDocuments documents, IPrefabs? prefabs, ISolidTriangulator triangulator, IBackground background)
{
    // Many times the size of a level that a person has built by hand. Takes a few hundredths of a second.
    private const long LargestFile = 1_000_000;

    // On a tile one cannot see more than these, and there can be many tiles.
    private const int MostParts = 90;

    private const int Most = 500;

    // Copies of large prefabs may take long. Then it is drawn as far as it is.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);

    private readonly Dictionary<string, Entry> _known = new(StringComparer.Ordinal);
    private (string Path, LevelDocument Document, MapScene Scene, long Since)? _open;
    private string? _wanted;

    /// <summary>Once per frame, before the first <see cref="Of" />.</summary>
    public void Begin()
    {
        if (_open is { } open)
        {
            Follow(open.Path, open.Document, open.Scene, open.Since);
        }
        else if (_wanted is { } path)
        {
            Open(path);
        }

        _wanted = null;
        if (_known.Count > Most)
        {
            _known.Clear();
        }
    }

    /// <summary>The drawing of a file, or null as long as there is none.</summary>
    public ObjectDrawing? Of(FileEntry file)
    {
        if (file.Size > LargestFile || !(LevelFiles.IsLevel(file.Name) || LevelFiles.IsPrefab(file.Name)))
        {
            return null;
        }

        if (!_known.TryGetValue(file.Path, out var entry))
        {
            _known[file.Path] = entry = new Entry();
        }

        // The old one stays until the new one is there.
        if (entry.Changed != file.Changed && _open == null && _wanted == null)
        {
            (entry.Changed, _wanted) = (file.Changed, file.Path);
        }

        return entry.Drawing;
    }

    private void Open(string path)
    {
        try
        {
            _open = (path, documents.Open(path), new MapScene(triangulator, background), Stopwatch.GetTimestamp());
        }
        catch (LevelEditException)
        {
            // Then it has only an icon. When the file changes it is tried again.
        }
    }

    private void Follow(string path, LevelDocument document, MapScene scene, long since)
    {
        prefabs?.Update(document);
        scene.Update(document);
        if (scene.IsWaiting && Stopwatch.GetElapsedTime(since) < Patience)
        {
            return;
        }

        _open = null;
        var objects = scene.Shown.Where(item => item.Solid != null || item.Shape != null).ToList();
        if (objects.Count > 0 && _known.TryGetValue(path, out var entry))
        {
            entry.Drawing = ObjectDrawing.Of(objects, objects.Select(item => item.Bounds).Aggregate((all, one) => all.Union(one)), MostParts);
        }
    }

    private sealed class Entry
    {
        public DateTime? Changed;
        public ObjectDrawing? Drawing;
    }
}
