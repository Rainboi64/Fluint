//
// LevelDocuments.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;

namespace Fluint.Levels.Editor;

/// <summary>Turns documents into text rows and back. The host's <see cref="ILevelFileStore" /> puts them in a file.</summary>
/// <param name="files">Null when the program that hosts the modules cannot store files, as in some tests.</param>
public sealed class LevelDocuments(ILevelFileStore? files = null) : ILevelDocuments
{
    public LevelDocument Create()
    {
        return new LevelDocument();
    }

    public LevelDocument Open(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var content = Files().Read(path);
        var document = new LevelDocument { Path = Path.GetFullPath(path) };
        var registry = document.Registry;
        foreach (var id in content.Objects)
        {
            registry.Create(id);
        }

        foreach (var row in content.Components)
        {
            if (!registry.TryGetEntity(row.ObjectId, out var entity))
            {
                throw Damaged(path, $"it has a {row.TypeName} for {row.ObjectId}, which is not in the file");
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
            catch (JsonException exception)
            {
                throw Damaged(path, $"the {row.TypeName} of {row.ObjectId} cannot be read: {exception.Message}");
            }
        }

        document.SavedRevision = document.Revision;
        return document;
    }

    public void Save(LevelDocument document, string? path = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        path ??= document.Path ?? throw new LevelEditException("no_path", "The level has not been saved before.",
            "Give a file name such as \"level.fluint\".");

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

        Files().Write(path, new LevelFile(objects.Select(document.IdOf).ToList(), components,
            new Dictionary<string, string>
            {
                ["unit"] = "metre", ["axes"] = "right-handed, x east, y up, z south", ["written_by"] = "Fluint"
            }));

        document.Path = Path.GetFullPath(path);
        document.SavedRevision = document.Revision;
    }

    // Only the types of Fluint.Layer.Levels go into a document. A name that some module uses for a component of its
    // own is as unknown here as one from a newer version, and is kept as text.
    private static bool IsKnown(string typeName, out Type type)
    {
        return ComponentTypes.TryGetType(typeName, out type!) && type.Assembly == typeof(LevelDocument).Assembly
                                                             && type != typeof(UnknownComponents);
    }

    private ILevelFileStore Files()
    {
        return files ?? throw new LevelEditException("no_storage", "This program cannot read or write project files.",
            "Its host has to register an ILevelFileStore.");
    }

    private static LevelEditException Damaged(string path, string reason)
    {
        return new LevelEditException("damaged_file", $"\"{path}\" is damaged: {reason}.");
    }
}
