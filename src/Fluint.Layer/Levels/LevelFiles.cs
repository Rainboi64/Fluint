//
// LevelFiles.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Layer.Levels;

/// <summary>Where the levels of a project are and what they are called.</summary>
public static class LevelFiles
{
    public const string Folder = "levels";

    public const string Extension = ".level";

    /// <summary>The ending of older versions. Such a file is only read.</summary>
    public const string OldExtension = ".fluint";

    public static bool IsLevel(string path)
    {
        return path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsOld(string path)
    {
        return path.EndsWith(OldExtension, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The path for a name that somebody typed: <c>house</c> is <c>levels/house.level</c>, and a folder that is given stays.</summary>
    public static string PathFor(string name)
    {
        name = name.Trim();
        return (name.Contains('/') ? "" : $"{Folder}/") + name + (IsLevel(name) ? "" : Extension);
    }

    /// <summary>Where the document is saved when nobody says where, or null when it has no file yet.</summary>
    public static string? SavePathOf(LevelDocument document)
    {
        return document.Path is { } path && IsOld(path) ? PathFor(Path.GetFileNameWithoutExtension(path)) : document.Path;
    }

    /// <summary>The levels in their folder and what is in it, and those directly in the project, where older versions put them.</summary>
    public static IReadOnlyList<FileEntry> In(IVirtualFileSystem project)
    {
        return [.. Below(Folder), .. Levels("")];

        IEnumerable<FileEntry> Below(string folder)
        {
            return Levels(folder).Concat(project.List(folder).Where(entry => entry.IsFolder).SelectMany(entry => Below(entry.Path)));
        }

        IEnumerable<FileEntry> Levels(string folder)
        {
            return project.List(folder).Where(entry => !entry.IsFolder && (IsLevel(entry.Name) || IsOld(entry.Name)));
        }
    }
}
