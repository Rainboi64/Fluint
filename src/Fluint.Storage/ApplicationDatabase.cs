//
// ApplicationDatabase.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Globalization;
using System.IO;
using System.Threading;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Runtime;
using Fluint.Layer.Storage;
using Microsoft.Data.Sqlite;

namespace Fluint.Storage;

/// <summary>
///     Choices the host makes when it opens the application database.
/// </summary>
public sealed class ApplicationDatabaseOptions
{
    /// <summary>
    ///     How many console commands are kept before the oldest are dropped.
    /// </summary>
    public int ConsoleHistoryCapacity
    {
        get;
        init;
    } = SqliteConsoleHistory.DefaultCapacity;

    /// <summary>
    ///     The clock used for "updated at" columns. Tests replace it; the host leaves it alone.
    /// </summary>
    public TimeProvider TimeProvider
    {
        get;
        init;
    } = TimeProvider.System;

    /// <summary>
    ///     The folder for <see cref="ApplicationDatabase.Kept" />. Null means a folder beside the database.
    /// </summary>
    public string? KeptFolder
    {
        get;
        init;
    }
}

/// <summary>
///     The application database: one SQLite file per install that holds what the program writes for itself
///     (state, console history, module overrides). The host creates it at startup, before modules load, and
///     disposes it at exit. Modules only ever see it as <see cref="IApplicationStorage" />; tools that look
///     inside it see it as <see cref="IStorageInspector" />.
/// </summary>
public sealed class ApplicationDatabase : IApplicationStorage, IStorageInspector, IDisposable
{
    public const string DefaultFileName = "fluint-state.db";

    /// <summary>
    ///     "FLAD" in ASCII (FLuint Application Database), stored in the file header as its application id.
    /// </summary>
    public const int ApplicationId = 0x464C4144;

    private string? _temporaryFolder;

    // Holds the jobs of memory-only queues. Not a second file: it is gone when this object is disposed.
    private static readonly DatabaseSchema TemporarySchema = new(ApplicationId,
        [Migration.FromSql(1, "queued jobs", SqliteWorkStore.TablesSql)]);

    private readonly SqliteDatabase _temporary = SqliteDatabase.OpenInMemory(TemporarySchema);

    private ApplicationDatabase(SqliteDatabase database, ApplicationDatabaseOptions options)
    {
        Database = database;
        State = new SqliteStateStore(database, options.TimeProvider);
        ConsoleHistory = new SqliteConsoleHistory(database, options.ConsoleHistoryCapacity, options.TimeProvider);
        ModuleOverrides = new SqliteModuleOverrides(database, options.TimeProvider);
        ModuleHistory = new SqliteModuleHistory(database, options.TimeProvider);
        Work = new SqliteWorkStore(database);
        TemporaryWork = new SqliteWorkStore(_temporary, "m");
        Kept = new KeptFiles(options.KeptFolder ?? KeptFolderBeside(database.Path));
    }

    /// <summary>
    ///     The schema of the application database. To change it, add a migration with the next version at the
    ///     end of this list; never edit one that has shipped.
    /// </summary>
    public static DatabaseSchema Schema
    {
        get;
    } = new(ApplicationId,
    [
        Migration.FromSql(1, "state, console history and module overrides",
            SqliteStateStore.TableSql + SqliteConsoleHistory.TableSql + SqliteModuleOverrides.TablesSql),
        Migration.FromSql(2, "queued jobs", SqliteWorkStore.TablesSql),
        ModuleHistoryMigration.AsVersion(3)
    ]);

    /// <summary>
    ///     Next to the executable, wherever the program was started from.
    /// </summary>
    public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, DefaultFileName);

    /// <summary>
    ///     The underlying database, for the host and for tests. Modules do not get this.
    /// </summary>
    public SqliteDatabase Database
    {
        get;
    }

    /// <summary>What survives when this program ends unexpectedly. Files and not rows, because they are large and are written on other threads.</summary>
    public KeptFiles Kept
    {
        get;
    }

    public IStateStore State
    {
        get;
    }

    public IConsoleHistory ConsoleHistory
    {
        get;
    }

    public IModuleOverrides ModuleOverrides
    {
        get;
    }

    public IModuleHistory ModuleHistory
    {
        get;
    }

    public IWorkStore Work
    {
        get;
    }

    public IWorkStore TemporaryWork
    {
        get;
    }

    /// <summary>
    ///     Opens the application database, creating or upgrading it as needed.
    /// </summary>
    /// <param name="path">Where the file lives. Null means <see cref="DefaultPath" />.</param>
    /// <exception cref="StorageException">See <see cref="SqliteDatabase.Open" />.</exception>
    /// <exception cref="SqliteException">The file is not a SQLite database, or cannot be opened.</exception>
    public static ApplicationDatabase Open(string? path = null, ApplicationDatabaseOptions? options = null)
    {
        options ??= new ApplicationDatabaseOptions();

        // Checked before the file is touched, so a bad option cannot leave an open database behind.
        ArgumentOutOfRangeException.ThrowIfLessThan(options.ConsoleHistoryCapacity, 1);

        var database = SqliteDatabase.Open(path ?? DefaultPath, Schema);
        return new ApplicationDatabase(database, options);
    }

    /// <summary>
    ///     Like <see cref="Open" />, but a file that is not a readable SQLite database does not stop the program:
    ///     it is renamed to <c>name.corrupt-&lt;time&gt;</c> and a fresh database takes its place. This is the
    ///     call the host should use, because the editor must start even when its state file is damaged, and
    ///     everything in it can be rebuilt.
    /// </summary>
    /// <remarks>
    ///     Only damage is recovered from. A file written by a newer Fluint, or one that is some other kind of
    ///     database, still throws <see cref="StorageException" />: those files are fine, just not ours to replace.
    ///     Never use this pattern for project files; a user's work must not be swapped for an empty file.
    /// </remarks>
    /// <param name="onRecovered">Called with the path the damaged file was moved to.</param>
    public static ApplicationDatabase OpenOrRecover(string? path, Action<string> onRecovered,
        ApplicationDatabaseOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(onRecovered);

        try
        {
            return Open(path, options);
        }
        catch (SqliteException exception) when (IsDamage(exception))
        {
            var fullPath = Path.GetFullPath(path ?? DefaultPath);
            var stamp = (options?.TimeProvider ?? TimeProvider.System).GetUtcNow()
                .ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var aside = $"{fullPath}.corrupt-{stamp}";

            File.Move(fullPath, aside, overwrite: true);

            // The write-ahead log and its index belong to the damaged file; keep them with it.
            foreach (var suffix in (string[])["-wal", "-shm"])
            {
                if (File.Exists(fullPath + suffix))
                {
                    File.Move(fullPath + suffix, aside + suffix, overwrite: true);
                }
            }

            onRecovered(aside);
            return Open(path, options);
        }
    }

    /// <summary>
    ///     What a Fluint executable calls at startup. Like <see cref="OpenOrRecover" />, plus two cases that
    ///     only a host has: with <c>--safe-mode</c>, a database that cannot be opened at all (for example one
    ///     written by a newer Fluint) is replaced by an empty temporary one for this run, and the process that
    ///     tries a new module version (<c>--trial</c>) never sees the real database.
    /// </summary>
    public static ApplicationDatabase OpenForHost(string[] commandLineArguments, Action<string> warn)
    {
        ArgumentNullException.ThrowIfNull(warn);

        if (HotSwapOptions.IsTrial(commandLineArguments))
        {
            return OpenTemporary();
        }

        try
        {
            return OpenOrRecover(null, aside => warn(
                $"The state database was damaged and has been replaced by an empty one. The old file was kept as \"{aside}\"."));
        }
        catch (Exception exception) when (HotSwapOptions.IsSafeMode(commandLineArguments)
                                          && exception is StorageException or SqliteException or IOException
                                              or UnauthorizedAccessException)
        {
            warn($"Safe mode: the state database could not be opened, so nothing is remembered in this run. {exception.Message}");
            return OpenTemporary(KeptFolderBeside(DefaultPath)); // Unsaved work is safe also then.
        }

        static ApplicationDatabase OpenTemporary(string? kept = null)
        {
            var folder = Directory.CreateTempSubdirectory("fluint-state-").FullName;
            var storage = Open(Path.Combine(folder, DefaultFileName), new ApplicationDatabaseOptions { KeptFolder = kept });
            storage._temporaryFolder = folder;

            // A trial ends with Environment.Exit, which runs no "using" and no "finally".
            AppDomain.CurrentDomain.ProcessExit += (_, _) => storage.Dispose();
            return storage;
        }
    }

    /// <summary>
    ///     Hands this open database to the module container, under the contracts modules may ask for.
    ///     Pass it to <c>InstanceManager</c> as <c>configureServices: storage.RegisterWith</c>.
    /// </summary>
    /// <remarks>
    ///     The host still owns the database: the container never disposes an instance it was given, so the
    ///     host disposes it after the runtimes have stopped.
    /// </remarks>
    public void RegisterWith(ModuleCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddInstance<IApplicationStorage>(this);
        services.AddInstance<IStorageInspector>(this);
        services.AddInstance<IKeptFiles>(Kept);
    }

    string IStorageInspector.Path => Database.Path;

    StorageQueryResult IStorageInspector.Query(string sql, int maxRows)
    {
        return Database.Inspect(sql, maxRows);
    }

    public void Dispose()
    {
        Kept.Dispose();
        _temporary.Dispose();
        Database.Dispose();

        if (Interlocked.Exchange(ref _temporaryFolder, null) is { } folder)
        {
            Directory.Delete(folder, true);
        }
    }

    private static string KeptFolderBeside(string database)
    {
        return Path.Combine(Path.GetDirectoryName(Path.GetFullPath(database))!, KeptFiles.FolderName);
    }

    private static bool IsDamage(SqliteException exception)
    {
        const int sqliteCorrupt = 11; // SQLITE_CORRUPT: "database disk image is malformed"
        const int sqliteNotADatabase = 26; // SQLITE_NOTADB: "file is not a database"

        return exception.SqliteErrorCode is sqliteCorrupt or sqliteNotADatabase;
    }
}
