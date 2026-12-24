//
// Thumbnails.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Editor.Map.Panels;

/// <summary>Small versions of the pictures in a project. Files are read on other threads, so a frame only gets what is ready.</summary>
/// <remarks>For the main thread. Only what is asked for in a frame is read, so a folder with thousands of pictures costs what is seen of it.</remarks>
internal sealed class Thumbnails(IImageReader reader) : IDisposable
{
    /// <summary>The longer side of a small version, in pixels. Twice as much as a tile shows, for a sharp display.</summary>
    public const int Side = 128;

    // What is kept on the graphics card, about 25 MB.
    private const int Most = 400;

    // Pictures that are read at the same time, and given to the graphics card in one frame.
    private const int Readers = 3;

    private const long LargestFile = 100_000_000;

    private readonly ConcurrentQueue<(string Path, DateTime Changed, ImagePixels? Pixels)> _done = new();
    private readonly Dictionary<string, Entry> _known = new(StringComparer.Ordinal);
    private readonly List<Task> _reading = [];
    private long _frame;
    private volatile bool _isDisposed;

    /// <summary>Once per frame, before the first <see cref="Of" />.</summary>
    public void Begin(IGraphicsFactory graphics)
    {
        _frame++;
        _reading.RemoveAll(task => task.IsCompleted);
        for (var i = 0; i < Readers && _done.TryDequeue(out var done); i++)
        {
            if (!_known.TryGetValue(done.Path, out var entry))
            {
                continue;
            }

            entry.IsReading = false;
            entry.Texture?.Dispose();
            entry.Texture = null;
            if (done.Pixels is { } pixels)
            {
                using var textures = graphics.CreateTextureFactory();
                entry.Texture = textures.CreateTexture(pixels.Width, pixels.Height);
                entry.Texture.SetData(pixels.Data);
            }
        }

        if (_known.Count > Most)
        {
            // Not what the last frame showed: the graphics card may still be drawing it.
            foreach (var (path, entry) in _known.Where(pair => !pair.Value.IsReading && pair.Value.Used < _frame - 3).OrderBy(pair => pair.Value.Used)
                         .Take(_known.Count - Most).ToList())
            {
                entry.Texture?.Dispose();
                _known.Remove(path);
            }
        }
    }

    /// <summary>The small version of a file, or null as long as there is none.</summary>
    public TextureView? Of(FileEntry file, IVirtualFileSystem project)
    {
        if (!reader.CanRead(file.Name) || file.Size > LargestFile)
        {
            return null;
        }

        if (!_known.TryGetValue(file.Path, out var entry))
        {
            _known[file.Path] = entry = new Entry();
        }

        entry.Used = _frame;
        // The old one stays until the new one is there.
        if (entry.Changed != file.Changed && !entry.IsReading && _reading.Count < Readers)
        {
            (entry.Changed, entry.IsReading) = (file.Changed, true);
            _reading.Add(Task.Run(() => Read(project, file)));
        }

        return entry.Texture?.View;
    }

    public void Dispose()
    {
        // What is read runs code of this module, which can only be unloaded once it has ended.
        _isDisposed = true;
        Task.WaitAll([.. _reading]);
        foreach (var entry in _known.Values)
        {
            entry.Texture?.Dispose();
        }

        _known.Clear();
    }

    private void Read(IVirtualFileSystem project, FileEntry file)
    {
        ImagePixels? pixels = null;
        try
        {
            pixels = _isDisposed ? null : reader.Read(project.Read(file.Path), Side);
        }
        catch (Exception exception) when (exception is LevelEditException or InvalidDataException or OutOfMemoryException)
        {
            // Then it has only an icon. When the file changes it is tried again.
        }

        _done.Enqueue((file.Path, file.Changed, pixels));
    }

    private sealed class Entry
    {
        public DateTime? Changed;
        public bool IsReading;
        public ITexture? Texture;
        public long Used;
    }
}
