//
// SqliteCommandExtensions.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Microsoft.Data.Sqlite;

namespace Fluint.Storage;

internal static class SqliteCommandExtensions
{
    /// <summary>
    ///     Creates a command whose values travel as parameters (<c>$name</c> placeholders in the SQL), never
    ///     as part of the SQL text. SQLite receives the statement and the values separately, so a value can
    ///     never be read as SQL, whatever characters it contains. Building SQL by gluing values into the string
    ///     is how SQL injection happens.
    /// </summary>
    /// <remarks>
    ///     <c>connection.CreateCommand()</c> also attaches the command to the transaction that is open on the
    ///     connection, which is why callers never pass a transaction around.
    /// </remarks>
    public static SqliteCommand Command(this SqliteConnection connection, string sql,
        params ReadOnlySpan<(string Name, object? Value)> parameters)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;

        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return command;
    }
}
