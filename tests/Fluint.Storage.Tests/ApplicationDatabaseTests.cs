using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Fluint.Layer.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Fluint.Storage.Tests;

/// <summary>
///     The application database: its schema and the three stores modules see through
///     <see cref="IApplicationStorage" />.
/// </summary>
public class ApplicationDatabaseTests
{
    private static readonly DateTimeOffset Morning = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

    public enum Dock
    {
        Left,
        Right,
        Floating
    }

    public sealed record PanelLayout(string Panel, Dock Dock, float Width, bool Visible);

    public sealed record WindowLayout(int Width, int Height, List<PanelLayout> Panels);

    public struct Point
    {
        public float X;
        public float Y;
    }

    // ---- creation ----

    [Fact]
    public void Open_CreatesAFreshDatabaseWithEveryTable()
    {
        using var temp = new TempDirectory();
        var path = temp.File(ApplicationDatabase.DefaultFileName);

        using var storage = ApplicationDatabase.Open(path);

        Assert.True(File.Exists(path));
        Assert.Equal(ApplicationDatabase.Schema.LatestVersion, storage.Database.SchemaVersion);
        Assert.Equal(ApplicationDatabase.ApplicationId,
            storage.Database.Read(c => c.Scalar<int>("PRAGMA application_id")));

        foreach (var table in (string[])
                 ["state", "console_history", "module_disabled_assembly", "module_preferred_implementation"])
        {
            Assert.True(storage.Database.TableExists(table), table);
        }

        Assert.Empty(storage.State.Keys("anything"));
        Assert.Equal(0, storage.ConsoleHistory.Count());
        Assert.Empty(storage.ModuleOverrides.Snapshot().DisabledAssemblies);
    }

    [Fact]
    public void DefaultPath_IsNextToTheExecutable_NotInTheWorkingDirectory()
    {
        Assert.True(Path.IsPathRooted(ApplicationDatabase.DefaultPath));
        Assert.Equal(
            Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar),
            Path.GetDirectoryName(ApplicationDatabase.DefaultPath));
    }

    [Fact]
    public void Open_Twice_KeepsWhatWasStored()
    {
        using var temp = new TempDirectory();
        var path = temp.File("app.db");

        using (var first = ApplicationDatabase.Open(path))
        {
            first.State.Set("editor", "lastProject", "castle.fluint");
            first.ConsoleHistory.Append("help");
            first.ModuleOverrides.SetAssemblyDisabled("Fluint.Networking.Base", true);
            first.ModuleOverrides.SetPreferredImplementation("Fluint.Layer.Diagnostics.ILogger", "My.Logger");
        }

        using var second = ApplicationDatabase.Open(path);

        Assert.Equal("castle.fluint", second.State.Get("editor", "lastProject", ""));
        Assert.Equal(["help"], second.ConsoleHistory.Last(10));
        Assert.True(second.ModuleOverrides.IsAssemblyDisabled("Fluint.Networking.Base"));
        Assert.Equal("My.Logger", second.ModuleOverrides.GetPreferredImplementation("Fluint.Layer.Diagnostics.ILogger"));
    }

    [Fact]
    public void Open_AddsTheJobTablesToADatabaseFromBeforeTheyExisted()
    {
        using var temp = new TempDirectory();
        var path = temp.File("app.db");
        var before = new DatabaseSchema(ApplicationDatabase.ApplicationId, ApplicationDatabase.Schema.Migrations.Take(1));

        using (var old = SqliteDatabase.Open(path, before))
        {
            Assert.False(old.TableExists("work_item"));
            new SqliteStateStore(old).Set("editor", "zoom", 150);
        }

        using var storage = ApplicationDatabase.Open(path);

        Assert.True(storage.Database.TableExists("work_item"));
        Assert.Equal(150, storage.State.Get("editor", "zoom", 0));
        Assert.Empty(storage.Work.Active());
    }

    [Fact]
    public void Open_RejectsABadCapacityBeforeTouchingTheDisk()
    {
        using var temp = new TempDirectory();
        var path = temp.File("app.db");

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ApplicationDatabase.Open(path, new ApplicationDatabaseOptions { ConsoleHistoryCapacity = 0 }));
        Assert.False(File.Exists(path));
    }

    // ---- key/value state ----

    [Fact]
    public void State_RoundTripsTypedValues()
    {
        using var temp = new TempDirectory();
        using var storage = ApplicationDatabase.Open(temp.File("app.db"));
        var state = storage.State;

        state.Set("types", "int", 42);
        state.Set("types", "double", 0.1);
        state.Set("types", "bool", true);
        state.Set("types", "string", "héllo \"quoted\" '; DROP TABLE state; --");
        state.Set("types", "list", new List<string> { "a.fluint", "b.fluint" });
        state.Set("types", "dictionary", new Dictionary<string, int> { ["one"] = 1, ["two"] = 2 });
        state.Set("types", "struct", new Point { X = 1.5f, Y = -2f });
        state.Set("types", "enum", Dock.Floating);
        state.Set<string?>("types", "null", null);

        var layout = new WindowLayout(1920, 1080,
        [
            new PanelLayout("Toolbox", Dock.Left, 240.5f, true),
            new PanelLayout("Inspector", Dock.Right, 320f, false)
        ]);
        state.Set("types", "record", layout);

        Assert.Equal(42, state.Get("types", "int", 0));
        Assert.Equal(0.1, state.Get("types", "double", 0d));
        Assert.True(state.Get("types", "bool", false));
        Assert.Equal("héllo \"quoted\" '; DROP TABLE state; --", state.Get("types", "string", ""));
        Assert.Equal(["a.fluint", "b.fluint"], state.Get("types", "list", new List<string>()));
        Assert.Equal(2, state.Get("types", "dictionary", new Dictionary<string, int>())["two"]);
        Assert.Equal(Dock.Floating, state.Get("types", "enum", Dock.Left));

        var point = state.Get("types", "struct", default(Point));
        Assert.Equal(1.5f, point.X);
        Assert.Equal(-2f, point.Y);

        Assert.True(state.TryGet<string?>("types", "null", out var nothing));
        Assert.Null(nothing);

        Assert.True(state.TryGet<WindowLayout>("types", "record", out var read));
        Assert.Equal(1920, read.Width);
        Assert.Equal(layout.Panels, read.Panels);

        // Enums are stored by name, so reordering the enum later does not change what old rows mean.
        Assert.Equal("\"Floating\"", storage.Database.Read(c =>
            c.Scalar<string>("SELECT value FROM state WHERE scope = 'types' AND key = 'enum'")));
    }

    [Fact]
    public void State_MissingOrMismatchedValue_FallsBack()
    {
        using var temp = new TempDirectory();
        using var storage = ApplicationDatabase.Open(temp.File("app.db"));
        var state = storage.State;

        Assert.False(state.TryGet<int>("editor", "missing", out _));
        Assert.Equal(7, state.Get("editor", "missing", 7));
        Assert.Null(state.UpdatedAt("editor", "missing"));

        // Written as text by one build, read as a number by another.
        state.Set("editor", "zoom", "big");
        Assert.False(state.TryGet<int>("editor", "zoom", out _));
        Assert.Equal(100, state.Get("editor", "zoom", 100));
    }

    [Fact]
    public void State_Set_OverwritesAndRecordsWhen()
    {
        using var temp = new TempDirectory();
        var clock = new ManualTimeProvider(Morning);
        using var storage = ApplicationDatabase.Open(temp.File("app.db"),
            new ApplicationDatabaseOptions { TimeProvider = clock });
        var state = storage.State;

        state.Set("editor", "zoom", 100);
        Assert.Equal(Morning, state.UpdatedAt("editor", "zoom"));

        clock.Now = Morning.AddHours(3);
        state.Set("editor", "zoom", 150);

        Assert.Equal(150, state.Get("editor", "zoom", 0));
        Assert.Equal(Morning.AddHours(3), state.UpdatedAt("editor", "zoom"));
        Assert.Equal(1, storage.Database.Read(c => c.Scalar<int>("SELECT COUNT(*) FROM state")));
    }

    [Fact]
    public void State_ScopesAreSeparate_AndKeysCanBeListedAndRemoved()
    {
        using var temp = new TempDirectory();
        using var storage = ApplicationDatabase.Open(temp.File("app.db"));
        var state = storage.State;

        state.Set("editor.layout", "main", "editor");
        state.Set("sdk.layout", "main", "sdk");
        state.Set("editor.layout", "floating", "tools");

        Assert.Equal("editor", state.Get("editor.layout", "main", ""));
        Assert.Equal("sdk", state.Get("sdk.layout", "main", ""));
        Assert.Equal(["floating", "main"], state.Keys("editor.layout"));

        Assert.True(state.Remove("editor.layout", "main"));
        Assert.False(state.Remove("editor.layout", "main"));
        Assert.Equal(["floating"], state.Keys("editor.layout"));
        Assert.Equal("sdk", state.Get("sdk.layout", "main", ""));
    }

    [Fact]
    public void State_TheTableItselfRejectsTextThatIsNotJson()
    {
        using var temp = new TempDirectory();
        using var storage = ApplicationDatabase.Open(temp.File("app.db"));

        Assert.Throws<SqliteException>(() => storage.Database.Write(c => c.Execute(
            "INSERT INTO state (scope, key, value, updated_at) VALUES ('s', 'k', 'not json', 'now')")));
    }

    // ---- console history ----

    [Fact]
    public void History_ReturnsTheNewestCommands_OldestFirst()
    {
        using var temp = new TempDirectory();
        using var storage = ApplicationDatabase.Open(temp.File("app.db"));
        var history = storage.ConsoleHistory;

        foreach (var command in (string[])["help", "modules", "spawn cube", "quit"])
        {
            history.Append(command);
        }

        Assert.Equal(4, history.Count());
        Assert.Equal(["help", "modules", "spawn cube", "quit"], history.Last(100));
        Assert.Equal(["spawn cube", "quit"], history.Last(2));
        Assert.Empty(history.Last(0));
        Assert.Empty(history.Last(-1));
    }

    [Fact]
    public void History_IsBounded_AndDropsTheOldest()
    {
        using var temp = new TempDirectory();
        using var storage = ApplicationDatabase.Open(temp.File("app.db"),
            new ApplicationDatabaseOptions { ConsoleHistoryCapacity = 5 });
        var history = storage.ConsoleHistory;

        Assert.Equal(5, history.Capacity);

        for (var i = 1; i <= 12; i++)
        {
            history.Append($"command {i}");
            Assert.True(history.Count() <= 5);
        }

        Assert.Equal(5, history.Count());
        Assert.Equal(
            ["command 8", "command 9", "command 10", "command 11", "command 12"],
            history.Last(100));
    }

    [Fact]
    public void History_ASmallerCapacityLater_TrimsOnTheNextAppend()
    {
        using var temp = new TempDirectory();
        var path = temp.File("app.db");

        using (var roomy = ApplicationDatabase.Open(path))
        {
            for (var i = 1; i <= 10; i++)
            {
                roomy.ConsoleHistory.Append($"command {i}");
            }
        }

        using var tight = ApplicationDatabase.Open(path, new ApplicationDatabaseOptions { ConsoleHistoryCapacity = 3 });
        tight.ConsoleHistory.Append("command 11");

        Assert.Equal(["command 9", "command 10", "command 11"], tight.ConsoleHistory.Last(100));
    }

    [Fact]
    public void History_IgnoresBlankCommands_KeepsRepeats_AndClears()
    {
        using var temp = new TempDirectory();
        using var storage = ApplicationDatabase.Open(temp.File("app.db"));
        var history = storage.ConsoleHistory;

        history.Append("");
        history.Append("   ");
        history.Append("help");
        history.Append("help");

        Assert.Equal(["help", "help"], history.Last(10));

        history.Clear();

        Assert.Equal(0, history.Count());
        history.Append("after clear");
        Assert.Equal(["after clear"], history.Last(10));
    }

    // ---- module overrides ----

    [Fact]
    public void Overrides_DisabledAssemblies_RoundTrip()
    {
        using var temp = new TempDirectory();
        using var storage = ApplicationDatabase.Open(temp.File("app.db"));
        var overrides = storage.ModuleOverrides;

        Assert.False(overrides.IsAssemblyDisabled("Fluint.Networking.Base"));

        overrides.SetAssemblyDisabled("Fluint.Networking.Base", true);
        overrides.SetAssemblyDisabled("Fluint.Networking.Base", true);
        overrides.SetAssemblyDisabled("Fluint.Graphics.API.VK", true);

        Assert.True(overrides.IsAssemblyDisabled("Fluint.Networking.Base"));
        Assert.Equal(2, overrides.Snapshot().DisabledAssemblies.Count);

        overrides.SetAssemblyDisabled("Fluint.Networking.Base", false);
        overrides.SetAssemblyDisabled("Never.Disabled", false);

        Assert.False(overrides.IsAssemblyDisabled("Fluint.Networking.Base"));
        Assert.Equal(["Fluint.Graphics.API.VK"], overrides.Snapshot().DisabledAssemblies);
    }

    [Theory]
    [InlineData("Fluint.Input.Base")]
    [InlineData("fluint.input.base")]
    [InlineData("Fluint.Input.Base.dll")]
    [InlineData("/opt/fluint/base/Fluint.Input.Base.dll")]
    [InlineData(@"C:\Fluint\base\Fluint.Input.Base.dll")]
    [InlineData("Fluint.Input.Base, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null")]
    public void Overrides_AnAssemblyIsTheSameHoweverItIsSpelled(string spelling)
    {
        using var temp = new TempDirectory();
        using var storage = ApplicationDatabase.Open(temp.File("app.db"));
        var overrides = storage.ModuleOverrides;

        overrides.SetAssemblyDisabled(spelling, true);

        Assert.True(overrides.IsAssemblyDisabled("Fluint.Input.Base"));
        Assert.True(overrides.IsAssemblyDisabled(spelling));
        Assert.True(overrides.Snapshot().IsAssemblyDisabled("FLUINT.INPUT.BASE.DLL"));
        Assert.Single(overrides.Snapshot().DisabledAssemblies);
    }

    [Fact]
    public void Overrides_PreferredImplementation_RoundTrip()
    {
        using var temp = new TempDirectory();
        using var storage = ApplicationDatabase.Open(temp.File("app.db"));
        var overrides = storage.ModuleOverrides;

        const string renderer = "Fluint.Layer.Graphics.IRenderer";

        Assert.Null(overrides.GetPreferredImplementation(renderer));
        Assert.False(overrides.ClearPreferredImplementation(renderer));

        overrides.SetPreferredImplementation(renderer, "Fluint.Graphics.API.GL33.Renderer");
        overrides.SetPreferredImplementation(renderer, "Fluint.Graphics.API.GL46.Renderer");
        overrides.SetPreferredImplementation("Fluint.Layer.Diagnostics.ILogger", "My.Logger");

        Assert.Equal("Fluint.Graphics.API.GL46.Renderer", overrides.GetPreferredImplementation(renderer));

        var snapshot = overrides.Snapshot();
        Assert.Equal("Fluint.Graphics.API.GL46.Renderer", snapshot.PreferredImplementations[renderer]);
        Assert.Equal("My.Logger", snapshot.PreferredImplementations["Fluint.Layer.Diagnostics.ILogger"]);

        Assert.True(overrides.ClearPreferredImplementation(renderer));
        Assert.Null(overrides.GetPreferredImplementation(renderer));
        Assert.DoesNotContain(renderer, overrides.Snapshot().PreferredImplementations.Keys);
    }

    [Fact]
    public void Overrides_EmptySet_DisablesNothing()
    {
        Assert.False(ModuleOverrideSet.Empty.IsAssemblyDisabled("Fluint.Input.Base"));
        Assert.Empty(ModuleOverrideSet.Empty.PreferredImplementations);
    }

    // ---- threads ----

    [Fact]
    public void ConcurrentWriters_UiThreadAndConsoleThread_LoseNothing()
    {
        using var temp = new TempDirectory();
        using var storage = ApplicationDatabase.Open(temp.File("app.db"),
            new ApplicationDatabaseOptions { ConsoleHistoryCapacity = 10_000 });

        const int perThread = 200;

        // The console thread appends history while the UI thread saves layout, as in the running editor.
        Threads.RunTogether(
            () =>
            {
                for (var i = 0; i < perThread; i++)
                {
                    storage.ConsoleHistory.Append($"command {i}");
                    storage.State.Set("console", "last", i);
                }
            },
            () =>
            {
                for (var i = 0; i < perThread; i++)
                {
                    storage.State.Set("ui", $"panel-{i}", new PanelLayout($"panel-{i}", Dock.Left, i, true));
                    storage.ConsoleHistory.Append($"ui action {i}");
                    Assert.True(storage.ConsoleHistory.Last(5).Count <= 5);
                }
            });

        Assert.Equal(perThread * 2, storage.ConsoleHistory.Count());
        Assert.Equal(perThread, storage.State.Keys("ui").Count);
        Assert.Equal(perThread - 1, storage.State.Get("console", "last", -1));

        // Each thread's own commands are still in the order that thread typed them.
        var consoleCommands = storage.ConsoleHistory.Last(10_000).Where(c => c.StartsWith("command ")).ToList();
        Assert.Equal(Enumerable.Range(0, perThread).Select(i => $"command {i}"), consoleCommands);
    }

    // ---- damage ----

    [Fact]
    public void Open_OnAFileThatIsNotADatabase_Throws()
    {
        using var temp = new TempDirectory();
        var path = temp.File("app.db");
        File.WriteAllText(path, new string('x', 4096));

        Assert.Throws<SqliteException>(() => ApplicationDatabase.Open(path));
        Assert.Equal(new string('x', 4096), File.ReadAllText(path));
    }

    [Fact]
    public void OpenOrRecover_MovesADamagedFileAside_AndStartsFresh()
    {
        using var temp = new TempDirectory();
        var path = temp.File("app.db");
        File.WriteAllText(path, new string('x', 4096));

        var movedTo = new List<string>();
        using var storage = ApplicationDatabase.OpenOrRecover(path, movedTo.Add);

        var aside = Assert.Single(movedTo);
        Assert.StartsWith(path + ".corrupt-", aside);
        Assert.Equal(new string('x', 4096), File.ReadAllText(aside));

        storage.State.Set("editor", "works", true);
        Assert.True(storage.State.Get("editor", "works", false));
    }

    [Fact]
    public void OpenOrRecover_OnAHealthyFile_ChangesNothing()
    {
        using var temp = new TempDirectory();
        var path = temp.File("app.db");

        using (var first = ApplicationDatabase.Open(path))
        {
            first.State.Set("editor", "kept", true);
        }

        using var storage = ApplicationDatabase.OpenOrRecover(path,
            aside => Assert.Fail($"A healthy file was moved to {aside}"));

        Assert.True(storage.State.Get("editor", "kept", false));
    }

    [Fact]
    public void OpenOrRecover_DoesNotReplaceAFileFromANewerVersion()
    {
        using var temp = new TempDirectory();
        var path = temp.File("app.db");

        var future = new DatabaseSchema(ApplicationDatabase.ApplicationId,
        [
            .. ApplicationDatabase.Schema.Migrations,
            Migration.FromSql(ApplicationDatabase.Schema.LatestVersion + 1, "from the future",
                "CREATE TABLE future (id INTEGER PRIMARY KEY) STRICT;")
        ]);
        SqliteDatabase.Open(path, future).Dispose();

        Assert.Throws<StorageException>(() => ApplicationDatabase.OpenOrRecover(path,
            aside => Assert.Fail($"A newer file was moved to {aside}")));
        Assert.Single(Directory.GetFiles(temp.Path));
    }
}
