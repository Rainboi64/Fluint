//
// KeptFiles.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Fluint.Layer.Storage;

namespace Fluint.Storage;

/// <summary>A folder in which every running program has a folder of its own, called by an id that is never used again.</summary>
/// <remarks>
///     <para>
///         In each there is a file that its program holds locked. The system lets go of it when the program ends, however that happens. So whoever can lock it knows that
///         the program is gone, and nobody has to compare process numbers, which are used again.
///     </para>
///     <para>Nothing is created before there is something to write.</para>
/// </remarks>
public sealed class KeptFiles(string folder) : IKeptFiles, IDisposable
{
    /// <summary>Beside the database.</summary>
    public const string FolderName = "kept";

    private const string Alive = "alive", Ending = ".kept", Unfinished = ".part", Thrown = ".thrown", Damaged = ".unreadable";

    private readonly Lock _gate = new();
    private readonly Dictionary<(string Program, string Name), KeptFile> _thrown = [];
    private (string Folder, FileStream Lock)? _mine;

    /// <summary>Where all of them are.</summary>
    public string Folder => folder;

    public IReadOnlyList<KeptFile> ThrownAway
    {
        get
        {
            lock (_gate)
            {
                return [.. _thrown.Values];
            }
        }
    }

    public IReadOnlyList<KeptFile> FindLeft()
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        lock (_gate)
        {
            var found = new List<KeptFile>();
            foreach (var program in Directory.GetDirectories(folder).Where(path => path != _mine?.Folder))
            {
                try
                {
                    found.AddRange(LeftIn(program));
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // It is in use, or nobody may look. Either way it is not for us.
                }
            }

            return found;
        }
    }

    public Stream Open(KeptFile file)
    {
        lock (_gate)
        {
            return new FileStream(_thrown.ContainsKey((file.Program, file.Name)) ? ThrownPathOf(file) : PathOf(file), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        }
    }

    public void Write(string name, Action<Stream> write)
    {
        var path = Path.Combine(Mine(), name);
        try
        {
            using (var stream = new FileStream(path + Unfinished, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
            {
                write(stream);
                stream.Flush(true); // Otherwise the new name could reach the disk before what is in the file.
            }

            File.Move(path + Unfinished, path + Ending, true);
        }
        catch
        {
            Delete(path + Unfinished); // It may be what has filled the disk.
            throw;
        }
    }

    public void Remove(string name)
    {
        lock (_gate)
        {
            if (_mine is { } mine)
            {
                Delete(Path.Combine(mine.Folder, name + Ending));
            }
        }
    }

    public bool TryTake(KeptFile file, string name)
    {
        return TryMove(PathOf(file), Path.Combine(Mine(), name + Ending));
    }

    public bool TryThrowAway(KeptFile file)
    {
        Mine();
        lock (_gate)
        {
            if (!TryMove(PathOf(file), ThrownPathOf(file)))
            {
                return false;
            }

            _thrown[(file.Program, file.Name)] = file;
            return true;
        }
    }

    public bool TryBringBack(KeptFile file)
    {
        lock (_gate)
        {
            if (!_thrown.ContainsKey((file.Program, file.Name)))
            {
                return false;
            }

            // The folder may be gone, because nothing was in it any more.
            Directory.CreateDirectory(Path.Combine(folder, file.Program));
            if (!TryMove(ThrownPathOf(file), PathOf(file)))
            {
                return false;
            }

            _thrown.Remove((file.Program, file.Name));
            return true;
        }
    }

    public string SetAside(KeptFile file)
    {
        var aside = Path.Combine(folder, $"{file.Program}-{file.Name}{Damaged}");
        TryMove(PathOf(file), aside);
        return aside;
    }

    /// <summary>What was thrown away is gone now. What is kept stays: whoever saved or closed a level has removed it already.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _thrown.Clear();
            if (_mine is { } mine)
            {
                _mine = null;
                Clean(mine.Folder);
                mine.Lock.Dispose();
                Forget(mine.Folder);
            }
        }
    }

    private List<KeptFile> LeftIn(string program)
    {
        var alive = Path.Combine(program, Alive);
        // Without a lock there is nothing that could be locked: a folder that was only just begun, or one to which something was brought back.
        // Several can look at the same time, but nobody together with the one who has it.
        using (var isGone = File.Exists(alive) ? new FileStream(alive, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete) : null)
        {
            var left = new DirectoryInfo(program).EnumerateFiles("*" + Ending)
                .Select(file => new KeptFile(Path.GetFileName(program), Path.GetFileNameWithoutExtension(file.Name), file.LastWriteTimeUtc, file.Length)).ToList();
            if (isGone != null)
            {
                Clean(program); // What it had thrown away, and what it was just writing.
            }

            if (left.Count > 0)
            {
                return left;
            }
        }

        Forget(program);
        return [];
    }

    private static void Clean(string program)
    {
        if (!Directory.Exists(program))
        {
            return; // Somebody has deleted it, by hand.
        }

        foreach (var file in Directory.EnumerateFiles(program).Where(file => Path.GetExtension(file) is Thrown or Unfinished).ToList())
        {
            Delete(file);
        }
    }

    // Only when nothing is in it but the lock.
    private static void Forget(string program)
    {
        try
        {
            if (Directory.EnumerateFileSystemEntries(program).All(path => Path.GetFileName(path) == Alive))
            {
                Delete(Path.Combine(program, Alive));
                Directory.Delete(program);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Somebody else is doing the same, or it cannot be written. An empty folder is no harm.
        }
    }

    /// <summary>The folder of this program, which has it from now on.</summary>
    private string Mine()
    {
        lock (_gate)
        {
            if (_mine is { } mine)
            {
                if (File.Exists(Path.Combine(mine.Folder, Alive)))
                {
                    return mine.Folder;
                }

                mine.Lock.Dispose(); // Somebody has deleted it, by hand.
                _mine = null;
            }

            for (var attempt = 1;; attempt++)
            {
                var own = Path.Combine(folder, Guid.NewGuid().ToString("N"));
                try
                {
                    Directory.CreateDirectory(own);
                    var alive = new FileStream(Path.Combine(own, Alive), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                    if (File.Exists(alive.Name))
                    {
                        _mine = (own, alive);
                        return own;
                    }

                    alive.Dispose(); // Another program has just cleaned up, and took it for an empty one.
                }
                catch (IOException) when (attempt < 4)
                {
                    // The same, a moment earlier.
                }
            }
        }
    }

    private string PathOf(KeptFile file)
    {
        return Path.Combine(folder, file.Program, file.Name + Ending);
    }

    private string ThrownPathOf(KeptFile file)
    {
        return Path.Combine(_mine?.Folder ?? folder, $"{file.Program}-{file.Name}{Thrown}");
    }

    private static bool TryMove(string from, string to)
    {
        try
        {
            File.Move(from, to, true);
            return true;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
    }

    private static void Delete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The next one who looks tries again.
        }
    }
}
