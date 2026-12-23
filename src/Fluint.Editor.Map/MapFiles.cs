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

namespace Fluint.Editor.Map;

/// <summary>Creating, opening, saving and exporting levels for the menu, without its windows.</summary>
/// <remarks>
///     What would lose work goes through <see cref="Leave" />: the action waits in <see cref="Question" /> until the person
///     has said what should happen to the changes.
/// </remarks>
public sealed class MapFiles(LevelWorkspace workspace, ILevelDocuments documents, ILevelPaths? paths, ILevelExport? export,
    Action<string, bool> say)
{
    public const string Extension = ".fluint";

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

    /// <summary>The levels in the project folder, newest first.</summary>
    public IReadOnlyList<(string Name, string Path, DateTime Changed)> List()
    {
        try
        {
            return !Directory.Exists(Folder)
                ? []
                : new DirectoryInfo(Folder).EnumerateFiles("*" + Extension).OrderByDescending(file => file.LastWriteTime)
                    .Select(file => (Path.GetFileNameWithoutExtension(file.Name), file.FullName, file.LastWriteTime)).ToList();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            say($"The project folder cannot be read: {exception.Message}", true);
            return [];
        }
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
            return;
        }

        Leave(workspace.Current, () => Try(() => Replace(documents.Open(path))));
    }

    /// <summary>Saves the current level to its file. False when it has none yet, so a name is needed.</summary>
    public bool Save()
    {
        return workspace.Current is not { } level || (level.Path != null && SaveTo(level, null));
    }

    /// <summary>Whether a level of that name is there already and would be replaced.</summary>
    public bool Exists(string name)
    {
        return PathOf(name) is { } path && path != workspace.Current?.Path && File.Exists(path);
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

        return SaveTo(level, path);
    }

    public IReadOnlyList<LevelExportFormat> Formats => export?.GetFormats() ?? [];

    /// <summary>Writes the current level into the folder "exports" of the project.</summary>
    /// <returns>The main file, or null when it did not work.</returns>
    public string? Export(string name, string format)
    {
        string? main = null;
        Try(() =>
        {
            var folder = Path.Combine(Folder, "exports");
            var result = export!.Export(workspace.Current!, format, new LevelExportOptions(name));
            var files = result.Files.Select(file => (Path: Resolve(folder, file.Name), file.Content)).ToList();
            Directory.CreateDirectory(folder);
            foreach (var (path, content) in files)
            {
                File.WriteAllBytes(path, content);
            }

            main = files[0].Path;
            say($"Exported exports/{Path.GetFileName(main)}{(result.Warnings.Count > 0 ? ". " + result.Warnings[0] : "")}", false);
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

    private bool SaveTo(LevelDocument level, string? path)
    {
        return Try(() =>
        {
            Directory.CreateDirectory(Folder);
            documents.Save(level, path);
            say($"Saved {Path.GetFileName(level.Path)}", false);
        });
    }

    private string? PathOf(string name)
    {
        string? path = null;
        name = name.Trim();
        if (name.Length > 0)
        {
            Try(() => path = Resolve(Folder, name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) ? name : name + Extension));
        }

        return path;
    }

    private string Resolve(string folder, string name)
    {
        return paths?.Resolve(folder, name)
               ?? throw new LevelEditException("not_loaded", "No loaded module can check file names, so nothing is written.");
    }

    private bool Try(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception exception) when (exception is LevelEditException or IOException or UnauthorizedAccessException)
        {
            say(exception is LevelEditException { Hint: { } hint } ? $"{exception.Message} {hint}" : exception.Message, true);
            return false;
        }
    }
}
