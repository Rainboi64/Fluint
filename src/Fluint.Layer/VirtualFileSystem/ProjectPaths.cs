//
// ProjectPaths.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.IO;
using System.Linq;
using System.Text;
using Fluint.Layer.Levels;

namespace Fluint.Layer.VirtualFileSystem;

/// <summary>The rules for paths in a project, as far as they can be checked without looking at a disk. Also for paths that come from another program.</summary>
public static class ProjectPaths
{
    /// <summary>Where deleted files go. Only <c>Move</c> may name it, to bring something back.</summary>
    public const string Trash = ".trash";

    /// <summary>What was said with agents. They must not be able to rewrite it.</summary>
    public const string Chats = "chats";

    private const string Example = "Give one relative to the project, like \"textures/brick.png\".";

    // Windows gives these names to devices, with any ending: "aux.png" cannot be a file there.
    private static readonly string[] Devices =
    [
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        .. "123456789¹²³".SelectMany(digit => new[] { $"COM{digit}", $"LPT{digit}" })
    ];

    /// <summary>The parts of a path that stays in the project and is written the one way that is allowed.</summary>
    /// <exception cref="LevelEditException">It is not such a path.</exception>
    public static string[] Split(string path, bool mayBeInTrash = false)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw Invalid("The path is empty.", Example);
        }

        var parts = path.Split('/');
        if (path.StartsWith('/') || path.StartsWith('~') || parts.Contains("..") || Path.IsPathRooted(path) || path is [_, ':', ..])
        {
            throw Invalid($"\"{path}\" is not inside the project.", Example);
        }

        if (path.Contains('\\'))
        {
            throw Invalid($"\"{path}\" has a \\ in it.", "Folders are separated with / on every system.");
        }

        if (parts.Any(part => part is "" or ".") || path.Any(char.IsControl) || !IsNormalized(path))
        {
            throw Invalid($"\"{path}\" is not written the usual way.", Example);
        }

        var inTrash = mayBeInTrash && parts.Length > 2 && parts[0] == Trash;
        if (parts.Skip(inTrash ? 2 : 0).Any(IsHidden))
        {
            throw Invalid($"\"{path}\" has a name that starts with a dot. Those are not part of the project.", null);
        }

        return parts;
    }

    public static bool IsHidden(string name)
    {
        return name.StartsWith('.');
    }

    /// <summary>Whether a name that is on the disk can be written as part of a path at all.</summary>
    public static bool IsReachable(string name)
    {
        return !IsHidden(name) && !name.Contains('\\') && !name.Any(char.IsControl);
    }

    /// <summary>Refuses a new name that some system could not store.</summary>
    public static void CheckNew(string name)
    {
        if (name.IndexOfAny(['<', '>', ':', '"', '|', '?', '*']) is var at and >= 0)
        {
            throw Invalid($"\"{name}\" has a {name[at]} in it, which Windows does not allow in names.", null);
        }

        if (name[^1] is '.' or ' ' || name[0] == ' ')
        {
            throw Invalid($"\"{name}\" begins or ends with a space or ends with a dot, which Windows does not keep.", null);
        }

        if (Devices.Contains(name.Split('.')[0].TrimEnd(), StringComparer.OrdinalIgnoreCase))
        {
            throw Invalid($"\"{name}\" is the name of a device on Windows.", "Use another name.");
        }

        if (Encoding.UTF8.GetByteCount(name) > 255)
        {
            throw Invalid($"\"{name[..40]}...\" is too long for a name.", null);
        }
    }

    private static bool IsNormalized(string path)
    {
        try
        {
            return path.IsNormalized();
        }
        catch (ArgumentException)
        {
            return false; // Half of a letter, which only a program can write.
        }
    }

    private static LevelEditException Invalid(string message, string? hint)
    {
        return new LevelEditException("invalid_path", message, hint);
    }
}
