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
///     Reads the levels of older versions (<c>.fluint</c>): one SQLite database per level, with its own schema and application
///     id. See <see cref="ILevelFileStore" /> for why the host has this and not a module. New levels are text.
/// </summary>
public sealed class LevelFileStore : ILevelFileStore
{
    /// <summary>"FLPR" in ASCII (FLuint PRoject), stored in the file header.</summary>
    public const int ApplicationId = 0x464C5052;

    /// <summary>What such a file looks like. It has shipped and is not developed further, so never edit it.</summary>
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
    ///     <c>--project &lt;folder&gt;</c> chooses the folder of the project. Without it that is
    ///     <c>projects</c> next to the program, and the person is asked with the <see cref="StartDesk" />.
    /// </param>
    public static void RegisterWith(ModuleCollection services, IReadOnlyList<string> commandLine)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(commandLine);

        string? named = null;
        for (var i = 0; i + 1 < commandLine.Count; i++)
        {
            if (string.Equals(commandLine[i], "--project", StringComparison.OrdinalIgnoreCase))
            {
                named = commandLine[i + 1];
            }
        }

        services.AddInstance<ILevelFileStore>(new LevelFileStore());
        var workspace = new LevelWorkspace(named ?? Path.Combine(AppContext.BaseDirectory, "projects"));
        if (named == null)
        {
            workspace.Start.Show();
        }

        services.AddInstance(workspace);
    }

    public LevelFile Read(byte[] content, byte[]? log = null)
    {
        ArgumentNullException.ThrowIfNull(content);

        // A copy, because SQLite writes into the folder of a file even when it only reads.
        var folder = Directory.CreateTempSubdirectory("fluint-level-");
        try
        {
            var path = Path.Combine(folder.FullName, "level.fluint");
            File.WriteAllBytes(path, content);
            if (log != null)
            {
                File.WriteAllBytes(path + "-wal", log);
            }

            using var database = SqliteDatabase.Open(path, Schema);
            return database.Read(ReadAll);
        }
        catch (StorageException exception)
        {
            // Modules know nothing of SQLite, so its errors become the one kind of error the level editor has.
            throw new LevelEditException("not_a_level", exception.Message, "Choose another file.");
        }
        catch (Exception exception) when (exception is SqliteException or IOException or UnauthorizedAccessException
                                              or ArgumentException or InvalidCastException)
        {
            throw new LevelEditException("file_error", $"The file could not be read: {exception.Message}");
        }
        finally
        {
            folder.Delete(true);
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

        return new LevelFile(objects, components);
    }

    private static StableId ToId(byte[] bytes)
    {
        return new StableId(BinaryPrimitives.ReadUInt64BigEndian(bytes), BinaryPrimitives.ReadUInt64BigEndian(bytes.AsSpan(8)));
    }
}
