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
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Threading;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Editor.Map.Panels;

/// <summary>Small versions of the pictures in a project. Files are read beside the picture, so a frame only gets what is ready.</summary>
/// <remarks>For the main thread. Only what is asked for in a frame is read, so a folder with thousands of pictures costs what is seen of it.</remarks>
/// <param name="reader">Null when only pixels are shown that are there already. The same goes for the next one.</param>
/// <param name="background">Reads the files.</param>
internal sealed class Thumbnails(IImageReader? reader = null, IBackground? background = null) : IDisposable
{
    /// <summary>The longer side of a small version, in pixels. Twice as much as a tile shows, for a sharp display.</summary>
    public const int Side = 128;

    // What is kept on the graphics card, about 25 MB.
    private const int Most = 400;

    // Pictures that are read at the same time, and given to the graphics card in one frame.
    private const int Readers = 3;

    private const long LargestFile = 100_000_000;

    private readonly ConcurrentQueue<(string Path, DateTime Changed, ImagePixels? Pixels)> _done = new();
    // By the path of a file, or by pixels that somebody else has read.
    private readonly Dictionary<object, Entry> _known = [];
    private readonly List<IBackgroundWork> _reading = [];
    private long _frame;
    private IGraphicsFactory? _graphics;
    private volatile bool _isDisposed;

    /// <summary>Once per frame, before the first <see cref="Of" />.</summary>
    public void Begin(IGraphicsFactory graphics)
    {
        _frame++;
        _graphics = graphics;
        _reading.RemoveAll(work => work.HasEnded);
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
                entry.Texture = Upload(graphics, pixels);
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
        if (reader?.CanRead(file.Name) != true || background == null || file.Size > LargestFile)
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
            _reading.Add(background.Start("Small picture", () =>
            {
                Read(project, file);
                return false;
            }));
        }

        return entry.Texture?.View;
    }

    /// <summary>The same for pixels that are there already, such as the image of a material.</summary>
    public TextureView? Of(ImagePixels pixels)
    {
        if (!_known.TryGetValue(pixels, out var entry))
        {
            if (_graphics == null)
            {
                return null;
            }

            _known[pixels] = entry = new Entry { Texture = Upload(_graphics, pixels) };
        }

        entry.Used = _frame;
        return entry.Texture?.View;
    }

    public void Dispose()
    {
        // What is read runs code of this module, which can only be unloaded once it has ended.
        _isDisposed = true;
        _reading.ForEach(work => work.Wait(TimeSpan.MaxValue));
        foreach (var entry in _known.Values)
        {
            entry.Texture?.Dispose();
        }

        _known.Clear();
    }

    private static ITexture Upload(IGraphicsFactory graphics, ImagePixels pixels)
    {
        using var textures = graphics.CreateTextureFactory();
        var texture = textures.CreateTexture(pixels.Width, pixels.Height);
        texture.SetData(pixels.Data);
        return texture;
    }

    private void Read(IVirtualFileSystem project, FileEntry file)
    {
        ImagePixels? pixels = null;
        try
        {
            pixels = _isDisposed ? null : reader!.Read(project.Read(file.Path), Side);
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
