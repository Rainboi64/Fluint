//
// FilesView.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Editor.Map.Panels;

/// <summary>What the Files panel shows, looked up on another thread. Nothing in it changes.</summary>
/// <param name="For">What it is the answer to.</param>
/// <param name="Folder">The folder that is shown. Another one than was asked for when that is gone.</param>
/// <param name="Folders">The tree.</param>
/// <param name="Files">What is in the folder, or what was found.</param>
/// <param name="HasMore">Whether more was found than is listed.</param>
/// <param name="InTrash">How many deletions are in the trash.</param>
/// <param name="Problem">Why there is nothing, or null.</param>
internal sealed record FilesView(FilesQuestion For, string Folder, IReadOnlyList<FolderRow> Folders, IReadOnlyList<FileEntry> Files,
    bool HasMore = false, int InTrash = 0, string? Problem = null);

/// <param name="Path">Empty for the project itself.</param>
/// <param name="Depth">How far below the project it is.</param>
/// <param name="IsExpanded">Null when there are no folders in it.</param>
internal sealed record FolderRow(string Path, int Depth, bool? IsExpanded);

/// <param name="Revision">Of the project.</param>
/// <param name="Folder">What to list.</param>
/// <param name="Search">Something in the names, anywhere in the project. Empty for what is in the folder.</param>
/// <param name="Kind">Only files of this kind, anywhere in the project. <see cref="FileKind.All" /> for what is in the folder.</param>
/// <param name="Expanded">The folders of the tree whose folders are shown. Never changed, so that it can be compared by reference.</param>
internal sealed record FilesQuestion(long Revision, string Folder, string Search, FileKind Kind, IReadOnlySet<string> Expanded)
{
    /// <summary>Whether the answer is not one folder, but comes from the whole project.</summary>
    public bool IsEverywhere => Search.Length > 0 || Kind != FileKind.All;
}

/// <summary>What a person looks for in a project, whatever folder it is in.</summary>
internal enum FileKind
{
    All,
    Levels,
    Flows,
    Prefabs,
    Materials
}

/// <summary>Keeps a <see cref="FilesView" /> up to date without a frame waiting for a disk. For the main thread.</summary>
internal sealed class FilesLookup(IVirtualFileSystem project) : IDisposable
{
    // More than anybody looks through.
    private const int MostFound = 2000;

    private readonly CancellationTokenSource _end = new();
    private Task<FilesView>? _look;

    public FilesView Current
    {
        get;
        private set;
    } = new(new FilesQuestion(-1, "", "", FileKind.All, new HashSet<string>()), "", [], []);

    /// <summary>Whether <see cref="Current" /> answers something older than what was asked last.</summary>
    public bool IsLooking => _look != null;

    /// <param name="folder">See <see cref="FilesQuestion" />.</param>
    /// <param name="search">See <see cref="FilesQuestion" />.</param>
    /// <param name="kind">See <see cref="FilesQuestion" />.</param>
    /// <param name="expanded">See <see cref="FilesQuestion" />.</param>
    /// <param name="wait">For an agent, which reads only once and has to get the truth.</param>
    /// <returns>Whether there is another answer than before.</returns>
    public bool Update(string folder, string search, FileKind kind, IReadOnlySet<string> expanded, bool wait)
    {
        var isNew = false;
        var question = new FilesQuestion(project.Revision, folder, search, kind, expanded);
        for (var i = 0; i < 2; i++)
        {
            if (_look != null && (wait || _look.IsCompleted))
            {
                (Current, _look, isNew) = (_look.GetAwaiter().GetResult(), null, true);
            }

            if (_look == null && !IsSame(Current.For, question))
            {
                _look = Task.Run(() => Look(question));
            }
        }

        if (wait && _look != null)
        {
            (Current, _look, isNew) = (_look.GetAwaiter().GetResult(), null, true);
        }

        return isNew;
    }

    public void Dispose()
    {
        // It runs code of this module, which can only be unloaded once it has ended.
        _end.Cancel();
        _look?.Wait();
        _end.Dispose();
    }

    private static bool IsSame(FilesQuestion one, FilesQuestion other)
    {
        return one.Revision == other.Revision && one.Folder == other.Folder && one.Search == other.Search && one.Kind == other.Kind && ReferenceEquals(one.Expanded, other.Expanded);
    }

    // Never throws: the answer may also be that it did not work.
    private FilesView Look(FilesQuestion question)
    {
        try
        {
            var folder = question.Folder;
            while (folder != "" && project.Find(folder) is not { IsFolder: true })
            {
                folder = FilePaths.FolderOf(folder);
            }

            var rows = new List<FolderRow>();
            var children = Folders("");
            rows.Add(new FolderRow("", 0, children.Count == 0 ? null : question.Expanded.Contains("")));
            Add(children, 1, question.Expanded.Contains(""));
            var isSearch = question.IsEverywhere;
            var files = isSearch ? Found("", question).Take(MostFound + 1).ToList() : project.List(folder);
            return new FilesView(question, folder, rows,
                [.. files.Take(isSearch ? MostFound : int.MaxValue).OrderBy(file => file.IsFolder ? 0 : 1)], isSearch && files.Count > MostFound, project.CountTrash());

            void Add(IReadOnlyList<FileEntry> folders, int depth, bool isShown)
            {
                foreach (var entry in isShown ? folders : [])
                {
                    var below = Folders(entry.Path);
                    var isExpanded = question.Expanded.Contains(entry.Path);
                    rows.Add(new FolderRow(entry.Path, depth, below.Count == 0 ? null : isExpanded));
                    Add(below, depth + 1, isExpanded);
                }
            }
        }
        catch (Exception exception)
        {
            return new FilesView(question, question.Folder, [], [], Problem: exception.Message);
        }
    }

    private IReadOnlyList<FileEntry> Folders(string folder)
    {
        return [.. project.List(folder).Where(entry => entry.IsFolder)];
    }

    private IEnumerable<FileEntry> Found(string folder, FilesQuestion question)
    {
        foreach (var entry in _end.IsCancellationRequested ? [] : project.List(folder))
        {
            if (entry.Name.Contains(question.Search, StringComparison.OrdinalIgnoreCase) && (question.Kind == FileKind.All || (!entry.IsFolder && FilePaths.KindOf(entry.Name) == question.Kind)))
            {
                yield return entry;
            }

            foreach (var below in entry.IsFolder ? Found(entry.Path, question) : [])
            {
                yield return below;
            }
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

    /// <summary>What a file is, or <see cref="FileKind.All" /> when it is something else.</summary>
    public static FileKind KindOf(string name)
    {
        return LevelFiles.IsLevel(name) || LevelFiles.IsOld(name) ? FileKind.Levels
            : LevelFiles.IsPrefab(name) ? FileKind.Prefabs
            : FlowFiles.IsFlow(name) ? FileKind.Flows
            : MaterialFiles.IsMaterial(name) ? FileKind.Materials : FileKind.All;
    }

    /// <summary>The ending with its dot, which a new name has to keep. None for a folder, and for a name that only begins with a dot.</summary>
    public static string EndingOf(FileEntry file)
    {
        return !file.IsFolder && file.Name.LastIndexOf('.') is > 0 and var dot ? file.Name[dot..] : "";
    }
}
