//
// OutsideFiles.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Browser;

/// <summary>Files come and go through the browser. The editor asks for them, and <see cref="Host" /> says when one has arrived.</summary>
internal sealed class OutsideFiles : IOutsideFiles
{
    private Action? _arrived;

    // The page has fetched the list by the time that somebody opens a menu. It is a name and a title, again and again.
    public IReadOnlyList<OutsideProject> Samples => [.. Page.Samples().Chunk(2).Select(sample => new OutsideProject(sample[0], sample[1]))];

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
