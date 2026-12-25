//
// Projects.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Fluint.Layer.Levels;

namespace Fluint.Browser;

/// <summary>
///     Projects that came as one file: a <c>.zip</c> with the folder of a project, or a single <c>.level</c>. They are unpacked into the memory of the page, and are gone
///     when it is closed.
/// </summary>
internal sealed class Projects(LevelWorkspace workspace, ILevelDocuments documents, ILevelEditor editor, string folder)
{
    // A small file can claim to hold more than fits into the memory of a page.
    private const long Most = 512L * 1024 * 1024;

    /// <summary>What the samples are: operations of the level editor that build a level.</summary>
    private const string Operations = "operations.json";

    private int _count;

    // Where the project that is open was unpacked.
    private string? _unpacked;

    /// <summary>The levels of the project that is open.</summary>
    public IReadOnlyList<string> Levels
    {
        get;
        private set;
    } = [];

    /// <summary>Whether there is one at all.</summary>
    public bool IsOpen => _unpacked != null;

    /// <summary>Unpacks it and opens its first level, or all that was open when it is what <see cref="Keeper" /> has kept.</summary>
    /// <returns>What shows it. Until then, and when something goes wrong, everything stays as it was.</returns>
    /// <exception cref="LevelEditException">It is something else, or is damaged. The message is for the person.</exception>
    public Func<LevelDocument> Prepare(string name, byte[] content)
    {
        var unpacked = Path.Combine(folder, (++_count).ToString(CultureInfo.InvariantCulture));
        var root = unpacked;
        var before = workspace.ProjectFolder;
        try
        {
            if (LevelFiles.IsLevel(name))
            {
                var folderOfIt = Directory.CreateDirectory(Path.Combine(root, LevelFiles.Folder));
                File.WriteAllBytes(Path.Combine(folderOfIt.FullName, Path.GetFileName(name)), content);
            }
            else if (LevelFiles.IsOld(name))
            {
                throw new LevelEditException("old_file", "A level of an older version is a database, and a page cannot read those.", "Open it in Fluint on a computer and save it. That makes a .level file.");
            }
            else if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                root = Unpack(content, root, name == Keeper.Name);
            }
            else
            {
                throw new LevelEditException("unknown_file", $"\"{name}\" is neither a level nor a project.", "Choose a .level file, or the folder of a project as a .zip file.");
            }

            string[] found = [.. Directory.EnumerateFiles(root, "*" + LevelFiles.Extension, SearchOption.AllDirectories).Select(path => Path.GetRelativePath(root, path).Replace('\\', '/')).Order(StringComparer.OrdinalIgnoreCase)];
            var operations = Path.Combine(root, Operations);
            if (found.Length == 0 && !File.Exists(operations) && name != Keeper.Name)
            {
                throw new LevelEditException("no_level", $"There is no level in \"{name}\".", "The .zip file should have the folder of a project in it, with a .level file somewhere.");
            }

            workspace.ProjectFolder = root;
            var (levels, current) = name == Keeper.Name ? Keeper.Restore(documents, root)
                : ([found.Length == 0 ? Build(File.ReadAllText(operations)) : documents.Open(found[0])], 0);
            workspace.ProjectFolder = before;
            return () =>
            {
                workspace.ProjectFolder = root;
                Levels = found;
                Show(levels, current);
                Delete(_unpacked); // Nobody can go back to it.
                _unpacked = unpacked;
                return levels[current];
            };
        }
        catch (Exception exception)
        {
            workspace.ProjectFolder = before;
            Delete(unpacked);
            if (exception is InvalidDataException)
            {
                throw new LevelEditException("damaged", $"\"{name}\" cannot be unpacked. {exception.Message}", "Is it a whole .zip file?");
            }

            throw;
        }
    }

    /// <summary><see cref="Prepare" />, and shows it at once.</summary>
    public LevelDocument Open(string name, byte[] content)
    {
        return Prepare(name, content)();
    }

    /// <summary>Opens another level of the same project.</summary>
    public LevelDocument Open(string level)
    {
        var opened = documents.Open(level);
        Show([opened], 0);
        return opened;
    }

    private static void Delete(string? path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, true);
        }
    }

    private void Show(IReadOnlyList<LevelDocument> levels, int current)
    {
        workspace.Documents.Clear();
        workspace.Documents.AddRange(levels);
        workspace.Current = levels[current];
    }

    private LevelDocument Build(string operations)
    {
        var level = documents.Create();
        var session = level.OpenSession("page");
        session.Grid = session.Grid with { Snap = false }; // The numbers are meant as they are.
        var made = editor.ExecuteJson(session, operations);
        level.CloseSession(session); // Or the person would see somebody else in their level.
        level.SavedRevision = level.Revision; // Nobody has done anything yet that could be lost.
        return made.Ok ? level : throw new LevelEditException("operations", $"{made.Error?.Message} {made.Error?.Hint}");
    }

    private static string Unpack(byte[] content, string root, bool isExact)
    {
        using var archive = new ZipArchive(new MemoryStream(content), ZipArchiveMode.Read);
        var inside = Path.GetFullPath(root) + Path.DirectorySeparatorChar;
        var left = Most;
        foreach (var entry in archive.Entries)
        {
            var path = Path.GetFullPath(entry.FullName.Replace('\\', '/'), inside);
            // What macOS adds is not part of the project, and neither is anything outside of its folder.
            if (entry.Name.Length == 0 || entry.FullName.StartsWith("__MACOSX/", StringComparison.Ordinal) || !path.StartsWith(inside, StringComparison.Ordinal))
            {
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var from = entry.Open();
            using var to = File.Create(path);
            var buffer = new byte[81920];
            for (int read; (read = from.Read(buffer)) > 0;)
            {
                left -= read;
                if (left < 0)
                {
                    throw new InvalidDataException($"There is more than {Most / 1024 / 1024} MB in it, which is too much for a page.");
                }

                to.Write(buffer.AsSpan(0, read));
            }
        }

        // Whoever packs a folder has the folder itself in the archive.
        var at = Directory.CreateDirectory(root).FullName;
        while (!isExact && Directory.GetFiles(at).All(file => Path.GetFileName(file).StartsWith('.')) && Directory.GetDirectories(at) is [var only] && Path.GetFileName(only) != LevelFiles.Folder)
        {
            at = only;
        }

        return at;
    }
}
