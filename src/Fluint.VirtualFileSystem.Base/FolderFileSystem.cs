//
// FolderFileSystem.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Text;
using System.Threading;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Levels;
using Fluint.Layer.Runtime;
using Fluint.Layer.Threading;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.VirtualFileSystem.Base;

/// <summary>A project that is a normal folder.</summary>
/// <remarks>
///     It does not protect against another program that swaps a folder for a link between the check and the write.
/// </remarks>
/// <param name="workspace">Knows the project folder.</param>
/// <param name="packet">Only to ask for the folder with the source of modules, which exists when Fluint was started with <c>--hotswap</c>.</param>
/// <param name="background">Looks for changes by other programs.</param>
public sealed class FolderFileSystem(LevelWorkspace workspace, ModulePacket packet, IBackground background) : IVirtualFileSystem, IDisposable
{
    // In milliseconds. Looking through a large project takes time, so the pause also grows with that.
    private const int Interval = 250;
    private const int PausePerLook = 20;

    private const string GitIgnore =
        """
        # Written once by Fluint. Change it as you like.
        /exports/
        /pictures/
        /.trash/
        .fluint-*.tmp

        """;

    // Git on Windows would otherwise write other line ends, and then every line of a level looks changed.
    private const string GitAttributes =
        """
        # Written once by Fluint. Change it as you like.
        *.level text eol=lf
        *.prefab text eol=lf
        *.material text eol=lf
        *.script text eol=lf

        """;

    private readonly Lock _gate = new();
    private volatile bool _isDisposed;
    private IBackgroundWork? _look;
    private long _nextLook;

    // A clock and not zero, so that a version of this module that replaces another one never repeats its numbers.
    private long _revision = DateTime.UtcNow.Ticks;

    // What the last look found, as one number. Null before the first, which always counts as a change: something may have
    // happened between the caller's first question and the end of that look.
    private long? _seen;

    // The project when somebody asked last.
    private string? _folder;

    public long Revision
    {
        get
        {
            // Another project has other files at once, and not only after the next look.
            var folder = workspace.ProjectFolder;
            if (Interlocked.Exchange(ref _folder, folder) is { } before && before != folder)
            {
                Interlocked.Increment(ref _revision);
            }

            LookForChanges();
            return Interlocked.Read(ref _revision);
        }
    }

    public IReadOnlyList<FileEntry> List(string folder)
    {
        return Guard(folder, "listed", () =>
        {
            var (path, found) = folder == "" ? (Root(), new DirectoryInfo(Root())) : Locate(folder);
            if (found is not DirectoryInfo { Exists: true } directory)
            {
                return (IReadOnlyList<FileEntry>)[];
            }

            var closed = Closed();
            return
            [
                .. directory.EnumerateFileSystemInfos()
                    .Where(info => ProjectPaths.IsReachable(info.Name) && info.LinkTarget == null && !closed.Any(other => IsIn(info.FullName, other)))
                    .Select(info => Describe(folder == "" ? NameOf(info) : $"{folder}/{NameOf(info)}", info))
                    .OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase).ThenBy(entry => entry.Name, StringComparer.Ordinal)
            ];
        });
    }

    public FileEntry? Find(string path)
    {
        return Guard(path, "found", () => Locate(path).Found is { } found ? Describe(path, found) : null);
    }

    public byte[] Read(string path)
    {
        return Guard(path, "read", () => Locate(path).Found switch
        {
            FileInfo file => File.ReadAllBytes(file.FullName),
            null => throw Missing(path),
            _ => throw new LevelEditException("not_a_file", $"\"{path}\" is a folder.")
        });
    }

    public void Write(string path, byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        Change(path, "written", () =>
        {
            var (full, found) = Locate(path, isNew: true);
            if (found is DirectoryInfo)
            {
                throw new LevelEditException("not_a_file", $"\"{path}\" is a folder.");
            }

            MakeFolder(Path.GetDirectoryName(full)!);

            // Beside the file, because only a move on the same disk happens in one step.
            var temporary = Path.Combine(Path.GetDirectoryName(full)!, $".fluint-{Guid.NewGuid():N}.tmp");
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
                {
                    stream.Write(content);
                    stream.Flush(true); // Or a power cut could leave the new name with nothing in it.
                }

                File.Move(temporary, full, true);
            }
            catch
            {
                File.Delete(temporary);
                throw;
            }

            return full;
        });
    }

    public void CreateFolder(string path)
    {
        Change(path, "made", () =>
        {
            var (full, found) = Locate(path, isNew: true);
            if (found is FileInfo)
            {
                throw Taken(path);
            }

            MakeFolder(full);
            return full;
        });
    }

    public void Move(string from, string to)
    {
        Change(from, "moved", () =>
        {
            var (source, found) = Locate(from, isWhole: true, mayBeInTrash: true);
            if (found == null)
            {
                throw Missing(from);
            }

            // Only other capitals: on most disks the new name is the old file, which must not count as being in the way.
            var name = ProjectPaths.Split(to)[^1];
            var isRespelled = from != to && string.Equals(from, to, StringComparison.OrdinalIgnoreCase)
                                         && from[..^found.Name.Length] == to[..^name.Length];
            string target;
            if (isRespelled)
            {
                ProjectPaths.CheckNew(name);
                target = Path.Combine(Path.GetDirectoryName(source)!, name);
                if (Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(source)!).Any(other => Path.GetFileName(other) == name))
                {
                    throw Taken(to);
                }
            }
            else
            {
                (target, var other) = Locate(to, isNew: true);
                if (other != null)
                {
                    throw Taken(to);
                }

                if (IsIn(target, source))
                {
                    throw new LevelEditException("invalid_path", $"\"{from}\" cannot be moved into itself.");
                }

                MakeFolder(Path.GetDirectoryName(target)!);
            }

            Move(found, target);
            if (ProjectPaths.IsHidden(from))
            {
                RemoveEmpty(Path.GetDirectoryName(source)!);
            }

            return target;
        });
    }

    public string Delete(string path)
    {
        return Change(path, "deleted", () =>
        {
            var found = Locate(path, isWhole: true).Found ?? throw Missing(path);
            var trash = Trash();
            trash.Create();
            CreateIfMissing(Path.Combine(trash.FullName, ".gitignore"), "*\n"); // For a project whose own .gitignore does not know the trash.

            // One folder for each time, with the path inside, so that nothing in the trash is ever replaced.
            var when = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);
            var name = when;
            for (var i = 2; Directory.Exists(Path.Combine(trash.FullName, name)); i++)
            {
                name = $"{when}_{i}";
            }

            var target = Path.Combine(trash.FullName, name, path);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            Move(found, target);
            return $"{ProjectPaths.Trash}/{name}/{path}";
        });
    }

    public int CountTrash()
    {
        return Guard(ProjectPaths.Trash, "counted", () => InTrash().Count);
    }

    public int EmptyTrash()
    {
        return Change(ProjectPaths.Trash, "emptied", () =>
        {
            var found = InTrash();
            foreach (var folder in found)
            {
                folder.Delete(true); // Links in it are removed, not followed.
            }

            return found.Count;
        });
    }

    public void Dispose()
    {
        // The look runs code of this module, which can only be unloaded once it has ended.
        _isDisposed = true;
        lock (_gate)
        {
            _look?.Wait(TimeSpan.MaxValue);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Finding files
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>The real place of a path, and what is there.</summary>
    /// <param name="path">A path in the project.</param>
    /// <param name="isNew">It is about to be made, so names that are not there yet have to be good ones.</param>
    /// <param name="isWhole">It is about to be moved with everything in it.</param>
    /// <param name="mayBeInTrash">See <see cref="ProjectPaths.Split" />.</param>
    private (string Full, FileSystemInfo? Found) Locate(string path, bool isNew = false, bool isWhole = false, bool mayBeInTrash = false)
    {
        var parts = ProjectPaths.Split(path, mayBeInTrash);
        if ((isNew || isWhole) && parts[0].Equals(ProjectPaths.Chats, StringComparison.OrdinalIgnoreCase)
                               && CommandContext.Current?.Caller.Kind == CommandCallerKind.Agent)
        {
            throw new LevelEditException("invalid_path", $"\"{path}\" belongs to the chats of the project. Agents can read them but not change them.");
        }

        var full = Root();
        FileSystemInfo? found = new DirectoryInfo(full);
        for (var i = 0; i < parts.Length; i++)
        {
            if (found is FileInfo && isNew)
            {
                throw new LevelEditException("not_a_folder", $"\"{string.Join('/', parts[..i])}\" is a file, not a folder.");
            }

            found = found is DirectoryInfo { Exists: true } folder ? Look(folder, parts, i) : null;
            if (found == null && isNew)
            {
                ProjectPaths.CheckNew(parts[i]);
            }

            if (found?.LinkTarget != null)
            {
                throw new LevelEditException("invalid_path", $"\"{string.Join('/', parts[..(i + 1)])}\" is a link. Links are not part of the project.");
            }

            full = found?.FullName ?? Path.Combine(full, parts[i]);
        }

        if (Closed().Any(closed => IsIn(full, closed) || (isWhole && IsIn(closed, full))))
        {
            throw new LevelEditException("invalid_path", $"\"{path}\" is where Fluint loads code from. That is not part of the project.");
        }

        return (full, found);
    }

    // By going through the names, because the disk itself accepts other capitals on Windows and macOS, and short names on
    // Windows. A project that relies on that would break on Linux.
    private static FileSystemInfo? Look(DirectoryInfo folder, string[] parts, int index)
    {
        FileSystemInfo? similar = null;
        foreach (var info in folder.EnumerateFileSystemInfos())
        {
            var name = NameOf(info);
            if (name == parts[index])
            {
                return info;
            }

            if (string.Equals(name, parts[index], StringComparison.OrdinalIgnoreCase))
            {
                similar = info;
            }
        }

        return similar == null
            ? null
            : throw new LevelEditException("other_capitals",
                $"\"{string.Join('/', parts[..(index + 1)])}\" is \"{string.Join('/', [.. parts[..index], NameOf(similar)])}\" in the project.",
                "Write it with the same capitals. Windows and macOS see one file there, and Linux would see two.");
    }

    // macOS can store é as e and an accent. To the person it is the same name.
    private static string NameOf(FileSystemInfo info)
    {
        return info.Name.Normalize();
    }

    private static FileEntry Describe(string path, FileSystemInfo info)
    {
        return new FileEntry(path, info is DirectoryInfo, info is FileInfo file ? file.Length : 0, info.LastWriteTimeUtc);
    }

    private string Root()
    {
        return WithoutLinks(Path.TrimEndingDirectorySeparator(workspace.ProjectFolder));
    }

    // What is written there would run as part of Fluint, now or at the next start. The usual project folder is inside the folder
    // of the program; then only the modules are closed.
    private List<string> Closed()
    {
        var program = WithoutLinks(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory));
        var root = Root();
        var closed = new List<string>
        {
            IsIn(root, program) && !IsIn(program, root) ? Path.Combine(program, InstanceManager.ModulesFolderName) : program
        };
        if (packet.IsRegistered(typeof(ModuleStore)))
        {
            closed.Add(packet.Resolve<ModuleStore>().SourceFolder);
        }

        return closed;
    }

    // Whether a path is a folder or something in it. Without regard to capitals, which at worst refuses too much.
    private static bool IsIn(string path, string folder)
    {
        return path.Equals(folder, StringComparison.OrdinalIgnoreCase)
               || path.StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    // The project folder itself may be behind a link (on macOS /var is one). From the top, because its end may not exist yet.
    private static string WithoutLinks(string path)
    {
        var current = Path.GetPathRoot(path)!;
        foreach (var part in path[current.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            if (new DirectoryInfo(current) is { LinkTarget: { } link } info)
            {
                current = WithoutLinks(Path.GetFullPath(info.ResolveLinkTarget(true)?.FullName ?? link, Path.GetDirectoryName(current)!));
            }
        }

        return current;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Changing files
    // ---------------------------------------------------------------------------------------------------------

    private T Change<T>(string path, string verb, Func<T> change)
    {
        lock (_gate)
        {
            var result = Guard(path, verb, change);
            Interlocked.Increment(ref _revision);
            return result;
        }
    }

    private void MakeFolder(string full)
    {
        // The first folder is the moment a project begins to look like one.
        var root = Root();
        if (IsIn(full, root) && full.Length > root.Length)
        {
            var first = Path.GetRelativePath(root, full).Split(Path.DirectorySeparatorChar)[0];
            if (!Directory.Exists(Path.Combine(root, first)))
            {
                Directory.CreateDirectory(root);
                CreateIfMissing(Path.Combine(root, ".gitignore"), GitIgnore);
                CreateIfMissing(Path.Combine(root, ".gitattributes"), GitAttributes);
            }
        }

        Directory.CreateDirectory(full);
    }

    private DirectoryInfo Trash()
    {
        var trash = new DirectoryInfo(Path.Combine(Root(), ProjectPaths.Trash));
        return trash.LinkTarget == null
            ? trash
            : throw new LevelEditException("invalid_path", $"The folder {ProjectPaths.Trash} of the project is a link, so Fluint does not use it.");
    }

    // What is left in the trash of something that came back, so that it is not counted any more.
    private void RemoveEmpty(string folder)
    {
        for (var trash = Trash().FullName; folder != trash && !Directory.EnumerateFileSystemEntries(folder).Any(); folder = Path.GetDirectoryName(folder)!)
        {
            Directory.Delete(folder);
        }
    }

    // One folder for each time something was deleted.
    private List<DirectoryInfo> InTrash()
    {
        return Trash() is { Exists: true } trash ? [.. trash.EnumerateDirectories()] : [];
    }

    private static void CreateIfMissing(string path, string text)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            stream.Write(Encoding.UTF8.GetBytes(text.ReplaceLineEndings("\n")));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // It is there already, or cannot be written. Neither is a reason to fail what was asked for.
        }
    }

    private static void Move(FileSystemInfo source, string target)
    {
        if (source is DirectoryInfo)
        {
            Directory.Move(source.FullName, target);
        }
        else
        {
            File.Move(source.FullName, target);
        }
    }

    private static LevelEditException Missing(string path)
    {
        return new LevelEditException("file_not_found", $"There is no \"{path}\" in the project.");
    }

    private static LevelEditException Taken(string path)
    {
        return new LevelEditException("file_exists", $"\"{path}\" already exists.", "Use another name, or delete that one first.");
    }

    private static T Guard<T>(string path, string verb, Func<T> work)
    {
        try
        {
            return work();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new LevelEditException("file_error", $"\"{path}\" cannot be {verb}: {exception.Message}");
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Changes by other programs
    // ---------------------------------------------------------------------------------------------------------

    // Somebody has to ask: without a caller nothing runs. The look itself is beside the picture, so that a frame never waits.
    private void LookForChanges()
    {
        if (Environment.TickCount64 < Interlocked.Read(ref _nextLook) || !_gate.TryEnter())
        {
            return;
        }

        try
        {
            if (_look is not { HasEnded: false } && !_isDisposed && Environment.TickCount64 >= Interlocked.Read(ref _nextLook))
            {
                _look = background.Start("Project", new Steps<object>(Look()).Next);
            }
        }
        finally
        {
            _gate.Exit();
        }
    }

    private IEnumerable<object?> Look()
    {
        // Only the time it works counts, and not that between two pieces.
        var (worked, began) = (0L, Environment.TickCount64);
        long? sum = 0;
        var pace = new Pace();
        using (var files = Files(Root()).GetEnumerator())
        {
            while (Next(files) is { } one)
            {
                sum += one;
                if (pace.IsOver)
                {
                    worked += Environment.TickCount64 - began;
                    yield return null;
                    began = Environment.TickCount64;
                    pace.Begin();
                }
            }
        }

        if (sum != null && sum != _seen)
        {
            _seen = sum;
            Interlocked.Increment(ref _revision);
        }

        worked += Environment.TickCount64 - began;
        Interlocked.Exchange(ref _nextLook, Environment.TickCount64 + Math.Max(Interval, worked * PausePerLook));
        yield return this;

        // Null at the end, and also when something was moved away meanwhile. Then the next look will see it.
        long? Next(IEnumerator<long> files)
        {
            try
            {
                return !_isDisposed && files.MoveNext() ? files.Current : null;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                sum = null;
                return null;
            }
        }
    }

    // A number for each file, from its name, size and time. They are added up, because the order in which a disk lists them means nothing.
    private static IEnumerable<long> Files(string root)
    {
        if (!Directory.Exists(root))
        {
            return [];
        }

        return new FileSystemEnumerable<long>(root,
            static (ref FileSystemEntry entry) => entry.IsDirectory
                ? HashCode.Combine(entry.ToFullPath())
                : HashCode.Combine(entry.ToFullPath(), entry.Length, entry.LastWriteTimeUtc),
            new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 })
        {
            ShouldIncludePredicate = IsPart,
            ShouldRecursePredicate = IsPart
        };

        static bool IsPart(ref FileSystemEntry entry)
        {
            return !entry.FileName.StartsWith(".") && (entry.Attributes & FileAttributes.ReparsePoint) == 0;
        }
    }
}
