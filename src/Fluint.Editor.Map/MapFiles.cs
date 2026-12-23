//
// MapFiles.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Editor.Map;

/// <summary>Creating, opening, saving and exporting levels for the menu, without its windows.</summary>
/// <remarks>
///     What would lose work goes through <see cref="Leave" />: the action waits in <see cref="Question" /> until the person
///     has said what should happen to the changes.
/// </remarks>
public sealed class MapFiles(LevelWorkspace workspace, ILevelDocuments documents, IVirtualFileSystem? project, ILevelExport? export,
    Action<string, bool> say)
{
    // Asked for on every frame while a dialog is open, so they are only looked up again when the project has changed.
    private ((string Name, LevelDocument? Level, long Revision) For, bool Result) _exists;
    private (long Revision, IReadOnlyList<(string, string, DateTime)> Levels) _list = (-1, []);
    private Action? _next;

    /// <summary>The level with unsaved changes that is in the way of what was asked for, or null.</summary>
    public LevelDocument? Question
    {
        get;
        private set;
    }

    public string Folder => workspace.ProjectFolder;

    public static string NameOf(LevelDocument document)
    {
        return document.Path == null ? "Untitled" : Path.GetFileNameWithoutExtension(document.Path);
    }

    /// <summary>The levels of the project, newest first. Those of older versions have their ending in the name.</summary>
    public IReadOnlyList<(string Name, string Path, DateTime Changed)> List()
    {
        if (project != null && project.Revision is var revision && revision != _list.Revision)
        {
            _list = (revision, []); // Also when it fails, or the message would come again on every frame.
            Try(() => _list.Levels =
            [
                .. LevelFiles.In(project).OrderByDescending(file => file.Changed)
                    .Select(file => (LevelFiles.IsOld(file.Name) ? file.Name : Path.GetFileNameWithoutExtension(file.Name), file.Path, file.Changed.ToLocalTime()))
            ]);
        }

        return _list.Levels;
    }

    public void New()
    {
        Leave(workspace.Current, () => Replace(documents.Create()));
    }

    public void Open(string path)
    {
        if (workspace.Documents.FirstOrDefault(document => document.Path == path) is { } open)
        {
            workspace.Current = open;
            var hasChanged = false;
            if (!Try(() => hasChanged = documents.HasChangedOnDisk(open)) || !hasChanged)
            {
                return;
            }
        }

        // An open level whose file was changed by something else is read again, after the question about unsaved changes.
        Leave(workspace.Current, () => Try(() => Replace(documents.Open(path))));
    }

    /// <summary>Saves the current level to its file. False when it has none yet, so a name is needed.</summary>
    public bool Save()
    {
        return workspace.Current is not { } level || (level.Path != null && SaveTo(level, null));
    }

    /// <summary>
    ///     Whether saving under that name would replace something else: another level, or what another program wrote into the
    ///     file of this one.
    /// </summary>
    public bool Exists(string name)
    {
        if (project != null && (name, workspace.Current, project.Revision) is var asked && asked != _exists.For)
        {
            _exists = (asked, false);
            Try(() => _exists.Result = PathOf(name) is { } path && project.Find(path) != null
                                                                && (path != workspace.Current?.Path || documents.HasChangedOnDisk(workspace.Current)));
        }

        return _exists.Result;
    }

    /// <summary>Saves the current level under a name in the project folder, replacing what is there.</summary>
    public bool SaveAs(string name)
    {
        if (workspace.Current is not { } level || PathOf(name) is not { } path)
        {
            return false;
        }

        if (workspace.Documents.Any(other => other != level && other.Path == path))
        {
            say($"{name} is open as another level. Close that one first, or use another name.", true);
            return false;
        }

        return SaveTo(level, path, Exists(name));
    }

    public IReadOnlyList<LevelExportFormat> Formats => export?.GetFormats() ?? [];

    /// <summary>Writes the current level into the folder "exports" of the project.</summary>
    /// <returns>The main file, or null when it did not work.</returns>
    public string? Export(string name, string format)
    {
        string? main = null;
        Try(() =>
        {
            var result = export!.Export(workspace.Current!, format, new LevelExportOptions(name));
            foreach (var file in result.Files)
            {
                Project.Write($"exports/{file.Name}", file.Content);
            }

            main = $"exports/{result.Files[0].Name}";
            say($"Exported {main}{string.Concat(result.Warnings.Select(warning => ". " + warning.TrimEnd('.')))}", false);
        });
        return main;
    }

    /// <summary>Goes through every open level with unsaved changes, then does something, such as closing the window.</summary>
    public void LeaveAll(Action then)
    {
        var modified = workspace.Documents.FirstOrDefault(document => document.IsModified);
        if (modified == null)
        {
            Cancel();
            then();
            return;
        }

        workspace.Current = modified; // So that the person sees what they are asked about.
        Leave(modified, () =>
        {
            workspace.Documents.Remove(modified);
            workspace.Current = workspace.Documents.LastOrDefault();
            LeaveAll(then);
        });
    }

    /// <summary>The answer "save": false when it could not be saved, or needs a name first.</summary>
    public bool SaveAndGoOn()
    {
        return Save() && GoOn();
    }

    /// <summary>The answer "do not save", or the continuation after saving under a name.</summary>
    public bool GoOn()
    {
        var next = _next;
        Cancel();
        next?.Invoke();
        return true;
    }

    public void Cancel()
    {
        (Question, _next) = (null, null);
    }

    private void Leave(LevelDocument? document, Action then)
    {
        if (document is not { IsModified: true })
        {
            Cancel();
            then();
            return;
        }

        (Question, _next) = (document, then);
    }

    private void Replace(LevelDocument next)
    {
        if (workspace.Current is { } old)
        {
            workspace.Documents.Remove(old);
        }

        workspace.Documents.Add(next);
        workspace.Current = next;
    }

    private bool SaveTo(LevelDocument level, string? path, bool overwrite = false)
    {
        return Try(() =>
        {
            var before = level.Path;
            try
            {
                documents.Save(level, path, overwrite);
            }
            catch (LevelEditException exception) when (exception.Code == "changed_on_disk")
            {
                throw new LevelEditException(exception.Code, exception.Message,
                    "To replace the file, use Save as with the same name. To load what is in it now, open it again.");
            }

            say($"Saved {level.Path}{(before != null && LevelFiles.IsOld(before) ? $". The old file {before} stays as it was" : "")}", false);
        });
    }

    private IVirtualFileSystem Project => project
                                          ?? throw new LevelEditException("not_loaded", "No loaded module provides the files of the project, so nothing is written.");

    private static string? PathOf(string name)
    {
        return name.Trim().Length > 0 ? LevelFiles.PathFor(name) : null;
    }

    private bool Try(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (LevelEditException exception)
        {
            say(exception.Hint is { } hint ? $"{exception.Message} {hint}" : exception.Message, true);
            return false;
        }
    }
}
