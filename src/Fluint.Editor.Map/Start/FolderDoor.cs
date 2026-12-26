//
// FolderDoor.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;

namespace Fluint.Editor.Map.Start;

/// <summary>On a computer: a project is a folder. The levels that were open last, wherever they are, and copies of the samples in a folder beside the usual project.</summary>
/// <param name="workspace">What is open.</param>
/// <param name="files">Asks about what is not saved.</param>
/// <param name="documents">Reads and writes levels.</param>
/// <param name="editor">Builds samples.</param>
/// <param name="recent">Null when nothing can be remembered.</param>
/// <param name="samples">Of all modules.</param>
/// <param name="pictures">Reads their pictures.</param>
/// <param name="runner">Stops what runs before it goes.</param>
/// <param name="choose">Shows the dialog to open a level.</param>
/// <param name="texts">The language of the person.</param>
internal sealed class FolderDoor(LevelWorkspace workspace, MapFiles files, ILevelDocuments documents, ILevelEditor editor, RecentLevels? recent, InstancedView<IReadOnlyList<Sample>> samples,
    SmallPictures pictures, ILevelRunner? runner, Action choose, ILocalizationManager? texts) : IStartDoor
{
    /// <summary>In a copy of a sample: whatever was changed after this file was written, the person has changed.</summary>
    private const string Mark = ".sample";

    /// <summary>Folders with what Fluint makes from a project. Nothing in them is work of the person.</summary>
    private static readonly string[] Made = ["pictures", "exports"];

    private static readonly char[] Separators = [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar];

    private (IReadOnlyList<RecentLevel>? Of, IReadOnlyList<StartEntry> Entries) _last = (null, []);
    private (IReadOnlyList<Sample>? Of, IReadOnlyList<StartEntry> Entries) _samples = (null, []);

    /// <summary>Where the copies of the samples go. A person who reads it in a folder should see what it is.</summary>
    internal string Copies
    {
        get;
        set;
    } = Path.Combine(AppContext.BaseDirectory, "samples of mine");

    public IReadOnlyList<StartEntry> Last
    {
        get
        {
            var all = recent?.All ?? [];
            if (!ReferenceEquals(_last.Of, all))
            {
                _last = (all, Named(all));
            }

            return _last.Entries;
        }
    }

    public IReadOnlyList<StartEntry> Samples
    {
        get
        {
            if (!ReferenceEquals(_samples.Of, samples.Value))
            {
                _samples = (samples.Value, [.. samples.Value.Select(sample => new StartEntry($"sample.{sample.Id}", sample.Title, true) { Key = sample })]);
            }

            return _samples.Entries;
        }
    }

    public string? Problem => null;

    public TextureView? PictureOf(StartEntry entry)
    {
        return entry.Key switch
        {
            RecentLevel level => pictures.Of(entry.Id, () => recent!.PictureOf(level)),
            Sample sample => pictures.Of(entry.Id, sample.Picture),
            _ => null
        };
    }

    public void New()
    {
        if (workspace.Current is { Path: null, IsModified: false })
        {
            workspace.Start.Close();
            return;
        }

        files.New();
    }

    public void Choose()
    {
        choose();
    }

    public void Open(StartEntry entry)
    {
        switch (entry.Key)
        {
            case RecentLevel level:
                Open(level.Folder, level.Path);
                break;
            case Sample sample:
                OpenCopy(sample);
                break;
        }
    }

    public void Follow(bool isSeen)
    {
        if (recent == null)
        {
            return;
        }

        recent.IsNothing ??= folder => File.Exists(Path.Combine(folder, Mark)) && !IsChanged(folder);
        recent.Pictured ??= level => pictures.Forget($"last.{level.File}");
        recent.Follow(isSeen, DateTime.UtcNow);
    }

    // A copy of a sample is called like the sample. When two have one name, the folder says which is which, with as many folders above it as it takes.
    private static List<StartEntry> Named(IReadOnlyList<RecentLevel> levels)
    {
        var all = levels.Select(level => (Level: level, Title: File.Exists(Path.Combine(level.Folder, Mark)) ? NameOf(level.Folder) : Path.GetFileNameWithoutExtension(level.Path))).ToList();
        return [.. all.Select(one => new StartEntry($"last.{one.Level.File}", one.Title, false, one.Level.Opened) { Key = one.Level, Hint = one.Level.File, Where = WhereOf(one.Level, one.Title) })];

        string? WhereOf(RecentLevel level, string title)
        {
            var others = all.Where(other => other.Title == title && other.Level != level).Select(other => other.Level).ToList();
            if (others.Count == 0)
            {
                return null;
            }

            // Two levels in one project differ by their path in it.
            var mine = level.Folder.Split(Separators, StringSplitOptions.RemoveEmptyEntries);
            var theirs = others.Where(other => other.Folder != level.Folder).Select(other => other.Folder.Split(Separators, StringSplitOptions.RemoveEmptyEntries)).ToList();
            if (theirs.Count == 0)
            {
                return level.Path;
            }

            for (var up = 1; up <= mine.Length; up++)
            {
                if (theirs.All(other => other.Length < up || other[^up] != mine[^up]))
                {
                    return mine[^up];
                }
            }

            return level.Folder;
        }

        static string NameOf(string folder)
        {
            return Path.GetFileName(folder.TrimEnd(Separators));
        }
    }

    private void Open(string folder, string path)
    {
        if (workspace.ProjectFolder == folder && workspace.Documents.FirstOrDefault(document => document.Path == path) is { } open)
        {
            workspace.Current = open;
            workspace.Start.Close();
            return;
        }

        LevelDocument level;
        try
        {
            level = In(folder, () => documents.Open(path));
        }
        catch (LevelEditException)
        {
            recent?.Refresh(); // It may be gone since.
            throw;
        }

        // Somebody at the screen is asked about what is not saved. A program is told, and nothing is lost either way.
        if (CommandContext.Current is { Caller.IsAtScreen: false } && workspace.Documents.FirstOrDefault(document => document.IsModified) is { } unsaved)
        {
            throw new LevelEditException("not_saved", $"{MapFiles.NameOf(unsaved)} has changes that are not saved.", "Save it first with level-save, or ask the person.");
        }

        files.LeaveAll(() =>
        {
            foreach (var document in workspace.Documents)
            {
                runner?.Stop(document);
            }

            workspace.ProjectFolder = folder;
            workspace.Documents.Clear();
            workspace.Documents.Add(level);
            workspace.Current = level;
        });
    }

    // A copy that nobody has changed is as good as a new one, so looking at a sample again leaves nothing behind.
    private void OpenCopy(Sample sample)
    {
        var name = string.Concat(sample.Title.Select(letter => Path.GetInvalidFileNameChars().Contains(letter) ? '-' : letter)).Trim();
        for (var number = 1; ; number++)
        {
            var folder = Path.Combine(Copies, number == 1 ? name : $"{name} {number}");
            if (!Directory.Exists(folder))
            {
                Write(sample, name, folder);
            }
            else if (IsChanged(folder))
            {
                continue;
            }

            Open(folder, FirstLevel(folder) ?? throw new LevelEditException("no_level", texts.Text("start.no_level", "There is no level in {0}.", sample.Title)));
            return;
        }
    }

    // First under another name: half a copy must not be taken for a whole one.
    private void Write(Sample sample, string name, string folder)
    {
        var unfinished = folder + ".new";
        try
        {
            if (Directory.Exists(unfinished))
            {
                Directory.Delete(unfinished, true);
            }

            var root = Directory.CreateDirectory(unfinished).FullName;
            string? operations = null;
            foreach (var file in sample.Files())
            {
                if (file.Path == LevelOperations.FileName)
                {
                    operations = Encoding.UTF8.GetString(file.Content);
                    continue;
                }

                var path = Path.GetFullPath(Path.Combine(root, file.Path));
                if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                {
                    throw new LevelEditException("outside", $"{file.Path} is not in the project.");
                }

                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, file.Content);
            }

            if (operations != null)
            {
                In(root, () =>
                {
                    var level = LevelOperations.Build(documents, editor, operations);
                    documents.Save(level, LevelFiles.PathFor(name));
                    return level;
                });
            }

            File.WriteAllBytes(Path.Combine(root, Mark), []);
            Directory.Move(root, folder);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new LevelEditException("no_copy", texts.Text("start.no_copy", "The copy of {0} cannot be written.", sample.Title), exception.Message);
        }
    }

    private T In<T>(string folder, Func<T> act)
    {
        var before = workspace.ProjectFolder;
        workspace.ProjectFolder = folder;
        try
        {
            return act();
        }
        finally
        {
            workspace.ProjectFolder = before;
        }
    }

    private static string? FirstLevel(string folder)
    {
        return Directory.EnumerateFiles(folder, "*" + LevelFiles.Extension, SearchOption.AllDirectories).Select(path => Path.GetRelativePath(folder, path).Replace('\\', '/'))
            .Where(path => !path.StartsWith('.')).Order(StringComparer.OrdinalIgnoreCase).FirstOrDefault();
    }

    private static bool IsChanged(string folder)
    {
        var mark = new FileInfo(Path.Combine(folder, Mark));
        return !mark.Exists || new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories)
            .Any(file => file.LastWriteTimeUtc > mark.LastWriteTimeUtc && Path.GetRelativePath(folder, file.FullName).Split(Separators)[0] is var first
                && !first.StartsWith('.') && !Made.Contains(first));
    }
}
