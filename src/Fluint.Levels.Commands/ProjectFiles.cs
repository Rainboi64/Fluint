//
// ProjectFiles.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.IO;
using Fluint.Layer.Levels;

namespace Fluint.Levels.Commands;

/// <summary>Writing files next to the levels.</summary>
internal static class ProjectFiles
{
    /// <exception cref="LevelEditException">The file exists and may not be replaced.</exception>
    public static void CheckFree(string path, bool overwrite)
    {
        if (File.Exists(path) && !overwrite)
        {
            throw new LevelEditException("file_exists", $"{Path.GetFileName(path)} already exists.",
                "Use another name, or set overwrite to replace it.");
        }
    }

    /// <summary>Writes a file so that a failure half way leaves the old one intact: first beside it, then renamed.</summary>
    /// <exception cref="LevelEditException">It cannot be written.</exception>
    public static void Write(string path, byte[] content)
    {
        var temporary = path + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(temporary, content);
            File.Move(temporary, path, true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            File.Delete(temporary);
            throw new LevelEditException("file_error", $"{path} cannot be written: {exception.Message}");
        }
    }
}
