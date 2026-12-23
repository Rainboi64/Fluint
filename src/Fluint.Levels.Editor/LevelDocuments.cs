//
// LevelDocuments.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Levels.Editor;

/// <summary>Turns documents into lines of text and back.</summary>
/// <param name="project">Where the files are. Null when no loaded module provides it, as in some tests.</param>
/// <param name="old">Reads files of older versions. Null when the program that hosts the modules cannot.</param>
public sealed class LevelDocuments(IVirtualFileSystem? project = null, ILevelFileStore? old = null) : ILevelDocuments
{
    public LevelDocument Create()
    {
        return new LevelDocument();
    }

    public LevelDocument Open(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var bytes = Project.Read(path);
        IReadOnlyDictionary<StableId, int>? lines = null;
        var content = LevelFiles.IsOld(path) ? ReadOld(path, bytes) : LevelText.Read(path, bytes, out lines);

        var document = new LevelDocument { Path = path, FileFingerprint = FingerprintOf(bytes) };
        var registry = document.Registry;
        foreach (var id in content.Objects)
        {
            registry.Create(id);
        }

        foreach (var row in content.Components)
        {
            if (!registry.TryGetEntity(row.ObjectId, out var entity))
            {
                throw Damaged(row, $"it has a {row.TypeName} for {row.ObjectId}, which is not in the file");
            }

            try
            {
                if (IsKnown(row.TypeName, out var type))
                {
                    registry.Apply(Change.ComponentAdded(row.ObjectId, row.TypeName, LevelJson.Deserialize(row.Json, type)));
                    continue;
                }

                var others = registry.TryGet<UnknownComponents>(entity, out var unknown) ? unknown.Values : PropertyMap.Empty;
                registry.Set(entity, new UnknownComponents(others.With(row.TypeName, row.Json)));
            }
            // The last two come from numbers where something else is, or the other way round.
            catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException)
            {
                throw Damaged(row, $"the {row.TypeName} of {row.ObjectId} cannot be read. {LevelText.ReasonOf(exception)}");
            }
        }

        document.SavedRevision = document.Revision;
        return document;

        LevelEditException Damaged(LevelFileComponent row, string reason)
        {
            return lines == null
                ? new LevelEditException("damaged_file", $"\"{path}\" is damaged: {reason}.")
                : LevelText.Damaged(path, lines[row.ObjectId], reason);
        }
    }

    public void Save(LevelDocument document, string? path = null, bool overwrite = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        path ??= LevelFiles.SavePathOf(document) ?? throw new LevelEditException("no_path", "The level has not been saved before.",
            "Give it a name such as \"house\".");
        if (!LevelFiles.IsLevel(path))
        {
            throw new LevelEditException("invalid_path", $"\"{path}\" does not end in {LevelFiles.Extension}.", "Give a name such as \"house\".");
        }

        if (!overwrite && path == document.Path && HasChangedOnDisk(document))
        {
            throw new LevelEditException("changed_on_disk",
                $"\"{path}\" was changed or removed by something else since it was opened, for example by a Git checkout. Nothing was saved.",
                "Save it with overwrite to replace the file, save it under another name, or open it with reload, which loses your changes.");
        }

        if (!overwrite && path != document.Path && Project.Find(path) != null)
        {
            throw new LevelEditException("file_exists", $"\"{path}\" already exists.", "Use another name, or set overwrite to replace it.");
        }

        var bytes = LevelText.Write(ContentOf(document));
        Project.Write(path, bytes);
        document.Path = path;
        document.FileFingerprint = FingerprintOf(bytes);
        document.SavedRevision = document.Revision;
    }

    // By the content and not by its time: going to another branch and back writes the same file again.
    public bool HasChangedOnDisk(LevelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return document.Path is { } path
               && (Project.Find(path) is not { IsFolder: false } || FingerprintOf(Project.Read(path)) != document.FileFingerprint);
    }

    private static LevelFile ContentOf(LevelDocument document)
    {
        var objects = document.Everything();
        var components = new List<LevelFileComponent>();
        foreach (var entity in objects)
        {
            foreach (var component in document.Registry.GetComponents(entity))
            {
                if (component.Value is UnknownComponents unknown)
                {
                    components.AddRange(unknown.Values
                        .Select(pair => new LevelFileComponent(component.EntityId, pair.Key, pair.Value)));
                }
                else
                {
                    components.Add(new LevelFileComponent(component.EntityId, component.TypeName,
                        LevelJson.Serialize(component.Value)));
                }
            }
        }

        return new LevelFile(objects.Select(document.IdOf).ToList(), components);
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

    // Only the types of Fluint.Layer.Levels go into a document. A name that some module uses for a component of its
    // own is as unknown here as one from a newer version, and is kept as text.
    private static bool IsKnown(string typeName, out Type type)
    {
        return ComponentTypes.TryGetType(typeName, out type!) && type.Assembly == typeof(LevelDocument).Assembly
                                                             && type != typeof(UnknownComponents);
    }

    private IVirtualFileSystem Project => project ?? throw new LevelEditException("not_loaded",
        "No loaded module provides the files of the project, so levels cannot be opened or saved.");

    private static string FingerprintOf(byte[] content)
    {
        return Convert.ToHexString(SHA256.HashData(content));
    }
}
