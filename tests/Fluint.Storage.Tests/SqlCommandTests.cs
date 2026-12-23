using System;
using System.IO;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.SDK;
using Fluint.Layer.Storage;
using Fluint.SDK.Lambdas.Base;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Fluint.Storage.Tests;

// These tests replace Console.Out for a moment, which is shared by the whole process.
[CollectionDefinition(nameof(ConsoleCollection), DisableParallelization = true)]
public class ConsoleCollection;

/// <summary>
///     The read-only inspector, and the console's <c>sql</c> command on top of it, wired the way the hosts do
///     it: a real database, registered with a real container, the command built by that container.
/// </summary>
[Collection(nameof(ConsoleCollection))]
public class SqlCommandTests
{
    private static IStorageInspector Inspector(ApplicationDatabase storage)
    {
        return storage;
    }

    private static ModulePacket PacketFor(ApplicationDatabase? storage)
    {
        var services = new ModuleCollection();
        services.AddInstanced<Sql>();
        storage?.RegisterWith(services);
        return services.GenerateModulePacket(null);
    }

    private static (LambdaObject Result, string Output) RunSql(ModulePacket packet, string line)
    {
        // The same splitting the console does: on spaces.
        var args = line.Length == 0 ? [] : line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var command = Assert.Single(packet.GetInstances<ILambda>(), lambda => lambda.Command == "sql");

        var original = Console.Out;
        using var captured = new StringWriter();
        Console.SetOut(captured);
        try
        {
            return (command.Run(args), captured.ToString());
        }
        finally
        {
            Console.SetOut(original);
        }
    }

    // ---- the inspector ----

    [Fact]
    public void Query_ReturnsColumnsAndTypedValues()
    {
        using var temp = new TempDirectory();
        using var storage = ApplicationDatabase.Open(temp.File("app.db"));

        var result = Inspector(storage).Query(
            "SELECT 42 AS whole, 1.5 AS fraction, 'text' AS words, NULL AS missing, x'CAFE' AS bytes", 10);

        Assert.Equal(["whole", "fraction", "words", "missing", "bytes"], result.Columns);
        var row = Assert.Single(result.Rows);
        Assert.Equal(42L, row[0]);
        Assert.Equal(1.5, row[1]);
        Assert.Equal("text", row[2]);
        Assert.Null(row[3]);
        Assert.Equal(new byte[] { 0xCA, 0xFE }, row[4]);
        Assert.False(result.Truncated);
        Assert.Equal(storage.Database.Path, Inspector(storage).Path);
    }

    [Fact]
    public void Query_SeesWhatTheStoresWrote()
    {
        using var temp = new TempDirectory();
        using var storage = ApplicationDatabase.Open(temp.File("app.db"));

        storage.State.Set("editor", "zoom", 150);
        storage.ConsoleHistory.Append("help");

        var state = Inspector(storage).Query("SELECT scope, key, value FROM state", 10);
        Assert.Equal(["editor", "zoom", "150"], Assert.Single(state.Rows));

        var history = Inspector(storage).Query("SELECT command FROM console_history", 10);
        Assert.Equal(["help"], Assert.Single(history.Rows));
    }

    [Fact]
    public void Query_StopsAtTheRowLimit_AndSaysSo()
    {
        using var temp = new TempDirectory();
        using var storage = ApplicationDatabase.Open(temp.File("app.db"));

        for (var i = 0; i < 5; i++)
        {
            storage.ConsoleHistory.Append($"command {i}");
        }

        var limited = Inspector(storage).Query("SELECT command FROM console_history ORDER BY id", 3);
        Assert.Equal(3, limited.Rows.Count);
        Assert.True(limited.Truncated);
        Assert.Equal("command 0", limited.Rows[0][0]);

        var exact = Inspector(storage).Query("SELECT command FROM console_history", 5);
        Assert.Equal(5, exact.Rows.Count);
        Assert.False(exact.Truncated);
    }

    [Theory]
    [InlineData("INSERT INTO state (scope, key, value, updated_at) VALUES ('s', 'k', '1', 'now')")]
    [InlineData("UPDATE state SET value = '0'")]
    [InlineData("DELETE FROM state")]
    [InlineData("DROP TABLE state")]
    [InlineData("CREATE TABLE sneaky (id INTEGER PRIMARY KEY)")]
    [InlineData("PRAGMA user_version = 99")]
    // Turning off SQLite's "query only" switch does not help: the file itself was opened read-only.
    [InlineData("PRAGMA query_only = OFF; DELETE FROM state")]
    [InlineData("SELECT 1; DELETE FROM state")]
    public void Query_CannotChangeTheDatabase(string sql)
    {
        using var temp = new TempDirectory();
        using var storage = ApplicationDatabase.Open(temp.File("app.db"));
        storage.State.Set("editor", "zoom", 150);

        try
        {
            Inspector(storage).Query(sql, 10);
        }
        catch (StorageException)
        {
            // The usual outcome. Whether or not the attempt is reported, the checks below are what matter:
            // nothing changed.
        }

        Assert.Equal(150, storage.State.Get("editor", "zoom", 0));
        Assert.Equal(1, storage.Database.Read(c => c.Scalar<int>("SELECT COUNT(*) FROM state")));
        Assert.False(storage.Database.TableExists("sneaky"));
        Assert.Equal(ApplicationDatabase.Schema.LatestVersion,
            storage.Database.Read(c => c.Scalar<int>("PRAGMA user_version")));
        Assert.Equal("wal", storage.Database.Read(c => c.Scalar<string>("PRAGMA journal_mode")));
    }

    [Fact]
    public void Query_AWriteIsReportedInPlainWords()
    {
        using var temp = new TempDirectory();
        using var storage = ApplicationDatabase.Open(temp.File("app.db"));

        var exception = Assert.Throws<StorageException>(() => Inspector(storage).Query("DELETE FROM state", 10));
        Assert.Contains("can only read", exception.Message);
    }

    [Fact]
    public void Query_CannotCreateOrFillAnotherFileThroughAttach()
    {
        using var temp = new TempDirectory();
        using var storage = ApplicationDatabase.Open(temp.File("app.db"));
        var other = temp.File("other.db");

        Assert.ThrowsAny<Exception>(() => Inspector(storage).Query(
            $"ATTACH DATABASE '{other}' AS other; CREATE TABLE other.t (id INTEGER PRIMARY KEY)", 10));

        Assert.False(File.Exists(other) && new FileInfo(other).Length > 0);
    }

    [Fact]
    public void Query_WithBrokenSql_ThrowsAndTheDatabaseStillWorks()
    {
        using var temp = new TempDirectory();
        using var storage = ApplicationDatabase.Open(temp.File("app.db"));

        Assert.Throws<SqliteException>(() => Inspector(storage).Query("SELEKT * FORM state", 10));
        Assert.Throws<SqliteException>(() => Inspector(storage).Query("SELECT * FROM no_such_table", 10));

        storage.State.Set("editor", "still", "fine");
        Assert.Single(Inspector(storage).Query("SELECT * FROM state", 10).Rows);
    }

    [Fact]
    public void Query_DoesNotBlockAWriter_AndAWriterDoesNotBlockIt()
    {
        using var temp = new TempDirectory();
        using var storage = ApplicationDatabase.Open(temp.File("app.db"));

        Threads.RunTogether(
            () =>
            {
                for (var i = 0; i < 100; i++)
                {
                    storage.ConsoleHistory.Append($"command {i}");
                }
            },
            () =>
            {
                for (var i = 0; i < 100; i++)
                {
                    Assert.Single(Inspector(storage).Query("SELECT COUNT(*) FROM console_history", 10).Rows);
                }
            });

        Assert.Equal(100L, Inspector(storage).Query("SELECT COUNT(*) FROM console_history", 10).Rows[0][0]);
    }

    // ---- the host hands the database to the container ----

    [Fact]
    public void RegisterWith_MakesTheOpenDatabaseAvailableToModules()
    {
        using var temp = new TempDirectory();
        using var storage = ApplicationDatabase.Open(temp.File("app.db"));
        var packet = PacketFor(storage);

        Assert.Same(storage, packet.Resolve<IApplicationStorage>());
        Assert.Same(storage, packet.Resolve<IStorageInspector>());

        // The container did not create the database, so it does not close it either. The host does.
        packet.Dispose();
        storage.State.Set("editor", "after", true);
        Assert.True(storage.State.Get("editor", "after", false));
    }

    // ---- the console command ----

    [Fact]
    public void Sql_WithNoArguments_ListsTheTables()
    {
        using var temp = new TempDirectory();
        using var storage = ApplicationDatabase.Open(temp.File("app.db"));
        using var packet = PacketFor(storage);

        var (result, output) = RunSql(packet, "");

        Assert.Equal(LambdaStatus.Success, result.Status);
        Assert.Contains(storage.Database.Path, output);
        foreach (var table in (string[])
                 [
                     "state", "console_history", "module_disabled_assembly", "module_preferred_implementation",
                     "work_item", "work_log", "work_paused_queue", "work_schedule"
                 ])
        {
            Assert.Contains(table, output);
        }

        Assert.Contains("8 rows", output);
    }

    [Fact]
    public void Sql_PrintsTheRowsAsATable()
    {
        using var temp = new TempDirectory();
        using var storage = ApplicationDatabase.Open(temp.File("app.db"));
        using var packet = PacketFor(storage);

        storage.State.Set("editor", "lastProject", "castle.fluint");
        storage.State.Set("editor", "zoom", 150);

        var (result, output) = RunSql(packet, "select key, value from state where scope = 'editor' order by key");

        Assert.Equal(LambdaStatus.Success, result.Status);

        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Matches(@"^\|\s*key\s*\|\s*value\s*\|$", lines[0]);
        Assert.Matches(@"^\|\s*lastProject\s*\|\s*""castle\.fluint""\s*\|$", lines[2]);
        Assert.Matches(@"^\|\s*zoom\s*\|\s*150\s*\|$", lines[3]);
        Assert.Equal("2 rows", lines[4]);
    }

    [Fact]
    public void Sql_RefusesToWrite_AndReportsFailure()
    {
        using var temp = new TempDirectory();
        using var storage = ApplicationDatabase.Open(temp.File("app.db"));
        using var packet = PacketFor(storage);
        storage.ConsoleHistory.Append("keep me");

        // In the console the parser catches this and prints the message in red; here it reaches the test.
        Assert.Throws<StorageException>(() => RunSql(packet, "delete from console_history"));

        Assert.Equal(["keep me"], storage.ConsoleHistory.Last(10));
    }

    [Fact]
    public void Sql_InAHostWithoutADatabase_SaysSo_AndDoesNotBreakTheOtherCommands()
    {
        using var packet = PacketFor(null);

        var (result, _) = RunSql(packet, "select 1");

        Assert.Equal(LambdaStatus.Failure, result.Status);
        Assert.Contains("did not open an application database", (string)result.Data);
    }

    [Fact]
    public void Format_ShowsNullsBlobsLongValuesAndTruncation()
    {
        var longText = new string('a', 500);
        var result = new StorageQueryResult(
            ["n", "b", "long", "multi"],
            [[null!, new byte[] { 1, 2, 3 }, longText, "line one\nline two"]],
            Truncated: true);

        var text = Sql.Format(result);

        Assert.Contains("NULL", text);
        Assert.Contains("<blob, 3 bytes>", text);
        Assert.Contains(new string('a', 79) + "…", text);
        Assert.DoesNotContain(new string('a', 80), text);
        Assert.Contains("line one line two", text);
        Assert.Contains("there are more", text);

        Assert.Equal("The statement returned no table.", Sql.Format(new StorageQueryResult([], [], false)));
        Assert.EndsWith("0 rows", Sql.Format(new StorageQueryResult(["empty"], [], false)));
    }
}
