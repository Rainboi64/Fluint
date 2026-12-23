using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using Microsoft.Data.Sqlite;

namespace Fluint.Storage.Tests;

/// <summary>
///     A folder that exists for one test and is deleted afterwards.
/// </summary>
public sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "fluint-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path
    {
        get;
    }

    public string File(string name)
    {
        return System.IO.Path.Combine(Path, name);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, true);
        }
        catch (IOException)
        {
            // A leftover temp folder must not turn a passing test into a failing one.
        }
    }
}

/// <summary>
///     A clock the test moves by hand.
/// </summary>
public sealed class ManualTimeProvider(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now
    {
        get;
        set;
    } = now;

    public override DateTimeOffset GetUtcNow()
    {
        return Now;
    }
}

internal static class SqliteTestExtensions
{
    public static void Execute(this SqliteConnection connection, string sql,
        params (string Name, object Value)[] parameters)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        command.ExecuteNonQuery();
    }

    public static T Scalar<T>(this SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (T)Convert.ChangeType(command.ExecuteScalar()!, typeof(T));
    }

    public static bool TableExists(this SqliteDatabase database, string table)
    {
        return database.Read(connection =>
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM sqlite_schema WHERE type = 'table' AND name = $name";
            command.Parameters.AddWithValue("$name", table);
            return (long)command.ExecuteScalar()! == 1;
        });
    }
}

internal static class Threads
{
    /// <summary>
    ///     Runs each action on its own thread, releases them at the same moment, waits for all of them, and
    ///     rethrows the first failure.
    /// </summary>
    public static void RunTogether(params Action[] actions)
    {
        using var start = new Barrier(actions.Length);
        var failures = new ConcurrentQueue<Exception>();

        var threads = actions.Select(action => new Thread(() =>
        {
            try
            {
                start.SignalAndWait();
                action();
            }
            catch (Exception exception)
            {
                failures.Enqueue(exception);
            }
        })).ToList();

        threads.ForEach(thread => thread.Start());
        threads.ForEach(thread => thread.Join());

        if (failures.TryPeek(out var failure))
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
