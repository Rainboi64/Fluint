//
// LevelPaths.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.IO;
using System.Linq;
using Fluint.Layer.Levels;

namespace Fluint.Levels.Editor;

/// <summary>Keeps paths from commands and agents inside a folder.</summary>
/// <remarks>
///     It refuses absolute paths, <c>..</c> and links that lead outside. It does not protect against another
///     program swapping a folder for a link between the check and the write.
/// </remarks>
public sealed class LevelPaths : ILevelPaths
{
    public string Resolve(string folder, string relativePath, params string[] extensions)
    {
        var root = Path.GetFullPath(folder);
        var example = extensions.Length > 0 ? $"level{extensions[0]}" : "exports/level.glb";
        if (string.IsNullOrWhiteSpace(relativePath) || relativePath.Contains('\0'))
        {
            throw new LevelEditException("invalid_path", "The path is empty.", $"Give one like \"{example}\".");
        }

        // Backslashes are separators on Windows and ordinary characters elsewhere. Treat them alike.
        var normal = relativePath.Replace('\\', '/');
        if (Path.IsPathRooted(relativePath) || normal.StartsWith('/') || normal.StartsWith('~')
            || normal.Contains(':') || normal.Split('/').Contains(".."))
        {
            throw Outside(root, relativePath, example);
        }

        var full = Path.GetFullPath(normal, root);
        if (!IsUnder(full, root) || !IsUnder(Real(full), Real(root)))
        {
            throw Outside(root, relativePath, example);
        }

        if (extensions.Length > 0)
        {
            var ending = Path.GetExtension(full);
            if (!extensions.Contains(ending, StringComparer.OrdinalIgnoreCase))
            {
                throw new LevelEditException("invalid_path", $"\"{relativePath}\" does not end in {string.Join(" or ", extensions)}.",
                    $"Give one like \"{example}\".");
            }
        }

        return full;
    }

    private static LevelEditException Outside(string root, string path, string example)
    {
        return new LevelEditException("invalid_path", $"\"{path}\" is not inside the project folder \"{root}\".",
            $"Give a path relative to that folder, like \"{example}\".");
    }

    private static bool IsUnder(string path, string root)
    {
        return path.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar,
            StringComparison.Ordinal);
    }

    // The path after following links. Works from the top, because only the last part may not exist yet.
    private static string Real(string path)
    {
        var current = Path.GetPathRoot(path)!;
        foreach (var part in path[current.Length..].Split(Path.DirectorySeparatorChar,
                     StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            FileSystemInfo info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            if (info.LinkTarget is not null)
            {
                current = Path.GetFullPath(info.ResolveLinkTarget(true)?.FullName ?? info.LinkTarget,
                    Path.GetDirectoryName(current)!);

                // The target's own path can contain links as well (on macOS /var is one).
                current = Real(current);
            }
        }

        return current;
    }
}
