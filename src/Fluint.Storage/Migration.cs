//
// Migration.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Microsoft.Data.Sqlite;

namespace Fluint.Storage;

/// <summary>
///     One step that changes the shape of a database: create a table, add a column, rewrite some rows.
///     A migration takes the database from version <c>Version - 1</c> to <see cref="Version" />.
/// </summary>
/// <remarks>
///     Rules that keep old database files working:
///     <list type="bullet">
///         <item>Once a migration has shipped, never edit it. To change the schema again, add a new one.</item>
///         <item>Versions start at 1 and go up by one. The list is the full history of the schema.</item>
///         <item>
///             A migration runs inside a transaction with foreign keys on, so statements that refuse to run
///             in a transaction (<c>VACUUM</c>, <c>PRAGMA journal_mode</c>, <c>PRAGMA foreign_keys</c>) cannot
///             be used here.
///         </item>
///     </list>
/// </remarks>
public sealed class Migration
{
    /// <param name="version">The schema version the database has after this step.</param>
    /// <param name="name">A short description, used in error messages.</param>
    /// <param name="apply">
    ///     The change. Create commands with <c>connection.CreateCommand()</c>; they join the migration's
    ///     transaction automatically.
    /// </param>
    public Migration(int version, string name, Action<SqliteConnection> apply)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(version, 1);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(apply);

        Version = version;
        Name = name;
        Apply = apply;
    }

    public int Version
    {
        get;
    }

    public string Name
    {
        get;
    }

    public Action<SqliteConnection> Apply
    {
        get;
    }

    /// <summary>
    ///     The common case: a migration that is just SQL. Several statements separated by ';' are allowed.
    /// </summary>
    public static Migration FromSql(int version, string name, string sql)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);

        return new Migration(version, name, connection =>
        {
            using var command = connection.Command(sql);
            command.ExecuteNonQuery();
        });
    }
}
