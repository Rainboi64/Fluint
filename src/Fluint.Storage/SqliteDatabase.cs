//
// SqliteDatabase.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Fluint.Layer.Storage;
using Microsoft.Data.Sqlite;

namespace Fluint.Storage;

/// <summary>
///     One SQLite database file, opened at a path with a schema. It knows nothing about what the tables
///     mean: <see cref="ApplicationDatabase" /> builds the application's stores on top of it, and a project
///     file will do the same with its own schema.
/// </summary>
/// <remarks>
///     <para>
///         <b>Threads.</b> A SQLite connection must not be used by two threads at once, so this class never
///         shares one. Every <see cref="Read{T}" /> and <see cref="Write" /> opens its own connection and closes
///         it when done. That is cheap: Microsoft.Data.Sqlite keeps closed connections in a pool and hands the
///         same ones out again. Any thread may call any method at any time.
///     </para>
///     <para>
///         <b>Write-ahead log (WAL).</b> In SQLite's default mode a writer locks the whole file and readers
///         wait. In WAL mode changes are appended to a second file (<c>name-wal</c>) and merged into the main
///         file later, so readers keep reading the last committed state while one writer writes. There is
///         still only one writer at a time; <see cref="Write" /> queues writers from this process on a lock,
///         and a second process waits on SQLite's own file lock. Expect <c>-wal</c> and <c>-shm</c> files next
///         to the database while it is open.
///     </para>
/// </remarks>
public sealed class SqliteDatabase : IDisposable
{
    private readonly string _connectionString;
    private readonly string _readOnlyConnectionString;
    private readonly Lock _writeGate = new();

    // Guards the two fields below. An object and not a Lock, because Dispose waits on it.
    private readonly object _usersGate = new();
    private int _users;
    private bool _disposed;

    // Only set for an in-memory database, which exists for as long as this connection is open.
    private SqliteConnection? _memory;

    private SqliteDatabase(string path)
    {
        Path = path;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            // Without this SQLite accepts a row that points at a parent row that does not exist. The setting is
            // per connection, not stored in the file, so it has to be asked for on every connection.
            ForeignKeys = true,
            Pooling = true
        }.ToString();

        // For Inspect. The file is opened read-only by SQLite itself, so no statement run on such a
        // connection can change it. Not pooled: it is used rarely and must never be mixed up with the
        // connections above.
        _readOnlyConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString();
    }

    /// <summary>
    ///     The absolute path of the database file, or <c>:memory:</c>.
    /// </summary>
    public string Path
    {
        get;
    }

    /// <summary>
    ///     The schema version of the file, which after <see cref="Open" /> is always the schema's latest.
    /// </summary>
    public int SchemaVersion
    {
        get;
        private set;
    }

    /// <summary>
    ///     Opens the database file at <paramref name="path" />, creating the file and its folder when they do
    ///     not exist, and applies every migration the file has not seen yet.
    /// </summary>
    /// <exception cref="StorageException">
    ///     The file is another kind of database, was written by a newer Fluint, or a migration failed. In all
    ///     three cases the file is left as it was.
    /// </exception>
    /// <exception cref="SqliteException">The file is not a SQLite database at all, or cannot be opened.</exception>
    public static SqliteDatabase Open(string path, DatabaseSchema schema)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(schema);

        var fullPath = System.IO.Path.GetFullPath(path);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(fullPath)!);

        var database = new SqliteDatabase(fullPath);
        try
        {
            database.Initialize(schema);
            return database;
        }
        catch
        {
            database.Dispose();
            throw;
        }
    }

    /// <summary>
    ///     Creates an empty database that is never written to disk and disappears when this object is disposed.
    /// </summary>
    /// <remarks>
    ///     Such a database belongs to the one connection that created it, so here the readers and writers take
    ///     turns on that connection instead of each opening their own. That is no loss: without a disk to wait
    ///     for, every turn is short.
    /// </remarks>
    public static SqliteDatabase OpenInMemory(DatabaseSchema schema)
    {
        ArgumentNullException.ThrowIfNull(schema);

        var database = new SqliteDatabase(":memory:");
        try
        {
            database._memory = database.OpenConnection();
            using var transaction = database._memory.BeginTransaction(deferred: false);
            database.SchemaVersion = schema.Migrate(database._memory, database.Path);
            transaction.Commit();
            return database;
        }
        catch
        {
            database.Dispose();
            throw;
        }
    }

    /// <summary>
    ///     Runs a query. Everything inside <paramref name="query" /> sees one consistent snapshot of the
    ///     database, even if another thread commits a write in the middle.
    /// </summary>
    /// <param name="query">
    ///     Must finish reading before it returns: the connection is closed afterwards, so return values, not an
    ///     open reader.
    /// </param>
    public T Read<T>(Func<SqliteConnection, T> query)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (_memory is not null)
        {
            return Write(query);
        }

        using var use = Use();
        using var connection = OpenConnection();
        // "Deferred" takes no lock until the first statement runs, and then only a read lock.
        using var transaction = connection.BeginTransaction(deferred: true);
        var result = query(connection);
        transaction.Commit();
        return result;
    }

    /// <summary>
    ///     Runs changes inside one transaction: either all of them are saved or, if <paramref name="work" />
    ///     throws, none are. A crash or power cut in the middle also leaves none.
    /// </summary>
    public void Write(Action<SqliteConnection> work)
    {
        ArgumentNullException.ThrowIfNull(work);

        Write(connection =>
        {
            work(connection);
            return true;
        });
    }

    /// <inheritdoc cref="Write(Action{SqliteConnection})" />
    public T Write<T>(Func<SqliteConnection, T> work)
    {
        ArgumentNullException.ThrowIfNull(work);

        if (_writeGate.IsHeldByCurrentThread)
        {
            // The inner call would open a second connection and wait for the outer transaction to finish,
            // which it never can. Failing at once is kinder than hanging until the timeout.
            throw new InvalidOperationException(
                "Write was called from inside another Write on the same database. Do all the work in one call.");
        }

        using var use = Use();

        lock (_writeGate)
        {
            if (_memory is not null)
            {
                return InTransaction(_memory, work);
            }

            using var connection = OpenConnection();
            return InTransaction(connection, work);
        }
    }

    private static T InTransaction<T>(SqliteConnection connection, Func<SqliteConnection, T> work)
    {
        // "Immediate" takes the write lock now. A deferred transaction would take it at the first INSERT,
        // and fail there if another process got in first after this one had already read something.
        using var transaction = connection.BeginTransaction(deferred: false);
        var result = work(connection);
        transaction.Commit();
        // Reaching the end of the method without Commit (because work threw) rolls back.
        return result;
    }

    /// <summary>
    ///     Runs SQL typed by a person (the console's <c>sql</c> command) and returns the rows of the first
    ///     statement that produces any. The SQL is not checked or parsed here; it is safe because the connection
    ///     it runs on was opened read-only, so SQLite refuses every change.
    /// </summary>
    /// <remarks>
    ///     This is the one place SQL text comes from outside the program. That is acceptable only because the
    ///     person typing it already owns the file, and the connection cannot write. Application code never
    ///     builds SQL from values; see <see cref="SqliteCommandExtensions.Command" />.
    /// </remarks>
    /// <exception cref="StorageException">The statement tried to change the database.</exception>
    /// <exception cref="SqliteException">The SQL is not valid.</exception>
    public StorageQueryResult Inspect(string sql, int maxRows)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxRows, 1);
        using var use = Use();

        if (_memory is not null)
        {
            // There is no file for a second, read-only connection to open.
            throw new NotSupportedException("An in-memory database cannot be inspected.");
        }

        const int sqliteReadOnly = 8; // SQLITE_READONLY: "attempt to write a readonly database"

        try
        {
            using var connection = new SqliteConnection(_readOnlyConnectionString);
            connection.Open();

            using var command = connection.Command(sql);
            using var reader = command.ExecuteReader();

            var columns = new string[reader.FieldCount];
            for (var index = 0; index < columns.Length; index++)
            {
                columns[index] = reader.GetName(index);
            }

            var rows = new List<IReadOnlyList<object>>();
            var truncated = false;

            while (reader.Read())
            {
                if (rows.Count == maxRows)
                {
                    truncated = true;
                    break;
                }

                var row = new object[columns.Length];
                for (var index = 0; index < row.Length; index++)
                {
                    row[index] = reader.IsDBNull(index) ? null! : reader.GetValue(index);
                }

                rows.Add(row);
            }

            return new StorageQueryResult(columns, rows, truncated);
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode == sqliteReadOnly)
        {
            throw new StorageException(
                "That statement would change the database, and this connection can only read. " +
                "Nothing was changed.", exception);
        }
    }

    /// <summary>
    ///     Closes the pooled connections. The last one to close merges the write-ahead log into the main file
    ///     and removes the <c>-wal</c> and <c>-shm</c> files.
    /// </summary>
    /// <remarks>
    ///     Waits for the reads and writes other threads are in the middle of; from then on nothing touches the
    ///     file, so it can be moved or deleted. Must not be called from inside a read or a write.
    /// </remarks>
    public void Dispose()
    {
        lock (_usersGate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            while (_users > 0)
            {
                Monitor.Wait(_usersGate);
            }
        }

        if (_memory is not null)
        {
            _memory.Dispose();
            return;
        }

        using var connection = new SqliteConnection(_connectionString);
        SqliteConnection.ClearPool(connection);
    }

    /// <summary>
    ///     Counts the caller among those <see cref="Dispose" /> waits for, until the result is disposed.
    /// </summary>
    private User Use()
    {
        lock (_usersGate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _users++;
        }

        return new User(this);
    }

    private readonly struct User(SqliteDatabase database) : IDisposable
    {
        public void Dispose()
        {
            lock (database._usersGate)
            {
                if (--database._users == 0)
                {
                    Monitor.PulseAll(database._usersGate);
                }
            }
        }
    }

    private void Initialize(DatabaseSchema schema)
    {
        lock (_writeGate)
        {
            using var connection = OpenConnection();

            // The journal mode is stored in the file, so this only changes anything the first time. It cannot
            // be set inside a transaction, which is why it is here and not in a migration.
            using (var journalMode = connection.Command("PRAGMA journal_mode = WAL"))
            {
                journalMode.ExecuteScalar();
            }

            using var transaction = connection.BeginTransaction(deferred: false);
            SchemaVersion = schema.Migrate(connection, Path);
            transaction.Commit();
        }
    }

    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }
}
