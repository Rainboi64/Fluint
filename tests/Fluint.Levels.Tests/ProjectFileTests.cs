//
// ProjectFileTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>Saving and opening <c>.fluint</c> files.</summary>
public sealed class ProjectFileTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("fluint-levels-").FullName;

    private string File => Path.Combine(_folder, "level.fluint");

    public void Dispose()
    {
        Directory.Delete(_folder, true);
    }

    private static Level Sample()
    {
        var level = new Level();
        level.Do(System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "two-rooms.json")));
        level.Do("""[{"op": "rotate", "objects": ["gallery"], "degrees": 12.3}, {"op": "flip", "objects": ["pillar"]}, {"op": "arrange", "objects": ["hall-light"], "hidden": true}]""");
        return level;
    }

    [Fact]
    public void ALevelComesBackExactlyAsItWasSaved()
    {
        using var level = Sample();
        level.Host.Documents.Save(level.Document, File);
        Assert.Equal(File, level.Document.Path);
        Assert.False(level.Document.IsModified);

        var loaded = level.Host.Documents.Open(File);
        Assert.Equal(level.State(), Level.State(loaded));
        Assert.False(loaded.IsModified);
        Assert.Equal(level.Document.Objects().Select(level.Document.IdOf), loaded.Objects().Select(loaded.IdOf));
    }

    [Fact]
    public void ALoadedLevelCanBeEditedSavedAndLoadedAgain()
    {
        using var level = Sample();
        level.Host.Documents.Save(level.Document, File);
        using var second = new Level(document: level.Host.Documents.Open(File));
        second.Do("""[{"op": "delete", "objects": ["corridor"]}, {"op": "create_box", "name": "crate", "min": [1,0,1], "max": [2,1,2]}, {"op": "set_entity", "objects": ["spawn"], "set": {"team": 2}}, {"op": "arrange", "objects": ["trophy"], "layer": ""}]""");
        Assert.True(second.Document.IsModified);
        second.Host.Documents.Save(second.Document);
        Assert.Equal(second.State(), Level.State(level.Host.Documents.Open(File)));
    }

    [Fact]
    public void TheFileIsASqliteDatabaseWithItsOwnIdAndReadableRows()
    {
        using var level = Sample();
        level.Host.Documents.Save(level.Document, File);
        Assert.Equal([".fluint"], Directory.GetFiles(_folder).Select(Path.GetExtension)); // No -wal file is left behind.

        using var connection = new SqliteConnection($"Data Source={File};Pooling=False");
        connection.Open();
        Assert.Equal((long)LevelFileStore.ApplicationId, Scalar("PRAGMA application_id"));
        Assert.Equal(1L, Scalar("PRAGMA user_version"));
        Assert.Equal(16L, Scalar("SELECT max(length(id)) FROM objects"));
        Assert.Equal("\"spawn\"", Scalar("SELECT json_extract(value, '$') FROM components WHERE type = 'fluint.name' AND value LIKE '%spawn%'")?.ToString() is { } value && value.Contains("spawn") ? "\"spawn\"" : "");
        Assert.Equal("metre", Scalar("SELECT value FROM metadata WHERE name = 'unit'"));

        object? Scalar(string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            return command.ExecuteScalar();
        }
    }

    [Fact]
    public void ComponentsThisVersionDoesNotKnowSurviveLoadingEditingUndoingAndSaving()
    {
        using var level = new Level();
        level.Do("""{"op": "create_box", "name": "box", "min": [0,0,0], "max": [1,1,1]}""");
        level.Host.Documents.Save(level.Document, File);
        const string json = """{"radius":1.50,"tags":["a","ü"],"deep":{"x":null}}""";
        Execute($"INSERT INTO components SELECT id, 'future.glow', '{json}' FROM objects");

        using var second = new Level(document: level.Host.Documents.Open(File));
        second.Do("""[{"op": "translate", "objects": ["box"], "by": [1,0,0]}, {"op": "duplicate", "objects": ["box"], "offset": [2,0,0]}]""");
        second.Do("""{"op": "delete", "objects": ["box"]}""");
        second.Host.Editor.Undo(second.Session);
        second.Host.Documents.Save(second.Document);

        var rows = new LevelFileStore().Read(File).Components.Where(row => row.TypeName == "future.glow").ToList();
        Assert.Equal(2, rows.Count); // The copy has it too.
        Assert.All(rows, row => Assert.Equal(json, row.Json)); // Untouched, down to the spelling of 1.50.
    }

    [Fact]
    public void AFailedSaveLeavesTheOldFile()
    {
        using var level = Sample();
        level.Host.Documents.Save(level.Document, File);
        var store = new LevelFileStore();
        var before = store.Read(File);

        // A component of an object that does not exist breaks a rule of the database, at the very end of the write.
        var broken = before with
        {
            Objects = before.Objects.Take(1).ToList(),
            Components = [new LevelFileComponent(new StableId(1, 1), "x", "1")]
        };
        Assert.Throws<LevelEditException>(() => store.Write(File, broken));

        var after = store.Read(File);
        Assert.Equal(before.Objects, after.Objects);
        Assert.Equal(before.Components, after.Components);
    }

    [Fact]
    public void OtherFilesAreRefusedAndLeftAlone()
    {
        using var level = Sample();
        var missing = Assert.Throws<LevelEditException>(() => level.Host.Documents.Open(File));
        Assert.Equal("file_not_found", missing.Code);
        Assert.False(System.IO.File.Exists(File));

        System.IO.File.WriteAllText(File, "This is a text file, and quite a long one, so that it is longer than a header of a database file.");
        var text = System.IO.File.ReadAllBytes(File);
        Assert.Throws<LevelEditException>(() => level.Host.Documents.Open(File));
        Assert.Throws<LevelEditException>(() => level.Host.Documents.Save(level.Document, File));
        Assert.Equal(text, System.IO.File.ReadAllBytes(File));
        Assert.True(level.Document.IsModified);

        // The program's own state database is SQLite as well, but no level.
        var state = Path.Combine(_folder, "state.db");
        ApplicationDatabase.Open(state).Dispose();
        Assert.Equal("not_a_project_file", Assert.Throws<LevelEditException>(() => level.Host.Documents.Save(level.Document, state)).Code);
    }

    [Fact]
    public void AFileFromANewerVersionIsRefused()
    {
        using var level = Sample();
        level.Host.Documents.Save(level.Document, File);
        Execute("PRAGMA user_version = 99");
        Assert.Equal("not_a_project_file", Assert.Throws<LevelEditException>(() => level.Host.Documents.Open(File)).Code);
    }

    [Fact]
    public void ADamagedComponentIsReportedAndNotGuessed()
    {
        using var level = Sample();
        level.Host.Documents.Save(level.Document, File);
        Execute("UPDATE components SET value = '{\"solid\": 5}' WHERE type = 'fluint.solid'");
        Assert.Equal("damaged_file", Assert.Throws<LevelEditException>(() => level.Host.Documents.Open(File)).Code);
    }

    [Theory]
    [InlineData("a.fluint", true)]
    [InlineData("deep/er/a.FLUINT", true)]
    [InlineData("../a.fluint", false)]
    [InlineData("deep/../../a.fluint", false)]
    [InlineData("/tmp/a.fluint", false)]
    [InlineData("C:\\a.fluint", false)]
    [InlineData("..\\a.fluint", false)]
    [InlineData("~/a.fluint", false)]
    [InlineData("a.exe", false)]
    [InlineData("", false)]
    [InlineData("link/a.fluint", false)]
    public void PathsStayInTheProjectFolder(string path, bool allowed)
    {
        var project = Directory.CreateDirectory(Path.Combine(_folder, "project")).FullName;
        Directory.CreateSymbolicLink(Path.Combine(project, "link"), _folder);
        using var host = new TestHost();
        var paths = host.Packet.GetSingleton<ILevelPaths>();
        if (allowed)
        {
            Assert.StartsWith(project + Path.DirectorySeparatorChar, paths.Resolve(project, path, ".fluint"));
        }
        else
        {
            Assert.Equal("invalid_path", Assert.Throws<LevelEditException>(() => paths.Resolve(project, path, ".fluint")).Code);
        }
    }

    private void Execute(string sql)
    {
        using var connection = new SqliteConnection($"Data Source={File};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
