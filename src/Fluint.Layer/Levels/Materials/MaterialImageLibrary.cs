//
// MaterialImageLibrary.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Threading;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Layer.Levels.Materials;

/// <summary>
///     The images of materials as they were last read. Kept by the host and not in a module, as <see cref="MaterialLibrary" />
///     is; used by <see cref="IMaterialImages" /> only, and only with <see cref="Gate" /> taken.
/// </summary>
public sealed class MaterialImageLibrary
{
    public Lock Gate
    {
        get;
    } = new();

    /// <summary>By the path of the file.</summary>
    public Dictionary<string, KnownImage> Images
    {
        get;
    } = new(StringComparer.Ordinal);

    /// <summary>See <see cref="IMaterialImages.Version" />.</summary>
    public long Version
    {
        get;
        set;
    }

    /// <summary>When old images were last given up, as <see cref="Environment.TickCount64" />.</summary>
    public long Swept
    {
        get;
        set;
    }
}

/// <summary>What is known about the file of an image.</summary>
public sealed class KnownImage
{
    /// <summary>The file as it was when it was read, to see whether it has to be read again. Null when there is none.</summary>
    public FileEntry? File;

    /// <summary>Of its content.</summary>
    public string Fingerprint = "";

    /// <summary>How many bytes the pixels would have if there was room for them, or 0 when there was.</summary>
    public long FullSize;

    /// <summary>Whether nothing in the file is transparent.</summary>
    public bool IsSolid = true;

    public ImagePixels? Pixels;
    public string? Problem;

    /// <summary>In UTC.</summary>
    public DateTime ReadAt;

    /// <summary>The work of reading the file, or null when nothing is being read.</summary>
    public IBackgroundWork? Reading;

    /// <summary>How many bytes the pixels will have that are being read.</summary>
    public long Reserved;

    /// <summary>The revision of the project's files when the file was last looked at.</summary>
    public long? Seen;

    /// <summary>When somebody last asked for it, as <see cref="Environment.TickCount64" />.</summary>
    public long Used;
}
