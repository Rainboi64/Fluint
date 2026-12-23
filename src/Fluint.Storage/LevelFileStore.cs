//
// LevelFileStore.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Microsoft.Data.Sqlite;

namespace Fluint.Storage;

/// <summary>
///     Project files (<c>.fluint</c>): one SQLite database per level, with its own schema and application id. See
///     <see cref="ILevelFileStore" /> for why the host has this and not a module.
/// </summary>
/// <remarks>
///     Unlike the application database a project file is not kept open: it is opened, read or written, and closed
///     again. Between saves it is one complete file that can be copied, mailed or committed.
/// </remarks>
public sealed class LevelFileStore : ILevelFileStore
{
    /// <summary>"FLPR" in ASCII (FLuint PRoject), stored in the file header.</summary>
    public const int ApplicationId = 0x464C5052;

    /// <summary>To change it, add a migration at the end; never edit one that has shipped.</summary>
    /// <remarks>
    ///     Objects are rows and components are rows with their stable name and their value as JSON. That way a new
    ///     component needs no new table, one that this version does not know can still be kept, and the file can be
    ///     read with any SQLite tool.
    /// </remarks>
    public static DatabaseSchema Schema
    {
        get;
    } = new(ApplicationId,
    [
        Migration.FromSql(1, "objects, components and metadata",
            """
            CREATE TABLE metadata (
                name  TEXT NOT NULL PRIMARY KEY,
                value TEXT NOT NULL
            ) STRICT, WITHOUT ROWID;

            -- The id is the 16 bytes of the object's stable id: 8 for the peer that created it and 8 for that
            -- peer's counter, both big-endian, so that sorting by it is sorting by age.
            CREATE TABLE objects (
                id BLOB NOT NULL PRIMARY KEY CHECK (length(id) = 16)
            ) STRICT, WITHOUT ROWID;

            CREATE TABLE components (
                object_id BLOB NOT NULL REFERENCES objects (id) ON DELETE CASCADE,
                type      TEXT NOT NULL,
                value     TEXT NOT NULL,
                PRIMARY KEY (object_id, type)
            ) STRICT;
            """)
    ]);

    /// <summary>
    ///     Gives a host's modules what editing levels needs: this store and the <see cref="LevelWorkspace" />.
    /// </summary>
    /// <param name="services">The container that is being filled.</param>
    /// <param name="commandLine">
    ///     <c>--project &lt;folder&gt;</c> chooses the only folder that commands may write to. Without it that is
    ///     <c>projects</c> next to the program.
    /// </param>
    public static void RegisterWith(ModuleCollection services, IReadOnlyList<string> commandLine)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(commandLine);

        var folder = Path.Combine(AppContext.BaseDirectory, "projects");
        for (var i = 0; i + 1 < commandLine.Count; i++)
        {
            if (string.Equals(commandLine[i], "--project", StringComparison.OrdinalIgnoreCase))
            {
                folder = commandLine[i + 1];
            }
        }

        services.AddInstance<ILevelFileStore>(new LevelFileStore());
        services.AddInstance(new LevelWorkspace(folder));
    }

    public void Write(string path, LevelFile content)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(content);

        Guard(path, "written", () =>
        {
            using var database = SqliteDatabase.Open(path, Schema);
            database.Write(connection => Replace(connection, content));
            return true;
        });
    }

    public LevelFile Read(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
        {
            // Opening would create an empty one.
            throw new LevelEditException("file_not_found", $"There is no file \"{path}\".");
        }

        return Guard(path, "read", () =>
        {
            using var database = SqliteDatabase.Open(path, Schema);
            return database.Read(ReadAll);
        });
    }

    // Writes only the rows that differ, so saving a large level after a small change is quick. The caller's
    // transaction makes it all or nothing.
    private static void Replace(SqliteConnection connection, LevelFile content)
    {
        var old = ReadAll(connection);
        var objects = content.Objects.ToHashSet();
        var oldObjects = old.Objects.ToHashSet();
        var components = content.Components.ToDictionary(row => (row.ObjectId, row.TypeName), row => row.Json);
        var oldComponents = old.Components.ToDictionary(row => (row.ObjectId, row.TypeName), row => row.Json);

        foreach (var id in oldObjects.Where(id => !objects.Contains(id)))
        {
            Execute("DELETE FROM objects WHERE id = $id", ("$id", ToBytes(id))); // Takes its components with it.
        }

        foreach (var (id, type) in oldComponents.Keys.Where(key => objects.Contains(key.ObjectId) && !components.ContainsKey(key)))
        {
            Execute("DELETE FROM components WHERE object_id = $id AND type = $type", ("$id", ToBytes(id)), ("$type", type));
        }

        foreach (var id in content.Objects.Where(id => !oldObjects.Contains(id)))
        {
            Execute("INSERT INTO objects (id) VALUES ($id)", ("$id", ToBytes(id)));
        }

        foreach (var (key, json) in components)
        {
            if (!oldComponents.TryGetValue(key, out var before) || before != json)
            {
                Execute("""
                        INSERT INTO components (object_id, type, value) VALUES ($id, $type, $value)
                        ON CONFLICT (object_id, type) DO UPDATE SET value = excluded.value
                        """, ("$id", ToBytes(key.ObjectId)), ("$type", key.TypeName), ("$value", json));
            }
        }

        foreach (var (name, value) in content.Metadata)
        {
            Execute("""
                    INSERT INTO metadata (name, value) VALUES ($name, $value)
                    ON CONFLICT (name) DO UPDATE SET value = excluded.value
                    """, ("$name", name), ("$value", value));
        }

        void Execute(string sql, params ReadOnlySpan<(string, object?)> parameters)
        {
            using var command = connection.Command(sql, parameters);
            command.ExecuteNonQuery();
        }
    }

    private static LevelFile ReadAll(SqliteConnection connection)
    {
        var objects = new List<StableId>();
        using (var command = connection.Command("SELECT id FROM objects ORDER BY id"))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                objects.Add(ToId(reader.GetFieldValue<byte[]>(0)));
            }
        }

        var components = new List<LevelFileComponent>();
        using (var command = connection.Command("SELECT object_id, type, value FROM components ORDER BY object_id, type"))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                components.Add(new LevelFileComponent(ToId(reader.GetFieldValue<byte[]>(0)), reader.GetString(1), reader.GetString(2)));
            }
        }

        var metadata = new Dictionary<string, string>();
        using (var command = connection.Command("SELECT name, value FROM metadata"))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                metadata.Add(reader.GetString(0), reader.GetString(1));
            }
        }

        return new LevelFile(objects, components, metadata);
    }

    private static byte[] ToBytes(StableId id)
    {
        var bytes = new byte[16];
        BinaryPrimitives.WriteUInt64BigEndian(bytes, id.Peer);
        BinaryPrimitives.WriteUInt64BigEndian(bytes.AsSpan(8), id.Sequence);
        return bytes;
    }

    private static StableId ToId(byte[] bytes)
    {
        return new StableId(BinaryPrimitives.ReadUInt64BigEndian(bytes), BinaryPrimitives.ReadUInt64BigEndian(bytes.AsSpan(8)));
    }

    // Modules know nothing of SQLite, so its errors become the one kind of error the level editor has.
    private static T Guard<T>(string path, string verb, Func<T> work)
    {
        try
        {
            return work();
        }
        catch (StorageException exception)
        {
            throw new LevelEditException("not_a_project_file", exception.Message, "Choose another file.");
        }
        catch (Exception exception) when (exception is SqliteException or IOException or UnauthorizedAccessException
                                              or ArgumentException or InvalidCastException)
        {
            throw new LevelEditException("file_error", $"\"{path}\" could not be {verb}: {exception.Message}");
        }
    }
}
