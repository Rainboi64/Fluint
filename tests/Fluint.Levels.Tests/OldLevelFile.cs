//
// OldLevelFile.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Buffers.Binary;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Storage;

namespace Fluint.Levels.Tests;

/// <summary>Makes a <c>.fluint</c> file as older versions did. The program itself cannot any more.</summary>
internal static class OldLevelFile
{
    public static void Write(string path, LevelDocument document)
    {
        var rows = document.Everything().SelectMany(entity => document.Registry.GetComponents(entity))
            .Select(component => new LevelFileComponent(component.EntityId, component.TypeName, LevelJson.Serialize(component.Value)));
        Write(path, [.. document.Everything().Select(document.IdOf)], [.. rows]);
    }

    public static void Write(string path, IReadOnlyList<StableId> objects, IReadOnlyList<LevelFileComponent> components)
    {
        using var database = SqliteDatabase.Open(path, LevelFileStore.Schema);
        database.Write(connection =>
        {
            foreach (var id in objects)
            {
                Execute("INSERT INTO objects VALUES ($id)", ("$id", Bytes(id)));
            }

            foreach (var row in components)
            {
                Execute("INSERT INTO components VALUES ($id, $type, $json)", ("$id", Bytes(row.ObjectId)), ("$type", row.TypeName), ("$json", row.Json));
            }

            void Execute(string sql, params (string Name, object Value)[] parameters)
            {
                using var command = connection.CreateCommand();
                command.CommandText = sql;
                foreach (var (name, value) in parameters)
                {
                    command.Parameters.AddWithValue(name, value);
                }

                command.ExecuteNonQuery();
            }
        });
    }

    private static byte[] Bytes(StableId id)
    {
        var bytes = new byte[16];
        BinaryPrimitives.WriteUInt64BigEndian(bytes, id.Peer);
        BinaryPrimitives.WriteUInt64BigEndian(bytes.AsSpan(8), id.Sequence);
        return bytes;
    }
}
