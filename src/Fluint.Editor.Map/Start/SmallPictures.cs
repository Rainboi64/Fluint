//
// SmallPictures.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using Fluint.Editor.Map.Panels;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Threading;

namespace Fluint.Editor.Map.Start;

/// <summary>Pictures that are the content of a picture file somewhere. They are read beside the screen, and one per frame goes to the graphics card.</summary>
/// <remarks>For the main thread.</remarks>
internal sealed class SmallPictures(IGraphicsFactory graphics, IBackground background, IImageReader? reader) : IDisposable
{
    // The longer side in pixels: as wide as the largest place for one on a sharp display.
    private const int Side = 800;

    private readonly ConcurrentQueue<(string Id, ImagePixels Pixels)> _done = new();
    private readonly Dictionary<string, ImagePixels?> _known = new(StringComparer.Ordinal);
    private readonly Thumbnails _textures = new();
    private readonly List<IBackgroundWork> _work = [];

    /// <summary>Once per frame, before the first <see cref="Of" />.</summary>
    public void Begin()
    {
        _textures.Begin(graphics);
        _work.RemoveAll(work => work.HasEnded);
        if (_done.TryDequeue(out var done))
        {
            _known[done.Id] = done.Pixels;
        }
    }

    /// <param name="id">What it is known by.</param>
    /// <param name="read">Reads it, beside the main thread, or null when there is none.</param>
    public TextureView? Of(string id, Func<byte[]?>? read)
    {
        if (reader == null || read == null)
        {
            return null;
        }

        if (!_known.TryGetValue(id, out var pixels))
        {
            _known[id] = null;
            _work.Add(background.Start("Small picture", () =>
            {
                Read(id, read);
                return false;
            }, BackgroundKind.Patient));
        }

        return pixels == null ? null : _textures.Of(pixels);
    }

    /// <summary>There is another picture, which is read when somebody asks for it.</summary>
    public void Forget(string id)
    {
        _known.Remove(id);
    }

    public void Dispose()
    {
        // It runs code of this module, which can only be unloaded once that has ended.
        _work.ForEach(work => work.Wait(TimeSpan.MaxValue));
        _textures.Dispose();
    }

    private void Read(string id, Func<byte[]?> read)
    {
        try
        {
            if (read() is { } file)
            {
                _done.Enqueue((id, reader!.Read(file, Side)));
            }
        }
        catch (Exception)
        {
            // Then it has only an icon. It can come from any module.
        }
    }
}
