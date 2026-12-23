//
// FileEntry.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;

namespace Fluint.Layer.VirtualFileSystem;

/// <summary>A file or folder of the project, as it was when it was looked up.</summary>
/// <param name="Path">Its path in the project, for example <c>textures/brick.png</c>.</param>
/// <param name="IsFolder">Whether it is a folder.</param>
/// <param name="Size">In bytes; 0 for a folder.</param>
/// <param name="Changed">When it was last written, in UTC.</param>
public sealed record FileEntry(string Path, bool IsFolder, long Size, DateTime Changed)
{
    /// <summary>The last part of the path, with its ending.</summary>
    public string Name => Path[(Path.LastIndexOf('/') + 1)..];
}
