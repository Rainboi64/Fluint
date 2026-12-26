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
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Threading;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Browser;

/// <summary>
///     The project that is open, in the memory of the page. It came as one file, a <c>.zip</c> with the folder of a project or a single <c>.level</c>, or from what the
///     browser keeps, or is new.
/// </summary>
internal sealed class Projects(LevelWorkspace workspace, ILevelDocuments documents, ILevelEditor editor, string folder)
{
    // A small file can claim to hold more than fits into the memory of a page.
    private const long Most = 512L * 1024 * 1024;

    // Of a file, between two looks at the clock.
    private const int Piece = 65536;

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

    /// <summary>The name of its folder, which is what the person calls it.</summary>
    public string Title => Path.GetFileName(workspace.ProjectFolder);

    /// <summary>Unpacks a file and opens its first level, or all that was open when it is what <see cref="Keeper" /> has kept.</summary>
    /// <param name="name">Of the file.</param>
    /// <param name="content">What is in it.</param>
    /// <param name="free">Makes the name of the project another one when there is one of that name.</param>
    /// <returns>What shows it. Until then, and when something goes wrong, everything stays as it was.</returns>
    /// <exception cref="LevelEditException">It is something else, or is damaged. The message is for the person.</exception>
    public Func<LevelDocument> Prepare(string name, byte[] content, Func<string, string>? free = null)
    {
        return Prepare(name, unpacked =>
        {
            var root = Path.Combine(unpacked, "project");
            var title = Path.GetFileNameWithoutExtension(name);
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
                var inside = Unpack(content, root, name == Keeper.Name);
                (title, root) = (inside == Path.GetFullPath(root) ? title : Path.GetFileName(inside), inside);
            }
            else
            {
                throw new LevelEditException("unknown_file", $"\"{name}\" is neither a level nor a project.", "Choose a .level file, or the folder of a project as a .zip file.");
            }

            title = name == Keeper.Name ? "project" : title;
            return Named(root, unpacked, free?.Invoke(title) ?? title);
        });
    }

    /// <summary>The same for one that the browser keeps, with the levels that were open.</summary>
    /// <param name="project">Its name and its files.</param>
    /// <param name="content">What is in all of them, one after the other.</param>
    public Func<LevelDocument> Prepare(StoredProject project, byte[] content)
    {
        return Prepare("", unpacked =>
        {
            var root = Directory.CreateDirectory(Path.Combine(unpacked, project.Name)).FullName;
            var at = 0;
            foreach (var file in project.Files)
            {
                Write(root, file, content.AsSpan(at, file.Length));
                at += file.Length;
            }

            return root;
        });
    }

    /// <summary>Writes a file as the store or another program has it, with its time.</summary>
    public static void Write(string root, StoredFile file, ReadOnlySpan<byte> content)
    {
        var path = Path.Combine(root, file.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        File.SetLastWriteTimeUtc(path, DateTime.UnixEpoch.AddMilliseconds(file.Changed));
    }

    /// <summary>The same for an empty project with an empty level.</summary>
    public Func<LevelDocument> PrepareNew(string title)
    {
        return Prepare("", unpacked => Directory.CreateDirectory(Path.Combine(unpacked, title)).FullName);
    }

    /// <summary>The same for files that somebody has already, such as a sample of a module.</summary>
    public Func<LevelDocument> Prepare(string title, IReadOnlyList<ProjectFile> files)
    {
        return Prepare(title, unpacked =>
        {
            var root = Directory.CreateDirectory(Path.Combine(unpacked, title)).FullName;
            foreach (var file in files)
            {
                var path = Path.GetFullPath(Path.Combine(root, file.Path));
                if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                {
                    throw new LevelEditException("outside", $"{file.Path} is not in the project.");
                }

                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, file.Content);
            }

            return root;
        });
    }

    /// <summary>Gives the project that is open another name.</summary>
    public void Rename(string title)
    {
        if (title != Title)
        {
            workspace.ProjectFolder = Named(workspace.ProjectFolder, _unpacked!, title);
        }
    }

    // A folder inside of the one that belongs to the project, which is deleted as a whole.
    private static string Named(string root, string unpacked, string title)
    {
        var named = Path.Combine(unpacked, title);
        if (Path.GetFullPath(root) != Path.GetFullPath(named))
        {
            var between = unpacked + "-name";
            Directory.Move(root, between); // What it is called now can be in the way.
            Delete(Path.Combine(unpacked, "project"));
            Directory.Move(between, named);
        }

        return named;
    }

    private Func<LevelDocument> Prepare(string name, Func<string, string> fill)
    {
        var unpacked = Path.Combine(folder, (++_count).ToString(CultureInfo.InvariantCulture));
        var before = workspace.ProjectFolder;
        try
        {
            Directory.CreateDirectory(unpacked);
            var root = fill(unpacked);
            string[] found = [.. Directory.EnumerateFiles(root, "*" + LevelFiles.Extension, SearchOption.AllDirectories).Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
                .Where(path => !path.StartsWith('.')).Order(StringComparer.OrdinalIgnoreCase)];
            var operations = Path.Combine(root, LevelOperations.FileName);
            if (found.Length == 0 && !File.Exists(operations) && name != "" && name != Keeper.Name)
            {
                throw new LevelEditException("no_level", $"There is no level in \"{name}\".", "The .zip file should have the folder of a project in it, with a .level file somewhere.");
            }

            workspace.ProjectFolder = root;
            var (levels, current) = Keeper.IsIn(root) ? Keeper.Restore(documents, root)
                : ([found.Length > 0 ? documents.Open(found[0]) : File.Exists(operations) ? LevelOperations.Build(documents, editor, File.ReadAllText(operations)) : documents.Create()], 0);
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
                throw new LevelEditException("damaged", $"\"{name}\" cannot be unpacked.", "Is it a whole .zip file?");
            }

            throw;
        }
    }

    /// <summary><see cref="Prepare(string, byte[], Func{string, string})" />, and shows it at once.</summary>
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

    /// <summary>
    ///     The project that is open as one archive, a piece at a time: the folder that it is on a computer, with the open levels as they are at this moment. What was
    ///     deleted is not in it.
    /// </summary>
    public Steps<byte[]> Pack()
    {
        var levels = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var document in workspace.Documents.Where(document => document.IsModified || document.Path == null))
        {
            var path = document.Path;
            for (var i = 1; path == null || (document.Path == null && levels.ContainsKey(path)); i++)
            {
                var wanted = LevelFiles.PathFor(document, i == 1 ? "untitled" : $"untitled-{i}");
                path = File.Exists(Path.Combine(workspace.ProjectFolder, wanted)) ? null : wanted;
            }

            levels[path] = documents.ToBytes(document);
        }

        return new Steps<byte[]>(Pieces(workspace.ProjectFolder, Title, levels));
    }

    private static IEnumerable<byte[]?> Pieces(string root, string title, Dictionary<string, byte[]> levels)
    {
        var pace = new Pace();
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            var files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
                .Where(path => !path.StartsWith(ProjectPaths.Trash + "/", StringComparison.Ordinal) && !path.StartsWith(Keeper.Folder + "/", StringComparison.Ordinal));
            foreach (var path in files.Union(levels.Keys, StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal))
            {
                var at = Path.Combine(root, path);
                if (!levels.TryGetValue(path, out var content))
                {
                    if (!File.Exists(at))
                    {
                        continue; // Deleted since.
                    }

                    content = File.ReadAllBytes(at);
                }

                var entry = archive.CreateEntry($"{title}/{path}", CompressionLevel.Fastest);
                entry.LastWriteTime = levels.ContainsKey(path) ? DateTimeOffset.UtcNow : File.GetLastWriteTimeUtc(at);
                using var to = entry.Open();
                for (var from = 0; from < content.Length; from += Piece)
                {
                    to.Write(content, from, Math.Min(Piece, content.Length - from));
                    if (pace.IsOver)
                    {
                        yield return null;
                        pace.Begin();
                    }
                }
            }
        }

        yield return stream.ToArray();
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
                    throw new LevelEditException("too_big", $"There is more than {Most / 1024 / 1024} MB in it, which is too much for a page.");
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
