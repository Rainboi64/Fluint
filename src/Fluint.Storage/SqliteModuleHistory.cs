//
// SqliteModuleHistory.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using Fluint.Layer.Commands;
using Fluint.Layer.Storage;
using Microsoft.Data.Sqlite;

namespace Fluint.Storage;

/// <summary><see cref="IModuleHistory" /> on the tables of <see cref="ModuleHistoryMigration" />.</summary>
public sealed class SqliteModuleHistory : IModuleHistory
{
    /// <summary>How many log lines are kept.</summary>
    public const int LogCapacity = 5000;

    private readonly SqliteDatabase _database;
    private readonly TimeProvider _time;

    public SqliteModuleHistory(SqliteDatabase database, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(database);

        _database = database;
        _time = timeProvider ?? TimeProvider.System;
    }

    public int AddVersion(string sourceFolder, string module, string sha256)
    {
        var now = Timestamp.Format(_time.GetUtcNow());

        return _database.Write(connection =>
        {
            using var command = connection.Command(
                """
                INSERT INTO module_version (source_folder, module, version, sha256, built_at)
                SELECT $folder, $module, COALESCE(MAX(version), 0) + 1, $sha, $now
                FROM module_version WHERE source_folder = $folder AND module = $module
                RETURNING version
                """,
                ("$folder", sourceFolder), ("$module", module), ("$sha", sha256), ("$now", now));
            return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
        });
    }

    public IReadOnlyList<ModuleVersionRecord> GetVersions(string sourceFolder, string module)
    {
        return _database.Read(connection =>
        {
            using var command = connection.Command(
                """
                SELECT version, sha256, built_at, tested FROM module_version
                WHERE source_folder = $folder AND module = $module ORDER BY version
                """,
                ("$folder", sourceFolder), ("$module", module));
            using var reader = command.ExecuteReader();

            var versions = new List<ModuleVersionRecord>();
            while (reader.Read())
            {
                versions.Add(new ModuleVersionRecord(reader.GetInt32(0), reader.GetString(1),
                    Timestamp.Parse(reader.GetString(2)), reader.IsDBNull(3) ? null : reader.GetBoolean(3)));
            }

            return versions;
        });
    }

    public void SetTested(string sourceFolder, string module, int version, bool passed)
    {
        Execute(
            """
            UPDATE module_version SET tested = $passed
            WHERE source_folder = $folder AND module = $module AND version = $version
            """,
            ("$folder", sourceFolder), ("$module", module), ("$version", version), ("$passed", passed ? 1 : 0));
    }

    public ModuleSession BeginSession(string sourceFolder)
    {
        return _database.Write(connection =>
        {
            bool endedNormally;
            using (var command = connection.Command(
                       "SELECT ended FROM module_session WHERE source_folder = $folder", ("$folder", sourceFolder)))
            {
                endedNormally = command.ExecuteScalar() is not 0L;
            }

            var recovered = false;

            if (!endedNormally)
            {
                using var undo = connection.Command(
                    """
                    UPDATE module_active SET version = good_version
                    WHERE source_folder = $folder AND version IS NOT good_version
                    """,
                    ("$folder", sourceFolder));
                recovered = undo.ExecuteNonQuery() > 0;
            }

            using (var command = connection.Command(
                       """
                       INSERT INTO module_session (source_folder, ended) VALUES ($folder, 0)
                       ON CONFLICT (source_folder) DO UPDATE SET ended = 0
                       """,
                       ("$folder", sourceFolder)))
            {
                command.ExecuteNonQuery();
            }

            return new ModuleSession(ReadActive(connection, sourceFolder), recovered);
        });
    }

    public void SetActive(string sourceFolder, string module, int version)
    {
        Execute(
            """
            INSERT INTO module_active (source_folder, module, version) VALUES ($folder, $module, $version)
            ON CONFLICT (source_folder, module) DO UPDATE SET version = excluded.version
            """,
            ("$folder", sourceFolder), ("$module", module), ("$version", version == 0 ? null : version));
    }

    public void EndSession(string sourceFolder)
    {
        _database.Write(connection =>
        {
            using var command = connection.Command(
                """
                UPDATE module_active SET good_version = version WHERE source_folder = $folder;
                DELETE FROM module_active WHERE source_folder = $folder AND version IS NULL;
                UPDATE module_session SET ended = 1 WHERE source_folder = $folder;
                """,
                ("$folder", sourceFolder));
            command.ExecuteNonQuery();
        });
    }

    public void Log(string action, string module, int? version, bool succeeded, string? detail)
    {
        Execute(
            """
            INSERT INTO module_log (at, action, module, version, succeeded, detail, caller)
            VALUES ($at, $action, $module, $version, $succeeded, $detail, $caller);
            DELETE FROM module_log WHERE id <= (SELECT MAX(id) FROM module_log) - $capacity;
            """,
            ("$at", Timestamp.Format(_time.GetUtcNow())), ("$action", action), ("$module", module),
            ("$version", version), ("$succeeded", succeeded ? 1 : 0), ("$detail", detail),
            ("$caller", CommandContext.Current?.Caller.ToString()), ("$capacity", LogCapacity));
    }

    public IReadOnlyList<ModuleLogEntry> GetLog(int count)
    {
        return _database.Read(connection =>
        {
            using var command = connection.Command(
                """
                SELECT at, action, module, version, succeeded, detail, caller FROM module_log
                ORDER BY id DESC LIMIT $count
                """,
                ("$count", count));
            using var reader = command.ExecuteReader();

            var entries = new List<ModuleLogEntry>();
            while (reader.Read())
            {
                entries.Add(new ModuleLogEntry(Timestamp.Parse(reader.GetString(0)), reader.GetString(1),
                    reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetInt32(3), reader.GetBoolean(4),
                    reader.IsDBNull(5) ? null : reader.GetString(5),
                    reader.IsDBNull(6) ? null : reader.GetString(6)));
            }

            return entries;
        });
    }

    private void Execute(string sql, params (string, object?)[] parameters)
    {
        _database.Write(connection =>
        {
            using var command = connection.Command(sql, parameters);
            command.ExecuteNonQuery();
        });
    }

    private static Dictionary<string, int> ReadActive(SqliteConnection connection, string sourceFolder)
    {
        using var command = connection.Command(
            "SELECT module, version FROM module_active WHERE source_folder = $folder AND version IS NOT NULL",
            ("$folder", sourceFolder));
        using var reader = command.ExecuteReader();

        var active = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        while (reader.Read())
        {
            active[reader.GetString(0)] = reader.GetInt32(1);
        }

        return active;
    }
}
