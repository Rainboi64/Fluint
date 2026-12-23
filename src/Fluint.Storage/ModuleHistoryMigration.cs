//
// ModuleHistoryMigration.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

namespace Fluint.Storage;

/// <summary>
///     Tables for hot swapping, the per-class switch that used to be <c>"Active": false</c> in
///     <c>moduleManifest.json</c>, and the one override Fluint ships with.
/// </summary>
/// <remarks>
///     It is in its own file so that it can be renumbered in one line (in <see cref="ApplicationDatabase" />)
///     when another branch takes the same number first.
/// </remarks>
internal static class ModuleHistoryMigration
{
    private const string Sql = """
        CREATE TABLE module_disabled_implementation (
            implementation TEXT NOT NULL PRIMARY KEY,
            disabled_at    TEXT NOT NULL
        ) STRICT;

        CREATE TABLE module_version (
            source_folder TEXT NOT NULL,
            module        TEXT NOT NULL,
            version       INTEGER NOT NULL CHECK (version > 0),
            sha256        TEXT NOT NULL,
            built_at      TEXT NOT NULL,
            tested        INTEGER CHECK (tested IN (0, 1)),
            PRIMARY KEY (source_folder, module, version)
        ) STRICT, WITHOUT ROWID;

        -- One row per module that does not run the DLL Fluint came with. A NULL column means "the DLL Fluint
        -- came with" for that half.
        CREATE TABLE module_active (
            source_folder TEXT NOT NULL,
            module        TEXT NOT NULL,
            version       INTEGER,
            good_version  INTEGER,
            PRIMARY KEY (source_folder, module)
        ) STRICT, WITHOUT ROWID;

        CREATE TABLE module_session (
            source_folder TEXT NOT NULL PRIMARY KEY,
            ended         INTEGER NOT NULL CHECK (ended IN (0, 1))
        ) STRICT, WITHOUT ROWID;

        CREATE TABLE module_log (
            id        INTEGER PRIMARY KEY,
            at        TEXT NOT NULL,
            action    TEXT NOT NULL,
            module    TEXT NOT NULL,
            version   INTEGER,
            succeeded INTEGER NOT NULL CHECK (succeeded IN (0, 1)),
            detail    TEXT,
            caller    TEXT
        ) STRICT;

        -- Two classes implement INotificationProvider. DummyProvider throws notifications away and was only a
        -- stand-in, so the real one wins. OR IGNORE: a choice the user already made stays.
        INSERT OR IGNORE INTO module_preferred_implementation (abstraction, implementation, chosen_at)
        VALUES ('Fluint.Layer.Diagnostics.INotificationProvider',
                'Fluint.Diagnostics.Base.NotificationProvider',
                strftime('%Y-%m-%dT%H:%M:%S.0000000+00:00', 'now'));
        """;

    public static Migration AsVersion(int version)
    {
        return Migration.FromSql(version, "module versions, last known good set and swap log", Sql);
    }
}
