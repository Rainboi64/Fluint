//
// LevelDocuments.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Levels.Editor;

/// <summary>Turns documents into lines of text and back.</summary>
/// <param name="project">Where the files are. Null when no loaded module provides it, as in some tests.</param>
/// <param name="prefabs">Reads the prefabs that levels use. Null when no loaded module does; copies are placeholders then.</param>
/// <param name="old">Reads files of older versions. Null when the program that hosts the modules cannot.</param>
public sealed class LevelDocuments(IVirtualFileSystem? project = null, IPrefabs? prefabs = null, ILevelFileStore? old = null) : ILevelDocuments
{
    public LevelDocument Create()
    {
        return new LevelDocument();
    }

    public LevelDocument Open(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var bytes = Project.Read(path);
        var document = LevelFiles.IsOld(path) ? LevelReader.ToDocument(path, ReadOld(path, bytes)) : LevelReader.Read(path, bytes);
        (document.Path, document.FileFingerprint) = (path, LevelReader.FingerprintOf(bytes));
        prefabs?.Update(document);
        return document;
    }

    public void Save(LevelDocument document, string? path = null, bool overwrite = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        document.Sharing?.RequireSave();
        path ??= LevelFiles.SavePathOf(document) ?? throw new LevelEditException("no_path", "The level has not been saved before.",
            "Give it a name such as \"house\".");
        CheckEnding(path);
        if (!overwrite && path == document.Path && HasChangedOnDisk(document))
        {
            throw new LevelEditException("changed_on_disk",
                $"\"{path}\" was changed or removed by something else since it was opened, for example by a Git checkout. Nothing was saved.",
                "Save it with overwrite to replace the file, save it under another name, or open it with reload, which loses your changes.");
        }

        if (LevelFiles.IsPrefab(path))
        {
            prefabs?.CheckCycle(document, path);
        }

        var bytes = Write(document, path, overwrite);
        document.Path = path;
        document.FileFingerprint = LevelReader.FingerprintOf(bytes);
        document.SavedRevision = document.Revision;
    }

    public void SaveCopy(LevelDocument document, string path, bool overwrite = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        document.Sharing?.RequireSave();
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        CheckEnding(path);
        if (path == document.Path)
        {
            throw new LevelEditException("same_file", $"\"{path}\" is the file that is open, so it cannot get a copy of itself.", "Use another name, or save it.");
        }

        if (LevelFiles.IsPrefab(path))
        {
            prefabs?.CheckUsable(document, path);
        }

        Write(document, path, overwrite);
    }

    public byte[] ToBytes(LevelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        document.Sharing?.RequireSave();
        return LevelText.Write(ContentOf(document), document.IsPrefab);
    }

    public LevelDocument FromBytes(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var isPrefab = LevelText.IsPrefab(content);
        var document = LevelReader.Read("the copied level", content, isPrefab);
        document.IsPrefab = isPrefab;
        prefabs?.Update(document);
        return document;
    }

    public ILevelDraft Draft(bool isPrefab)
    {
        return new LevelDraft(isPrefab);
    }

    private static void CheckEnding(string path)
    {
        if (!LevelFiles.IsLevel(path) && !LevelFiles.IsPrefab(path))
        {
            throw new LevelEditException("invalid_path", $"\"{path}\" does not end in {LevelFiles.Extension} or {LevelFiles.PrefabExtension}.", "Give a name such as \"house\".");
        }
    }

    private byte[] Write(LevelDocument document, string path, bool overwrite)
    {
        var bytes = LevelText.Write(ContentOf(document), LevelFiles.IsPrefab(path));
        if (!overwrite && path != document.Path && Project.Find(path) is { } there && !IsSamePrefab(there))
        {
            throw new LevelEditException("file_exists", $"\"{path}\" already exists.", "Use another name, or set overwrite to replace it.");
        }

        Project.Write(path, bytes);
        return bytes;

        // Undoing make_prefab leaves the file, so making it again finds one with the same content.
        bool IsSamePrefab(FileEntry entry)
        {
            return LevelFiles.IsPrefab(path) && !entry.IsFolder && Project.Read(path).AsSpan().SequenceEqual(bytes);
        }
    }

    // By the content and not by its time: going to another branch and back writes the same file again.
    public bool HasChangedOnDisk(LevelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return document.Path is { } path
               && (Project.Find(path) is not { IsFolder: false } || LevelReader.FingerprintOf(Project.Read(path)) != document.FileFingerprint);
    }

    private static LevelFile ContentOf(LevelDocument document)
    {
        var objects = document.Everything();
        var components = new List<LevelFileComponent>();
        foreach (var entity in objects)
        {
            components.AddRange(TextOf(document.Registry.GetComponents(entity)));
        }

        return new LevelFile(objects.Select(document.IdOf).ToList(), components);
    }

    internal static IEnumerable<LevelFileComponent> TextOf(IReadOnlyList<ComponentRecord> components)
    {
        return components.SelectMany(component => component.Value is UnknownComponents unknown
            ? unknown.Values.Select(pair => new LevelFileComponent(component.EntityId, pair.Key, pair.Value))
            : [new LevelFileComponent(component.EntityId, component.TypeName, LevelJson.Serialize(component.Value))]);
    }

    private LevelFile ReadOld(string path, byte[] bytes)
    {
        var store = old ?? throw new LevelEditException("no_storage", $"This program cannot read {LevelFiles.OldExtension} files.",
            "Its host has to register an ILevelFileStore.");
        try
        {
            return store.Read(bytes, Project.Find(path + "-wal") is { Size: > 0 } log ? Project.Read(log.Path) : null);
        }
        catch (LevelEditException exception)
        {
            // It does not know the name of the file.
            throw new LevelEditException(exception.Code, $"\"{path}\" cannot be opened. {exception.Message}", exception.Hint);
        }
    }

    private IVirtualFileSystem Project => project ?? throw new LevelEditException("not_loaded",
        "No loaded module provides the files of the project, so levels cannot be opened or saved.");
}
