using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Fluint.Storage.Tests;

/// <summary>
///     The generic layer: open any path with any schema, migrate it, and read and write safely.
/// </summary>
public class SqliteDatabaseTests
{
    private const int TestApplicationId = 0x54455354; // "TEST"

    private static readonly Migration CreateNotes = Migration.FromSql(1, "create notes",
        "CREATE TABLE notes (id INTEGER PRIMARY KEY, body TEXT NOT NULL) STRICT;");

    private static readonly Migration AddLength = new(2, "add notes.length", connection =>
    {
        connection.Execute("ALTER TABLE notes ADD COLUMN length INTEGER NOT NULL DEFAULT 0");
        connection.Execute("UPDATE notes SET length = length(body)");
    });

    private static DatabaseSchema Schema(params Migration[] migrations)
    {
        return new DatabaseSchema(TestApplicationId, migrations);
    }

    [Fact]
    public void Open_CreatesFileAndMissingFolders_AtLatestVersion()
    {
        using var temp = new TempDirectory();
        var path = Path.Combine(temp.Path, "nested", "deeper", "test.db");

        using var database = SqliteDatabase.Open(path, Schema(CreateNotes, AddLength));

        Assert.True(File.Exists(path));
        Assert.Equal(path, database.Path);
        Assert.Equal(2, database.SchemaVersion);
        Assert.True(database.TableExists("notes"));
        Assert.Equal(2, database.Read(c => c.Scalar<int>("PRAGMA user_version")));
        Assert.Equal(TestApplicationId, database.Read(c => c.Scalar<int>("PRAGMA application_id")));
    }

    [Fact]
    public void Open_TurnsOnWalAndForeignKeys()
    {
        using var temp = new TempDirectory();
        using var database = SqliteDatabase.Open(temp.File("test.db"), Schema(CreateNotes));

        Assert.Equal("wal", database.Read(c => c.Scalar<string>("PRAGMA journal_mode")));
        Assert.Equal(1, database.Read(c => c.Scalar<int>("PRAGMA foreign_keys")));
        Assert.Equal(1, database.Write(c => c.Scalar<int>("PRAGMA foreign_keys")));
    }

    [Fact]
    public void ForeignKeys_RejectARowWhoseParentDoesNotExist()
    {
        using var temp = new TempDirectory();
        var schema = Schema(Migration.FromSql(1, "parent and child",
            """
            CREATE TABLE parent (id INTEGER PRIMARY KEY) STRICT;
            CREATE TABLE child (
                id        INTEGER PRIMARY KEY,
                parent_id INTEGER NOT NULL REFERENCES parent (id) ON DELETE CASCADE
            ) STRICT;
            """));
        using var database = SqliteDatabase.Open(temp.File("test.db"), schema);

        Assert.Throws<SqliteException>(() =>
            database.Write(c => c.Execute("INSERT INTO child (parent_id) VALUES (42)")));

        database.Write(c =>
        {
            c.Execute("INSERT INTO parent (id) VALUES (42)");
            c.Execute("INSERT INTO child (parent_id) VALUES (42)");
        });
        database.Write(c => c.Execute("DELETE FROM parent WHERE id = 42"));

        Assert.Equal(0, database.Read(c => c.Scalar<int>("SELECT COUNT(*) FROM child")));
    }

    [Fact]
    public void Migration_FromAnOlderVersion_UpgradesAndKeepsTheData()
    {
        using var temp = new TempDirectory();
        var path = temp.File("test.db");

        // A file as an older build of the program left it: version 1 only.
        using (var old = SqliteDatabase.Open(path, Schema(CreateNotes)))
        {
            Assert.Equal(1, old.SchemaVersion);
            old.Write(c => c.Execute("INSERT INTO notes (body) VALUES ('hello'), ('fluint')"));
        }

        // The newer build knows one more migration.
        using var upgraded = SqliteDatabase.Open(path, Schema(CreateNotes, AddLength));

        Assert.Equal(2, upgraded.SchemaVersion);
        Assert.Equal(2, upgraded.Read(c => c.Scalar<int>("SELECT COUNT(*) FROM notes")));
        Assert.Equal(5, upgraded.Read(c => c.Scalar<int>("SELECT length FROM notes WHERE body = 'hello'")));
        Assert.Equal(6, upgraded.Read(c => c.Scalar<int>("SELECT length FROM notes WHERE body = 'fluint'")));
    }

    [Fact]
    public void Migration_RunAgain_IsANoOp()
    {
        using var temp = new TempDirectory();
        var path = temp.File("test.db");
        var timesApplied = 0;

        var schema = Schema(CreateNotes, new Migration(2, "seed one row", connection =>
        {
            timesApplied++;
            connection.Execute("INSERT INTO notes (body) VALUES ('seeded')");
        }));

        for (var run = 0; run < 3; run++)
        {
            using var database = SqliteDatabase.Open(path, schema);
            Assert.Equal(2, database.SchemaVersion);
            Assert.Equal(1, database.Read(c => c.Scalar<int>("SELECT COUNT(*) FROM notes")));
        }

        Assert.Equal(1, timesApplied);
    }

    [Fact]
    public void Migration_ThatFails_LeavesTheFileExactlyAsItWas()
    {
        using var temp = new TempDirectory();
        var path = temp.File("test.db");

        using (var old = SqliteDatabase.Open(path, Schema(CreateNotes)))
        {
            old.Write(c => c.Execute("INSERT INTO notes (body) VALUES ('keep me')"));
        }

        var broken = Schema(
            CreateNotes,
            Migration.FromSql(2, "fine on its own", "CREATE TABLE extra (id INTEGER PRIMARY KEY) STRICT;"),
            new Migration(3, "always fails", connection =>
            {
                connection.Execute("DELETE FROM notes");
                throw new InvalidOperationException("boom");
            }));

        var exception = Assert.Throws<StorageException>(() => SqliteDatabase.Open(path, broken));
        Assert.Contains("always fails", exception.Message);
        Assert.IsType<InvalidOperationException>(exception.InnerException);

        // Migration 2 succeeded, but it was in the same transaction as 3, so it is gone too.
        using var database = SqliteDatabase.Open(path, Schema(CreateNotes));
        Assert.Equal(1, database.SchemaVersion);
        Assert.False(database.TableExists("extra"));
        Assert.Equal("keep me", database.Read(c => c.Scalar<string>("SELECT body FROM notes")));
    }

    [Fact]
    public void Open_RefusesAFileWrittenByANewerVersion()
    {
        using var temp = new TempDirectory();
        var path = temp.File("test.db");

        SqliteDatabase.Open(path, Schema(CreateNotes, AddLength)).Dispose();

        var exception = Assert.Throws<StorageException>(() => SqliteDatabase.Open(path, Schema(CreateNotes)));
        Assert.Contains("newer", exception.Message);
    }

    [Fact]
    public void Open_RefusesAnotherKindOfDatabaseFile()
    {
        using var temp = new TempDirectory();
        var path = temp.File("test.db");

        SqliteDatabase.Open(path, Schema(CreateNotes)).Dispose();

        var otherKind = new DatabaseSchema(0x4F544852, [CreateNotes]); // "OTHR"
        Assert.Throws<StorageException>(() => SqliteDatabase.Open(path, otherKind));
    }

    [Fact]
    public void Open_RefusesASqliteFileThatFluintDidNotCreate()
    {
        using var temp = new TempDirectory();
        var path = temp.File("foreign.db");

        // Somebody else's database: tables, but no application id and no schema version.
        var connectionString = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString();
        using (var connection = new SqliteConnection(connectionString))
        {
            connection.Open();
            connection.Execute("CREATE TABLE theirs (id INTEGER PRIMARY KEY)");
        }

        Assert.Throws<StorageException>(() => SqliteDatabase.Open(path, Schema(CreateNotes)));

        using var check = new SqliteConnection(connectionString);
        check.Open();
        Assert.Equal(0, check.Scalar<int>("SELECT COUNT(*) FROM sqlite_schema WHERE name = 'notes'"));
    }

    [Theory]
    [InlineData(new[] { 2 })]
    [InlineData(new[] { 1, 3 })]
    [InlineData(new[] { 1, 1 })]
    public void Schema_RejectsVersionsThatAreNotOneTwoThree(int[] versions)
    {
        var migrations = Array.ConvertAll(versions, version =>
            Migration.FromSql(version, $"v{version}", "SELECT 1"));

        Assert.Throws<ArgumentException>(() => new DatabaseSchema(TestApplicationId, migrations));
    }

    [Fact]
    public void Schema_SortsMigrationsByVersion()
    {
        var schema = Schema(AddLength, CreateNotes);

        Assert.Equal(2, schema.LatestVersion);
        Assert.Equal("create notes", schema.Migrations[0].Name);
    }

    [Fact]
    public void Write_ThatThrows_SavesNothing()
    {
        using var temp = new TempDirectory();
        using var database = SqliteDatabase.Open(temp.File("test.db"), Schema(CreateNotes));

        Assert.Throws<InvalidOperationException>(() => database.Write(c =>
        {
            c.Execute("INSERT INTO notes (body) VALUES ('first')");
            c.Execute("INSERT INTO notes (body) VALUES ('second')");
            throw new InvalidOperationException("changed my mind");
        }));

        Assert.Equal(0, database.Read(c => c.Scalar<int>("SELECT COUNT(*) FROM notes")));
    }

    [Fact]
    public void Write_InsideWrite_FailsAtOnceInsteadOfHanging()
    {
        using var temp = new TempDirectory();
        using var database = SqliteDatabase.Open(temp.File("test.db"), Schema(CreateNotes));

        Assert.Throws<InvalidOperationException>(() => database.Write(_ =>
        {
            database.Write(c => c.Execute("INSERT INTO notes (body) VALUES ('nested')"));
        }));
    }

    [Fact]
    public void ConcurrentWriters_OnTwoThreads_LoseNothing()
    {
        using var temp = new TempDirectory();
        using var database = SqliteDatabase.Open(temp.File("test.db"), Schema(CreateNotes));

        const int perThread = 250;

        void Writer(string name)
        {
            for (var i = 0; i < perThread; i++)
            {
                var body = $"{name}-{i}";
                database.Write(c => c.Execute("INSERT INTO notes (body) VALUES ($body)", ("$body", body)));
            }
        }

        Threads.RunTogether(() => Writer("ui"), () => Writer("repl"));

        Assert.Equal(perThread * 2, database.Read(c => c.Scalar<int>("SELECT COUNT(*) FROM notes")));
        Assert.Equal(perThread, database.Read(c => c.Scalar<int>("SELECT COUNT(*) FROM notes WHERE body LIKE 'ui-%'")));
        Assert.Equal(perThread * 2, database.Read(c => c.Scalar<int>("SELECT COUNT(DISTINCT body) FROM notes")));
    }

    [Fact]
    public void ReaderKeepsWorking_WhileAnotherThreadIsInTheMiddleOfAWrite()
    {
        using var temp = new TempDirectory();
        using var database = SqliteDatabase.Open(temp.File("test.db"), Schema(CreateNotes));
        database.Write(c => c.Execute("INSERT INTO notes (body) VALUES ('committed')"));

        using var writerIsInside = new ManualResetEventSlim();
        using var readerIsDone = new ManualResetEventSlim();

        Threads.RunTogether(
            () => database.Write(c =>
            {
                c.Execute("INSERT INTO notes (body) VALUES ('not committed yet')");
                writerIsInside.Set();
                Assert.True(readerIsDone.Wait(Patient.Limit));
            }),
            () =>
            {
                try
                {
                    Assert.True(writerIsInside.Wait(Patient.Limit));

                    // The write transaction is open and holds an uncommitted row. In WAL mode the reader is
                    // not blocked, and sees the database as it was at the last commit.
                    Assert.Equal(1, database.Read(c => c.Scalar<int>("SELECT COUNT(*) FROM notes")));
                }
                finally
                {
                    readerIsDone.Set();
                }
            });

        Assert.Equal(2, database.Read(c => c.Scalar<int>("SELECT COUNT(*) FROM notes")));
    }

    [Fact]
    public void TwoOpenHandlesOnOneFile_AsTwoProcessesWouldBe_BothWrite()
    {
        using var temp = new TempDirectory();
        var path = temp.File("test.db");

        // Each SqliteDatabase has its own in-process lock, so these two only have SQLite's file lock between
        // them, which is the situation when the editor and the standalone SDK run at the same time.
        using var first = SqliteDatabase.Open(path, Schema(CreateNotes));
        using var second = SqliteDatabase.Open(path, Schema(CreateNotes));

        const int perHandle = 20;

        void Writer(SqliteDatabase database, string name)
        {
            for (var i = 0; i < perHandle; i++)
            {
                database.Write(c => c.Execute("INSERT INTO notes (body) VALUES ($body)", ("$body", name)));
            }
        }

        Threads.RunTogether(() => Writer(first, "first"), () => Writer(second, "second"));

        Assert.Equal(perHandle * 2, first.Read(c => c.Scalar<int>("SELECT COUNT(*) FROM notes")));
    }

    [Fact]
    public void Dispose_ReleasesTheFile_AndFurtherUseThrows()
    {
        using var temp = new TempDirectory();
        var path = temp.File("test.db");

        var database = SqliteDatabase.Open(path, Schema(CreateNotes));
        database.Write(c => c.Execute("INSERT INTO notes (body) VALUES ('x')"));
        database.Dispose();
        database.Dispose();

        Assert.Throws<ObjectDisposedException>(() => database.Read(c => c.Scalar<int>("SELECT 1")));
        Assert.Throws<ObjectDisposedException>(() => database.Write(c => c.Execute("SELECT 1")));

        // The last connection merged the write-ahead log into the main file and removed it.
        Assert.False(File.Exists(path + "-wal"));
        File.Delete(path);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task Dispose_WaitsForAReadOnAnotherThread_SoTheFolderCanBeDeletedAtOnce()
    {
        using var temp = new TempDirectory();
        var path = temp.File("inner/test.db");
        var database = SqliteDatabase.Open(path, Schema(CreateNotes));
        using var reading = new ManualResetEventSlim();
        using var mayFinish = new ManualResetEventSlim();

        var read = Task.Run(() => database.Read(connection =>
        {
            reading.Set();
            mayFinish.Wait();
            return connection.Scalar<int>("SELECT COUNT(*) FROM notes");
        }));
        reading.Wait();

        var dispose = Task.Run(database.Dispose);
        // From the moment it is being closed nobody new gets in, although the read is not done yet.
        Assert.True(SpinWait.SpinUntil(() => IsClosed(database), TimeSpan.FromSeconds(30)));
        Assert.False(dispose.IsCompleted);

        mayFinish.Set();
        await dispose;
        Directory.Delete(Path.GetDirectoryName(path)!, true);
        Assert.Equal(0, await read);
    }

    private static bool IsClosed(SqliteDatabase database)
    {
        try
        {
            database.Read(connection => connection.Scalar<int>("SELECT 1"));
            return false;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
    }
}
