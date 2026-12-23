//
// DatabaseSchema.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace Fluint.Storage;

/// <summary>
///     Describes one kind of database file: a number that identifies the kind, and the ordered list of
///     migrations that build its tables. The application database has one schema; a project file will have
///     another. <see cref="SqliteDatabase.Open" /> takes a path and a schema, so the same code opens both.
/// </summary>
/// <remarks>
///     SQLite keeps two free integers in the header of every database file, and this class uses both:
///     <list type="bullet">
///         <item>
///             <c>PRAGMA user_version</c> holds the schema version: the <see cref="Migration.Version" /> of the
///             last migration that was applied. A new file starts at 0.
///         </item>
///         <item>
///             <c>PRAGMA application_id</c> holds <see cref="ApplicationId" />, so a project file opened as the
///             application database (or any unrelated SQLite file) is refused instead of being modified.
///         </item>
///     </list>
/// </remarks>
public sealed class DatabaseSchema
{
    /// <param name="applicationId">A non-zero number unique to this kind of file.</param>
    /// <param name="migrations">Versions must be exactly 1, 2, 3 ... with no gaps and no repeats.</param>
    public DatabaseSchema(int applicationId, IEnumerable<Migration> migrations)
    {
        ArgumentOutOfRangeException.ThrowIfZero(applicationId);
        ArgumentNullException.ThrowIfNull(migrations);

        Migrations = migrations.OrderBy(migration => migration.Version).ToArray();

        for (var index = 0; index < Migrations.Count; index++)
        {
            var expected = index + 1;
            if (Migrations[index].Version != expected)
            {
                throw new ArgumentException(
                    $"Migration versions must be 1, 2, 3 ... with no gaps or repeats, " +
                    $"but found version {Migrations[index].Version} ('{Migrations[index].Name}') " +
                    $"where version {expected} was expected.", nameof(migrations));
            }
        }

        ApplicationId = applicationId;
    }

    public int ApplicationId
    {
        get;
    }

    public IReadOnlyList<Migration> Migrations
    {
        get;
    }

    /// <summary>
    ///     The version a database has once every migration has been applied.
    /// </summary>
    public int LatestVersion => Migrations.Count;

    /// <summary>
    ///     Brings the database up to <see cref="LatestVersion" /> and returns that version.
    ///     Must be called inside a write transaction: the caller commits, so either every pending migration
    ///     is applied or, if one fails, the file is left exactly as it was.
    /// </summary>
    internal int Migrate(SqliteConnection connection, string path)
    {
        var applicationId = ReadPragma(connection, "application_id");
        var version = ReadPragma(connection, "user_version");

        if (applicationId == 0 && version == 0)
        {
            // Both numbers are zero in a brand new file, but also in any SQLite file made by another program.
            // Only an empty file may be claimed.
            using var count = connection.Command("SELECT COUNT(*) FROM sqlite_schema");
            if (Convert.ToInt64(count.ExecuteScalar(), CultureInfo.InvariantCulture) > 0)
            {
                throw new StorageException(
                    $"'{path}' is a SQLite database that was not created by Fluint. It was left untouched.");
            }

            WritePragma(connection, "application_id", ApplicationId);
        }
        else if (applicationId != ApplicationId)
        {
            throw new StorageException(
                $"'{path}' is a different kind of database file " +
                $"(application id 0x{applicationId:X8}, expected 0x{ApplicationId:X8}). It was left untouched.");
        }

        if (version > LatestVersion)
        {
            throw new StorageException(
                $"'{path}' has schema version {version}, but this build of Fluint only knows up to " +
                $"version {LatestVersion}. It was written by a newer Fluint and was left untouched.");
        }

        // Migrations[0] is version 1, so the first one still to apply sits at index `version`.
        for (var index = version; index < Migrations.Count; index++)
        {
            var migration = Migrations[index];

            try
            {
                migration.Apply(connection);
            }
            catch (Exception exception) when (exception is not StorageException)
            {
                throw new StorageException(
                    $"Migration {migration.Version} ('{migration.Name}') failed on '{path}'. " +
                    $"The database was left at version {version}.", exception);
            }

            WritePragma(connection, "user_version", migration.Version);
        }

        return LatestVersion;
    }

    private static int ReadPragma(SqliteConnection connection, string pragma)
    {
        using var command = connection.Command($"PRAGMA {pragma}");
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static void WritePragma(SqliteConnection connection, string pragma, int value)
    {
        // PRAGMA does not accept parameters. This is the one place a number is written into SQL text, and it
        // is safe only because the pragma name is a constant above and the value is an int from our own code.
        using var command = connection.Command(
            $"PRAGMA {pragma} = {value.ToString(CultureInfo.InvariantCulture)}");
        command.ExecuteNonQuery();
    }
}
