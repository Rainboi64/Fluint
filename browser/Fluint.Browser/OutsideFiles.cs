//
// OutsideFiles.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Browser;

/// <summary>Files come and go through the browser. The editor asks for them, and <see cref="Host" /> says when one has arrived.</summary>
internal sealed class OutsideFiles : IOutsideFiles
{
    private readonly Dictionary<string, ITexture?> _pictures = [];
    private Action? _arrived;
    private IReadOnlyList<OutsideProject> _samples = [];

    // The page fetches the list beside the program. It is a name, a title and a place on the start screen or nothing, again and again.
    public IReadOnlyList<OutsideProject> Samples => _samples.Count > 0 ? _samples : _samples =
        [.. Page.Samples().Chunk(3).Select(sample => new OutsideProject(sample[0], sample[1]) { Place = int.TryParse(sample[2], CultureInfo.InvariantCulture, out var place) ? place : null })];

    public TextureView? PictureOf(string id)
    {
        if (!_pictures.TryGetValue(id, out var picture))
        {
            _pictures[id] = null;
            Page.AskForSamplePicture(id);
        }

        return picture?.View;
    }

    /// <summary>The picture of a sample has come.</summary>
    public void Pictured(string id, ITexture picture)
    {
        _pictures[id] = picture;
    }

    public void AskForFile()
    {
        Page.AskForFile();
    }

    public void AskForSample(string id)
    {
        Page.AskForSample(id);
    }

    public Action? TakeArrived()
    {
        var arrived = _arrived;
        _arrived = null;
        return arrived;
    }

    public void Give(string name, byte[] content)
    {
        Page.Give(name, content);
    }

    /// <summary>Something can be opened. When something else still waits, it is forgotten.</summary>
    public void Arrive(Action open)
    {
        _arrived = open;
    }
}
