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
using Fluint.Layer.Localization;
using Fluint.Layer.Threading;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Editor.Map;

/// <summary>Creating, opening, saving and exporting levels for the menu, without its windows.</summary>
/// <remarks>
///     What would lose work goes through <see cref="Leave" />: the action waits in <see cref="Question" /> until the person
///     has said what should happen to the changes.
/// </remarks>
public sealed class MapFiles(LevelWorkspace workspace, ILevelDocuments documents, IVirtualFileSystem? project, ILevelExport? export, IBackground background,
    Action<string, bool> say, ILocalizationManager? texts = null, IOutsideFiles? outside = null, IProjectShelf? shelf = null) : IDisposable
{
    private readonly List<(string Main, Steps<LevelExportResult> Files, IBackgroundWork Work)> _exports = [];

    // Asked for on every frame while a dialog is open, so they are only looked up again when the project has changed.
    private ((string? Path, LevelDocument? Level, long Revision) For, bool Result) _exists;
    private (long Revision, IReadOnlyList<(string, string, DateTime)> Levels) _list = (-1, []);
    private Action? _next;

    /// <summary>The level with unsaved changes that is in the way of what was asked for, or null.</summary>
    public LevelDocument? Question
    {
        get;
        private set;
    }

    public string Folder => workspace.ProjectFolder;

    /// <summary>Whether the map editor itself opens a file of this name.</summary>
    public static bool CanOpen(string name)
    {
        return LevelFiles.IsLevel(name) || LevelFiles.IsPrefab(name) || LevelFiles.IsOld(name);
    }

    public static string NameOf(LevelDocument document)
    {
        return document.Path == null ? "Untitled" : Path.GetFileNameWithoutExtension(document.Path);
    }

    /// <summary>The name with what it is, if it is not a level: "door (prefab)".</summary>
    public string TitleOf(LevelDocument document)
    {
        return document.IsPrefab ? Text("files.prefab", "{0} (prefab)", NameOf(document)) : NameOf(document);
    }

    /// <summary>The levels of the project, newest first, and then the prefabs. Levels of older versions have their ending in the name.</summary>
    public IReadOnlyList<(string Name, string Path, DateTime Changed)> List()
    {
        if (project != null && project.Revision is var revision && revision != _list.Revision)
        {
            _list = (revision, []); // Also when it fails, or the message would come again on every frame.
            Try(() => _list.Levels =
            [
                .. LevelFiles.In(project).OrderByDescending(file => file.Changed)
                    .Concat(LevelFiles.Everywhere(project).Where(file => LevelFiles.IsPrefab(file.Name)).OrderByDescending(file => file.Changed))
                    .Select(file => (LevelFiles.IsOld(file.Name) ? file.Name : Path.GetFileNameWithoutExtension(file.Name), file.Path, file.Changed.ToLocalTime()))
            ]);
        }

        return _list.Levels;
    }

    /// <summary>For files that are not in the project, or null where a person reaches the project itself.</summary>
    public IOutsideFiles? Outside => outside;

    /// <summary>The projects of the person, or null where each is a folder that they see themselves.</summary>
    public IProjectShelf? Shelf => shelf;

    /// <summary>Whether something would be lost if the program ended now. Where projects are kept as they are, that is only what is not kept yet.</summary>
    public bool HasUnsaved => shelf != null ? !shelf.IsKept : workspace.Documents.Any(document => document.IsModified);

    /// <summary>Opens what has arrived from outside. Asks about unsaved changes first, unless they are kept. Call it once per frame while nothing else is asked.</summary>
    public void FollowOutside()
    {
        if (outside?.TakeArrived() is not { } open)
        {
            return;
        }

        if (shelf?.IsKept == true)
        {
            open();
        }
        else
        {
            LeaveAll(open);
        }
    }

    /// <summary>Gives the person the current level as a file, as it is now. Whether it is saved in the project is another matter.</summary>
    public void Download()
    {
        Try(() =>
        {
            var level = workspace.Current!;
            var name = level.Path == null ? NameOf(level) + (level.IsPrefab ? LevelFiles.PrefabExtension : LevelFiles.Extension) : Path.GetFileName(LevelFiles.SavePathOf(level) ?? level.Path);
            outside!.Give(name, documents.ToBytes(level));
            say(Text("files.downloaded", "{0} is in your downloads.", name), false);
        });
    }

    public void New()
    {
        Leave(workspace.Current, () => Replace(documents.Create()));
    }

    /// <summary>Starts a prefab, beside the level that is open.</summary>
    public void NewPrefab()
    {
        var prefab = documents.Create();
        prefab.IsPrefab = true;
        OpenBeside(prefab);
    }

    /// <summary>Where the person was before they opened the prefab that is the current document now, or null.</summary>
    public LevelDocument? Previous => workspace.Current is not { IsPrefab: true } prefab ? null
        : workspace.Map.CameFrom.LastOrDefault(document => document != prefab && workspace.Documents.Contains(document))
          ?? workspace.Documents.LastOrDefault(document => !document.IsPrefab);

    /// <summary>Goes back there. The prefab stays open, with its undo steps.</summary>
    public void GoBack()
    {
        if (Previous is not { } previous)
        {
            return;
        }

        var prefab = workspace.Current!;
        var way = workspace.Map.CameFrom;
        if (way.LastIndexOf(previous) is >= 0 and var at)
        {
            way.RemoveRange(at, way.Count - at);
        }

        workspace.Current = previous;
        if (prefab.IsModified)
        {
            say(Text("files.prefab_not_saved", "{0} has changes that are not saved. Its copies change when it is.", NameOf(prefab)), false);
        }
    }

    /// <summary>
    ///     Opens a file. A level takes the place of the one that is open. A prefab opens beside it, because it is usually changed
    ///     for that level, and <see cref="GoBack" /> leads back.
    /// </summary>
    public void Open(string path)
    {
        if (workspace.Documents.FirstOrDefault(document => document.Path == path) is { } open)
        {
            if (open.IsPrefab)
            {
                Remember(open);
            }

            workspace.Current = open;
            var hasChanged = false;
            if (!Try(() => hasChanged = documents.HasChangedOnDisk(open)) || !hasChanged)
            {
                return;
            }
        }
        else if (LevelFiles.IsPrefab(path))
        {
            Try(() => OpenBeside(documents.Open(path)));
            return;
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
    /// <param name="name">What the person typed.</param>
    /// <param name="asPrefab">For <see cref="SaveAsPrefab" />.</param>
    public bool Exists(string name, bool asPrefab = false)
    {
        if (project != null && (PathOf(name, asPrefab), workspace.Current, project.Revision) is var asked && asked != _exists.For)
        {
            _exists = (asked, false);
            Try(() => _exists.Result = asked.Item1 is { } path && project.Find(path) != null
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

        return !IsOpenElsewhere(level, path, name) && SaveTo(level, path, Exists(name));
    }

    /// <summary>Saves what is in the current level as a prefab. The level stays open and as it is, with its own file and its unsaved changes.</summary>
    public bool SaveAsPrefab(string name)
    {
        return workspace.Current is { } level && PathOf(name, true) is { } path && !IsOpenElsewhere(level, path, name) && Try(() =>
        {
            documents.SaveCopy(level, path, Exists(name, true));
            say(Text("files.saved_as_prefab", "Saved {0}. {1} is still open and was not changed.", path, NameOf(level)), false);
        });
    }

    // A prefab that is free under this name: "door", "door-2" and so on.
    public string FreePrefabName(string wanted)
    {
        var name = wanted;
        for (var number = 2; Exists(name, true) && number < 1000; number++)
        {
            name = $"{wanted}-{number}";
        }

        return name;
    }

    private bool IsOpenElsewhere(LevelDocument level, string path, string name)
    {
        var isOpen = workspace.Documents.Any(other => other != level && other.Path == path);
        if (isOpen)
        {
            say($"{name} is open as another level. Close that one first, or use another name.", true);
        }

        return isOpen;
    }

    public IReadOnlyList<LevelExportFormat> Formats => export?.GetFormats() ?? [];

    /// <summary>Whether something is being exported.</summary>
    public bool IsExporting => _exports.Count > 0;

    /// <summary>Begins to write the current level, as it is now, into the folder "exports" of the project. <see cref="FollowExports" /> ends it.</summary>
    /// <returns>Whether it could begin.</returns>
    public bool Export(string name, string format)
    {
        return Try(() =>
        {
            var level = workspace.Current!;
            level.Sharing?.RequireSave();
            _ = Project;
            var files = export!.Begin(level.CopyToRead(), format, new LevelExportOptions(name));
            _exports.Add(($"exports/{name}.{format}", files, background.Start("Export", files.Next)));
            say(Text("files.exporting", "Exporting {0} ...", _exports[^1].Main), false);
        });
    }

    /// <summary>Writes what has been exported. Call it once per frame.</summary>
    /// <param name="wait">Waits for all of it.</param>
    public void FollowExports(bool wait = false)
    {
        for (var i = 0; i < _exports.Count;)
        {
            var (_, files, work) = _exports[i];
            if (!wait && !work.HasEnded)
            {
                i++;
                continue;
            }

            _exports.RemoveAt(i);
            Try(() =>
            {
                work.Wait(TimeSpan.MaxValue); // Says what went wrong, if something did.
                foreach (var file in files.Result.Files)
                {
                    Project.Write($"exports/{file.Name}", file.Content);
                    outside?.Give(Path.GetFileName(file.Name), file.Content);
                }

                say(Text("files.exported", "Exported {0}", $"exports/{files.Result.Files[0].Name}")
                    + string.Concat(files.Result.Warnings.Select(warning => ". " + warning.TrimEnd('.'))), false);
            });
        }
    }

    /// <summary>What was begun is still written.</summary>
    public void Dispose()
    {
        FollowExports(true);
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

    private void OpenBeside(LevelDocument prefab)
    {
        // The empty level that the editor starts with is only in the way.
        if (workspace.Current is { Path: null, IsModified: false } empty)
        {
            workspace.Documents.Remove(empty);
        }
        else
        {
            Remember(prefab);
        }

        workspace.Documents.Add(prefab);
        workspace.Current = prefab;
    }

    // Each only once, so that the way back is never a circle.
    private void Remember(LevelDocument next)
    {
        var way = workspace.Map.CameFrom;
        way.RemoveAll(document => document == next || document == workspace.Current || !workspace.Documents.Contains(document));
        if (workspace.Current is { } current && current != next)
        {
            way.Add(current);
        }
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

    private string? PathOf(string name, bool asPrefab = false)
    {
        return name.Trim().Length == 0 ? null : asPrefab ? LevelFiles.PrefabPathFor(name)
            : workspace.Current is { } level ? LevelFiles.PathFor(level, name) : LevelFiles.PathFor(name);
    }

    private string Text(string name, string english, params ReadOnlySpan<object> values)
    {
        return texts.Text(name, english, values);
    }

    /// <summary>The person sees what goes wrong.</summary>
    internal bool Try(Action action)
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
