//
// SqliteStateStore.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Fluint.Layer.Storage;

namespace Fluint.Storage;

/// <summary>
///     <see cref="IStateStore" /> on a <c>state</c> table. Any database whose schema creates that table (see
///     <see cref="TableSql" />) can have one, so a project file can keep per-document state the same way.
/// </summary>
public sealed class SqliteStateStore : IStateStore
{
    /// <summary>
    ///     The table this store reads and writes. The primary key is the pair (scope, key), which is what makes
    ///     "one value per scope and key" a rule the database enforces rather than a habit of the code.
    ///     <c>STRICT</c> makes SQLite reject a value of the wrong type for a column, and the <c>CHECK</c>
    ///     rejects text that is not JSON.
    /// </summary>
    public const string TableSql = """
        CREATE TABLE state (
            scope      TEXT NOT NULL,
            key        TEXT NOT NULL,
            value      TEXT NOT NULL CHECK (json_valid(value)),
            updated_at TEXT NOT NULL,
            PRIMARY KEY (scope, key)
        ) STRICT;
        """;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        // Engine structs such as vectors expose public fields, not properties.
        IncludeFields = true,
        // Enums as names survive someone reordering or inserting enum members; numbers would not.
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly SqliteDatabase _database;
    private readonly TimeProvider _time;

    public SqliteStateStore(SqliteDatabase database, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(database);

        _database = database;
        _time = timeProvider ?? TimeProvider.System;
    }

    public bool TryGet<T>(string scope, string key, out T value)
    {
        ValidateAddress(scope, key);

        var json = _database.Read(connection =>
        {
            using var command = connection.Command(
                "SELECT value FROM state WHERE scope = $scope AND key = $key",
                ("$scope", scope), ("$key", key));
            return command.ExecuteScalar() as string;
        });

        if (json is null)
        {
            value = default!;
            return false;
        }

        try
        {
            value = JsonSerializer.Deserialize<T>(json, JsonOptions)!;
            return true;
        }
        catch (JsonException)
        {
            // The value was written by an older or newer build as a different type. State is disposable,
            // so this reads as "not there" and the caller uses its default.
            value = default!;
            return false;
        }
    }

    public T Get<T>(string scope, string key, T fallback)
    {
        return TryGet<T>(scope, key, out var value) ? value : fallback;
    }

    public void Set<T>(string scope, string key, T value)
    {
        ValidateAddress(scope, key);

        var json = JsonSerializer.Serialize(value, JsonOptions);
        var now = Timestamp.Format(_time.GetUtcNow());

        // An "upsert": insert the row, or if the primary key already exists, update that row instead.
        // One statement, so there is no gap between "does it exist?" and "write it" for another thread to
        // slip into.
        _database.Write(connection =>
        {
            using var command = connection.Command(
                """
                INSERT INTO state (scope, key, value, updated_at)
                VALUES ($scope, $key, $value, $now)
                ON CONFLICT (scope, key) DO UPDATE SET
                    value      = excluded.value,
                    updated_at = excluded.updated_at
                """,
                ("$scope", scope), ("$key", key), ("$value", json), ("$now", now));
            command.ExecuteNonQuery();
        });
    }

    public bool Remove(string scope, string key)
    {
        ValidateAddress(scope, key);

        return _database.Write(connection =>
        {
            using var command = connection.Command(
                "DELETE FROM state WHERE scope = $scope AND key = $key",
                ("$scope", scope), ("$key", key));
            return command.ExecuteNonQuery() > 0;
        });
    }

    public IReadOnlyList<string> Keys(string scope)
    {
        ArgumentException.ThrowIfNullOrEmpty(scope);

        return _database.Read(connection =>
        {
            using var command = connection.Command(
                "SELECT key FROM state WHERE scope = $scope ORDER BY key",
                ("$scope", scope));
            using var reader = command.ExecuteReader();

            var keys = new List<string>();
            while (reader.Read())
            {
                keys.Add(reader.GetString(0));
            }

            return keys;
        });
    }

    public DateTimeOffset? UpdatedAt(string scope, string key)
    {
        ValidateAddress(scope, key);

        var text = _database.Read(connection =>
        {
            using var command = connection.Command(
                "SELECT updated_at FROM state WHERE scope = $scope AND key = $key",
                ("$scope", scope), ("$key", key));
            return command.ExecuteScalar() as string;
        });

        return text is null ? null : Timestamp.Parse(text);
    }

    private static void ValidateAddress(string scope, string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(scope);
        ArgumentException.ThrowIfNullOrEmpty(key);
    }
}
