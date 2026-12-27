//
// LevelReader.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text.Json;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;

namespace Fluint.Levels.Editor;

/// <summary>Makes a document from the content of a file. Levels and prefabs are the same here.</summary>
internal static class LevelReader
{
    /// <param name="path">For the messages.</param>
    /// <param name="bytes">The content of the file.</param>
    /// <param name="isPrefab">What it has to be, or null when the path says so.</param>
    /// <exception cref="LevelEditException">It is something else, or is damaged.</exception>
    public static LevelDocument Read(string path, byte[] bytes, bool? isPrefab = null)
    {
        var content = LevelText.Read(path, bytes, isPrefab ?? LevelFiles.IsPrefab(path), out var lines);
        return ToDocument(path, content, lines);
    }

    /// <param name="path">For the messages.</param>
    /// <param name="content">What was in the file.</param>
    /// <param name="lines">The line of every object. Null for files without lines.</param>
    public static LevelDocument ToDocument(string path, LevelFile content, IReadOnlyDictionary<StableId, int>? lines = null)
    {
        var document = new LevelDocument();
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

    public static string FingerprintOf(byte[] content)
    {
        return Convert.ToHexString(SHA256.HashData(content));
    }

    // Only the types of Fluint.Layer.Levels go into a document. A name that some module uses for a component of its
    // own is as unknown here as one from a newer version, and is kept as text.
    private static bool IsKnown(string typeName, out Type type)
    {
        return ComponentTypes.TryGetType(typeName, out type!) && type.Assembly == typeof(LevelDocument).Assembly
                                                             && type != typeof(UnknownComponents)
                                                             && !typeName.StartsWith(MaterialPartAttribute.Prefix, StringComparison.Ordinal);
    }
}
