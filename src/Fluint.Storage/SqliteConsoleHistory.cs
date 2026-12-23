//
// SqliteConsoleHistory.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using Fluint.Layer.Storage;

namespace Fluint.Storage;

/// <summary>
///     <see cref="IConsoleHistory" /> on a <c>console_history</c> table. Adding a command inserts one row; it
///     does not rewrite the rows already there, which is the difference from keeping the history in a JSON file.
/// </summary>
public sealed class SqliteConsoleHistory : IConsoleHistory
{
    /// <summary>
    ///     <c>id INTEGER PRIMARY KEY</c> is SQLite's row number: it is filled in automatically and grows with
    ///     every insert, so ordering by id is ordering by the time of typing.
    /// </summary>
    public const string TableSql = """
        CREATE TABLE console_history (
            id          INTEGER PRIMARY KEY,
            command     TEXT NOT NULL,
            executed_at TEXT NOT NULL
        ) STRICT;
        """;

    public const int DefaultCapacity = 1000;

    private readonly SqliteDatabase _database;
    private readonly TimeProvider _time;

    public SqliteConsoleHistory(SqliteDatabase database, int capacity = DefaultCapacity,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);

        _database = database;
        _time = timeProvider ?? TimeProvider.System;
        Capacity = capacity;
    }

    public int Capacity
    {
        get;
    }

    public void Append(string command)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (string.IsNullOrWhiteSpace(command))
        {
            return;
        }

        var now = Timestamp.Format(_time.GetUtcNow());

        // The insert and the trim are one transaction, so the table never holds more than Capacity rows as far
        // as any other reader can see.
        _database.Write(connection =>
        {
            using (var insert = connection.Command(
                       "INSERT INTO console_history (command, executed_at) VALUES ($command, $now)",
                       ("$command", command), ("$now", now)))
            {
                insert.ExecuteNonQuery();
            }

            // Newest first, skip Capacity rows: the row found is the newest one that no longer fits. It and
            // everything older go. When the table is not over capacity the subquery finds no row, the
            // comparison is against NULL, and nothing is deleted.
            using var trim = connection.Command(
                """
                DELETE FROM console_history
                WHERE id <= (SELECT id FROM console_history ORDER BY id DESC LIMIT 1 OFFSET $capacity)
                """,
                ("$capacity", Capacity));
            trim.ExecuteNonQuery();
        });
    }

    public IReadOnlyList<string> Last(int count)
    {
        if (count <= 0)
        {
            return [];
        }

        return _database.Read(connection =>
        {
            // The inner query picks the newest rows; the outer one turns them back into typing order.
            using var command = connection.Command(
                """
                SELECT command FROM (
                    SELECT id, command FROM console_history ORDER BY id DESC LIMIT $count
                ) ORDER BY id ASC
                """,
                ("$count", count));
            using var reader = command.ExecuteReader();

            var commands = new List<string>();
            while (reader.Read())
            {
                commands.Add(reader.GetString(0));
            }

            return commands;
        });
    }

    public int Count()
    {
        return _database.Read(connection =>
        {
            using var command = connection.Command("SELECT COUNT(*) FROM console_history");
            return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
        });
    }

    public void Clear()
    {
        _database.Write(connection =>
        {
            using var command = connection.Command("DELETE FROM console_history");
            command.ExecuteNonQuery();
        });
    }
}
