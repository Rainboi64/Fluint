//
// FilesView.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;
using Fluint.Layer.Threading;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Editor.Map.Panels;

/// <summary>What the Files panel shows, looked up beside the picture. Nothing in it changes.</summary>
/// <param name="For">What it is the answer to.</param>
/// <param name="Folder">The folder that is shown. Another one than was asked for when that is gone.</param>
/// <param name="Files">What is in the folder, or what was found.</param>
/// <param name="HasMore">Whether more was found than is listed.</param>
/// <param name="InTrash">How many deletions are in the trash.</param>
/// <param name="Problem">Why there is nothing, or null.</param>
internal sealed record FilesView(FilesQuestion For, string Folder, IReadOnlyList<FileEntry> Files,
    bool HasMore = false, int InTrash = 0, string? Problem = null);

/// <param name="Revision">Of the project.</param>
/// <param name="Folder">What to list.</param>
/// <param name="Search">Something in the names, anywhere in the project. Empty for what is in the folder.</param>
/// <param name="Kind">Only files of this kind, anywhere in the project. <see cref="FileKind.Folders" /> for what is in the folder.</param>
internal sealed record FilesQuestion(long Revision, string Folder, string Search, FileKind Kind)
{
    /// <summary>Whether the answer is not one folder, but comes from the whole project.</summary>
    public bool IsEverywhere => Search.Length > 0 || Kind != FileKind.Folders;
}

/// <summary>What a person looks for in a project, whatever folder it is in.</summary>
internal enum FileKind
{
    /// <summary>Of all kinds that Fluint knows. A search finds every other file too.</summary>
    All,
    Levels,
    Scripts,
    Prefabs,
    Materials,

    /// <summary>Everything there is, one folder at a time.</summary>
    Folders
}

/// <summary>Keeps a <see cref="FilesView" /> up to date without a frame waiting for a disk. For the main thread.</summary>
internal sealed class FilesLookup(IVirtualFileSystem project, IBackground background) : IDisposable
{
    // More than anybody looks through.
    private const int MostFound = 2000;

    private readonly CancellationTokenSource _end = new();
    private (Steps<FilesView> Steps, IBackgroundWork Work)? _look;

    public FilesView Current
    {
        get;
        private set;
    } = new(new FilesQuestion(-1, "", "", FileKind.Folders), "", []);

    /// <summary>Whether <see cref="Current" /> answers something older than what was asked last.</summary>
    public bool IsLooking => _look != null;

    /// <param name="folder">See <see cref="FilesQuestion" />.</param>
    /// <param name="search">See <see cref="FilesQuestion" />.</param>
    /// <param name="kind">See <see cref="FilesQuestion" />.</param>
    /// <param name="wait">For an agent, which reads only once and has to get the truth.</param>
    /// <returns>Whether there is another answer than before.</returns>
    public bool Update(string folder, string search, FileKind kind, bool wait)
    {
        var isNew = false;
        var question = new FilesQuestion(project.Revision, folder, search, kind);
        for (var i = 0; i < 2; i++)
        {
            if (wait || _look is { Work.HasEnded: true })
            {
                isNew |= Take();
            }

            if (_look == null && Current.For != question)
            {
                var steps = new Steps<FilesView>(Look(question));
                _look = (steps, background.Start("Files", steps.Next));
            }
        }

        return (wait && Take()) || isNew;
    }

    // Waits for it when it is not there yet.
    private bool Take()
    {
        if (_look is not { } look)
        {
            return false;
        }

        look.Work.Wait(TimeSpan.MaxValue);
        (Current, _look) = (look.Steps.Result, null);
        return true;
    }

    public void Dispose()
    {
        // It runs code of this module, which can only be unloaded once it has ended.
        _end.Cancel();
        _look?.Work.Wait(TimeSpan.MaxValue);
        _end.Dispose();
    }

    // Never throws: the answer may also be that it did not work.
    private IEnumerable<FilesView?> Look(FilesQuestion question)
    {
        var isSearch = question.IsEverywhere;
        var (folder, files) = (question.Folder, new List<FileEntry>());
        var pace = new Pace();
        using var found = (isSearch ? Everything("", question) : InFolder()).GetEnumerator();
        while (files.Count <= MostFound || !isSearch)
        {
            var isMore = false;
            var problem = Trying(() => isMore = found.MoveNext());

            if (problem != null)
            {
                yield return new FilesView(question, question.Folder, [], Problem: problem);
                yield break;
            }

            if (!isMore)
            {
                break;
            }

            if (found.Current is { } file)
            {
                files.Add(file);
            }

            if (pace.IsOver)
            {
                yield return null;
                pace.Begin();
            }
        }

        var inTrash = 0;
        var trouble = Trying(() => inTrash = project.CountTrash());
        yield return trouble != null ? new FilesView(question, question.Folder, [], Problem: trouble) : new FilesView(question, folder,
            [.. files.Take(isSearch ? MostFound : int.MaxValue).OrderBy(file => file.IsFolder ? 0 : 1).ThenBy(file => isSearch ? FilePaths.KindOf(file.Name) ?? FileKind.Folders : 0)], isSearch && files.Count > MostFound, inTrash);

        // With "yield" there can be no "catch" around it.
        static string? Trying(Action action)
        {
            try
            {
                action();
                return null;
            }
            catch (Exception exception)
            {
                return exception.Message;
            }
        }

        IEnumerable<FileEntry> InFolder()
        {
            while (folder != "" && project.Find(folder) is not { IsFolder: true })
            {
                folder = FilePaths.FolderOf(folder);
            }

            return project.List(folder);
        }
    }

    // Null for what was looked at and is not wanted, so that looking through many files can pause.
    private IEnumerable<FileEntry?> Everything(string folder, FilesQuestion question)
    {
        foreach (var entry in _end.IsCancellationRequested ? [] : project.List(folder))
        {
            yield return entry.Name.Contains(question.Search, StringComparison.OrdinalIgnoreCase) && IsWanted(entry) ? entry : null;
            foreach (var below in entry.IsFolder ? Everything(entry.Path, question) : [])
            {
                yield return below;
            }
        }

        bool IsWanted(FileEntry entry)
        {
            return question.Kind switch
            {
                FileKind.Folders => true,
                FileKind.All => question.Search.Length > 0 || (!entry.IsFolder && FilePaths.KindOf(entry.Name) != null),
                _ => !entry.IsFolder && FilePaths.KindOf(entry.Name) == question.Kind
            };
        }
    }
}

/// <summary>Paths of the project as text.</summary>
internal static class FilePaths
{
    public static string FolderOf(string path)
    {
        return path.LastIndexOf('/') is >= 0 and var end ? path[..end] : "";
    }

    public static string NameOf(string path)
    {
        return path[(path.LastIndexOf('/') + 1)..];
    }

    public static string In(string folder, string name)
    {
        return folder == "" ? name : $"{folder}/{name}";
    }

    /// <summary>Whether a path is a folder or something in it. Everything is in the project itself.</summary>
    public static bool IsIn(string path, string folder)
    {
        return folder == "" || path == folder || path.StartsWith(folder + "/", StringComparison.Ordinal);
    }

    /// <summary>Where a path is after a file or folder was moved.</summary>
    public static string After(string path, string from, string to)
    {
        return from != "" && IsIn(path, from) ? to + path[from.Length..] : path;
    }

    /// <summary>What a file is, or null when it is something else.</summary>
    public static FileKind? KindOf(string name)
    {
        return LevelFiles.IsLevel(name) || LevelFiles.IsOld(name) ? FileKind.Levels
            : LevelFiles.IsPrefab(name) ? FileKind.Prefabs
            : ScriptFiles.IsScript(name) || OldFlowFiles.IsFlow(name) ? FileKind.Scripts
            : MaterialFiles.IsMaterial(name) ? FileKind.Materials : null;
    }

    /// <summary>The ending with its dot, which a new name has to keep. None for a folder, and for a name that only begins with a dot.</summary>
    public static string EndingOf(FileEntry file)
    {
        return !file.IsFolder && file.Name.LastIndexOf('.') is > 0 and var dot ? file.Name[dot..] : "";
    }
}
