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

    /// <summary>Where prefabs are unless somebody says otherwise.</summary>
    public const string PrefabFolder = "prefabs";

    /// <summary>A prefab has the form of a level: one object per line.</summary>
    public const string PrefabExtension = ".prefab";

    /// <summary>In letters. A longer path is not looked for, because a link can come from anywhere.</summary>
    public const int LongestPrefabPath = 1000;

    public static bool IsPrefab(string path)
    {
        return path.EndsWith(PrefabExtension, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The path for the name of a prefab: <c>door</c> is <c>prefabs/door.prefab</c>, and a folder that is given stays.</summary>
    public static string PrefabPathFor(string name)
    {
        name = name.Trim();
        return (name.Contains('/') ? "" : $"{PrefabFolder}/") + name + (IsPrefab(name) ? "" : PrefabExtension);
    }

    /// <summary>What copies of a prefab are called unless somebody says otherwise: <c>door</c> for <c>prefabs/door.prefab</c>.</summary>
    public static string PrefabNameOf(string path)
    {
        var name = path[(path.LastIndexOf('/') + 1)..];
        return IsPrefab(name) && name.Length > PrefabExtension.Length ? name[..^PrefabExtension.Length] : name;
    }

    public static bool IsLevel(string path)
    {
        return path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsOld(string path)
    {
        return path.EndsWith(OldExtension, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     The path for a name that somebody typed: <c>house</c> is <c>levels/house.level</c>, <c>door.prefab</c> is
    ///     <c>prefabs/door.prefab</c>, and a folder that is given stays.
    /// </summary>
    public static string PathFor(string name)
    {
        if (IsPrefab(name.Trim()))
        {
            return PrefabPathFor(name);
        }

        name = name.Trim();
        return (name.Contains('/') ? "" : $"{Folder}/") + name + (IsLevel(name) ? "" : Extension);
    }

    /// <summary>The path for a name that somebody typed to save this document: a prefab stays a prefab.</summary>
    public static string PathFor(LevelDocument document, string name)
    {
        return document.IsPrefab && !IsLevel(name.Trim()) ? PrefabPathFor(name) : PathFor(name);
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

    /// <summary>Every level and prefab, wherever it is in the project. It goes through all folders, so not on every frame.</summary>
    public static IEnumerable<FileEntry> Everywhere(IVirtualFileSystem project, string folder = "")
    {
        return project.List(folder).SelectMany(entry => entry.IsFolder ? Everywhere(project, entry.Path)
            : IsLevel(entry.Name) || IsPrefab(entry.Name) ? [entry] : Enumerable.Empty<FileEntry>());
    }
}
