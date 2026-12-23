//
// IStorageInspector.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;

namespace Fluint.Layer.Storage;

/// <summary>
///     A read-only window into a database, for looking at what is stored. It exists for tools such as the
///     console's <c>sql</c> command.
/// </summary>
/// <remarks>
///     Modules must not build features on this. The table and column names it shows are private to the storage
///     library and change with migrations; features use <see cref="IApplicationStorage" />, which stays the same
///     when the tables change.
/// </remarks>
public interface IStorageInspector
{
    /// <summary>
    ///     The absolute path of the database file.
    /// </summary>
    string Path
    {
        get;
    }

    /// <summary>
    ///     Runs one SQL statement that reads, such as <c>SELECT</c>, <c>EXPLAIN</c> or <c>PRAGMA table_info(x)</c>,
    ///     and returns what it produced. A statement that would change the database fails and changes nothing.
    /// </summary>
    /// <param name="sql">One statement. If several are given, only the first table of rows is returned.</param>
    /// <param name="maxRows">Rows beyond this are not read; <see cref="StorageQueryResult.Truncated" /> says so.</param>
    StorageQueryResult Query(string sql, int maxRows);
}

/// <summary>
///     The rows a query returned.
/// </summary>
/// <param name="Columns">Column names, in order. Empty when the statement produced no table at all.</param>
/// <param name="Rows">
///     One list per row, one value per column. A value is a <c>long</c>, a <c>double</c>, a <c>string</c>, a
///     <c>byte[]</c>, or <c>null</c> for SQL NULL: the five kinds of value SQLite stores.
/// </param>
/// <param name="Truncated">True when there were more rows than the limit asked for.</param>
public sealed record StorageQueryResult(
    IReadOnlyList<string> Columns,
    IReadOnlyList<IReadOnlyList<object>> Rows,
    bool Truncated);
