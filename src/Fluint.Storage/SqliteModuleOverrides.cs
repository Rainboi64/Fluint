//
// SqliteModuleOverrides.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using Fluint.Layer.Storage;

namespace Fluint.Storage;

/// <summary>
///     <see cref="IModuleOverrides" /> on small tables: one row per disabled assembly or class, and one row per
///     interface that has a chosen implementation. An assembly with no row loads; an interface with no row
///     gets whatever the loader picks.
/// </summary>
public sealed class SqliteModuleOverrides : IModuleOverrides
{
    /// <summary>
    ///     <c>COLLATE NOCASE</c> makes the assembly column compare without case, so "fluint.input.base" and
    ///     "Fluint.Input.Base" are the same primary key.
    /// </summary>
    public const string TablesSql = """
        CREATE TABLE module_disabled_assembly (
            assembly    TEXT NOT NULL COLLATE NOCASE PRIMARY KEY,
            disabled_at TEXT NOT NULL
        ) STRICT;

        CREATE TABLE module_preferred_implementation (
            abstraction    TEXT NOT NULL PRIMARY KEY,
            implementation TEXT NOT NULL,
            chosen_at      TEXT NOT NULL
        ) STRICT;
        """;

    private readonly SqliteDatabase _database;
    private readonly TimeProvider _time;

    public SqliteModuleOverrides(SqliteDatabase database, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(database);

        _database = database;
        _time = timeProvider ?? TimeProvider.System;
    }

    public bool IsAssemblyDisabled(string assemblyName)
    {
        var assembly = ModuleOverrideSet.NormalizeAssemblyName(assemblyName);

        return _database.Read(connection =>
        {
            using var command = connection.Command(
                "SELECT 1 FROM module_disabled_assembly WHERE assembly = $assembly",
                ("$assembly", assembly));
            return command.ExecuteScalar() is not null;
        });
    }

    public void SetAssemblyDisabled(string assemblyName, bool disabled)
    {
        var assembly = ModuleOverrideSet.NormalizeAssemblyName(assemblyName);
        var now = Timestamp.Format(_time.GetUtcNow());

        _database.Write(connection =>
        {
            // Disabling twice keeps the first row and its date; enabling something that was never disabled
            // deletes nothing. Both calls are safe to repeat.
            using var command = disabled
                ? connection.Command(
                    """
                    INSERT INTO module_disabled_assembly (assembly, disabled_at) VALUES ($assembly, $now)
                    ON CONFLICT (assembly) DO NOTHING
                    """,
                    ("$assembly", assembly), ("$now", now))
                : connection.Command(
                    "DELETE FROM module_disabled_assembly WHERE assembly = $assembly",
                    ("$assembly", assembly));
            command.ExecuteNonQuery();
        });
    }

    public void SetImplementationDisabled(string implementation, bool disabled)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(implementation);

        var now = Timestamp.Format(_time.GetUtcNow());

        _database.Write(connection =>
        {
            using var command = disabled
                ? connection.Command(
                    "INSERT OR IGNORE INTO module_disabled_implementation (implementation, disabled_at) VALUES ($name, $now)",
                    ("$name", implementation), ("$now", now))
                : connection.Command(
                    "DELETE FROM module_disabled_implementation WHERE implementation = $name",
                    ("$name", implementation));
            command.ExecuteNonQuery();
        });
    }

    public string? GetPreferredImplementation(string abstraction)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(abstraction);

        return _database.Read(connection =>
        {
            using var command = connection.Command(
                "SELECT implementation FROM module_preferred_implementation WHERE abstraction = $abstraction",
                ("$abstraction", abstraction));
            return command.ExecuteScalar() as string;
        });
    }

    public void SetPreferredImplementation(string abstraction, string implementation)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(abstraction);
        ArgumentException.ThrowIfNullOrWhiteSpace(implementation);

        var now = Timestamp.Format(_time.GetUtcNow());

        _database.Write(connection =>
        {
            using var command = connection.Command(
                """
                INSERT INTO module_preferred_implementation (abstraction, implementation, chosen_at)
                VALUES ($abstraction, $implementation, $now)
                ON CONFLICT (abstraction) DO UPDATE SET
                    implementation = excluded.implementation,
                    chosen_at      = excluded.chosen_at
                """,
                ("$abstraction", abstraction), ("$implementation", implementation), ("$now", now));
            command.ExecuteNonQuery();
        });
    }

    public bool ClearPreferredImplementation(string abstraction)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(abstraction);

        return _database.Write(connection =>
        {
            using var command = connection.Command(
                "DELETE FROM module_preferred_implementation WHERE abstraction = $abstraction",
                ("$abstraction", abstraction));
            return command.ExecuteNonQuery() > 0;
        });
    }

    public ModuleOverrideSet Snapshot()
    {
        // All tables are read inside one Read call, so the parts belong to the same moment.
        return _database.Read(connection =>
        {
            var disabled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var command = connection.Command("SELECT assembly FROM module_disabled_assembly"))
            using (var reader = command.ExecuteReader())
            {
                while (reader.Read())
                {
                    disabled.Add(reader.GetString(0));
                }
            }

            var preferred = new Dictionary<string, string>(StringComparer.Ordinal);
            using (var command = connection.Command(
                       "SELECT abstraction, implementation FROM module_preferred_implementation"))
            using (var reader = command.ExecuteReader())
            {
                while (reader.Read())
                {
                    preferred[reader.GetString(0)] = reader.GetString(1);
                }
            }

            var classes = new HashSet<string>(StringComparer.Ordinal);
            using (var command = connection.Command("SELECT implementation FROM module_disabled_implementation"))
            using (var reader = command.ExecuteReader())
            {
                while (reader.Read())
                {
                    classes.Add(reader.GetString(0));
                }
            }

            return new ModuleOverrideSet(disabled, preferred) { DisabledImplementations = classes };
        });
    }
}
