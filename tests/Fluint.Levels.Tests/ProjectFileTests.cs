//
// ProjectFileTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Storage;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>Saving levels as text, and opening them and those of older versions.</summary>
public sealed class ProjectFileTests : IDisposable
{
    private const string Path1 = "levels/house.level";

    private readonly string _folder = Directory.CreateTempSubdirectory("fluint-levels-").FullName;
    private readonly TestHost _host;

    public ProjectFileTests()
    {
        _host = new TestHost(workspace: new LevelWorkspace(_folder));
    }

    private string Full => Path.Combine(_folder, "levels", "house.level");

    public void Dispose()
    {
        _host.Dispose();
        Directory.Delete(_folder, true);
    }

    private Level Sample()
    {
        var level = new Level(_host);
        level.Do(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "two-rooms.json")));
        level.Do("""
                 [{"op": "rotate", "objects": ["gallery"], "degrees": 12.3}, {"op": "flip", "objects": ["pillar"]},
                  {"op": "arrange", "objects": ["hall-light"], "hidden": true},
                  {"op": "set_entity", "objects": ["spawn"], "set": {"title": "Tür – بيت 🏠\nzweite \"Zeile\"", "list": [1.50, {"a": null}]}},
                  {"op": "create_box", "name": "tür-بيت", "min": [0,9,0], "max": [1,10,1]},
                  {"op": "set_material_color", "material": "brick", "color": "#aa4422"}]
                 """);
        return level;
    }

    private Level Saved()
    {
        var level = Sample();
        _host.Documents.Save(level.Document, Path1);
        return level;
    }

    private static string Everything(LevelDocument document)
    {
        return string.Join('\n', document.Everything().Select(entity => $"{document.IdOf(entity)}: " + string.Join(", ", document.Registry.GetComponents(entity)
            .Select(record => $"{record.TypeName} {LevelJson.Serialize(record.Value)}").Order(StringComparer.Ordinal))));
    }

    private LevelEditException Refused(string text)
    {
        File.WriteAllText(Full, text);
        return Assert.Throws<LevelEditException>(() => _host.Documents.Open(Path1));
    }

    [Fact]
    public void ALevelComesBackExactlyAsItWasSaved()
    {
        var level = Saved();
        Assert.Equal(Path1, level.Document.Path);
        Assert.False(level.Document.IsModified);

        var loaded = _host.Documents.Open(Path1);
        Assert.Equal(Everything(level.Document), Everything(loaded));
        Assert.False(loaded.IsModified);
        Assert.Equal(level.Document.Objects().Select(level.Document.IdOf), loaded.Objects().Select(loaded.IdOf));
        Assert.False(_host.Documents.HasChangedOnDisk(loaded));
    }

    [Fact]
    public void TheFileIsTextWithOneObjectPerLine()
    {
        var level = Saved();
        var text = File.ReadAllText(Full);
        Assert.DoesNotContain('\r', text);
        Assert.EndsWith("}\n", text);
        Assert.NotEqual(0xEF, File.ReadAllBytes(Full)[0]); // No byte order mark.
        var lines = text.TrimEnd('\n').Split('\n');
        Assert.Equal("""{"fluint_level":1,"unit":"metre","axes":"right-handed, x east, y up, z south"}""", lines[0]);
        Assert.Equal(level.Document.Everything().Select(entity => $"{{\"id\":\"{level.Document.IdOf(entity)}\""), lines[1..].Select(line => line.Split(",\"")[0]));
        Assert.Contains("tür-بيت", text);
    }

    [Fact]
    public void SavingAnUnchangedLevelGivesTheSameBytes()
    {
        Saved();
        var before = File.ReadAllBytes(Full);
        using var other = new TestHost(workspace: new LevelWorkspace(_folder));
        var loaded = other.Documents.Open(Path1);
        other.Documents.Save(loaded);
        other.Documents.Save(loaded, "copy.level");
        Assert.Equal(before, File.ReadAllBytes(Full));
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(_folder, "copy.level")));
    }

    [Theory]
    [InlineData("""{"op": "translate", "objects": ["pillar"], "by": [0.1, 0, 0]}""", 1, 1)]
    [InlineData("""{"op": "arrange", "objects": ["trophy"], "layer": ""}""", 1, 1)]
    [InlineData("""{"op": "set_entity", "objects": ["spawn"], "set": {"team": 2}}""", 1, 1)]
    [InlineData("""{"op": "create_box", "name": "crate", "min": [1,0,1], "max": [2,1,2]}""", 0, 1)]
    [InlineData("""{"op": "delete", "objects": ["trophy"]}""", 1, 0)]
    public void OneChangedObjectIsOneChangedLine(string operation, int removed, int added)
    {
        Saved();
        var before = File.ReadAllLines(Full);
        var level = new Level(_host, _host.Documents.Open(Path1));
        level.Do(operation);
        _host.Documents.Save(level.Document);
        var after = File.ReadAllLines(Full);
        Assert.Equal(removed, before.Except(after).Count());
        Assert.Equal(added, after.Except(before).Count());
        Assert.Equal(before.Intersect(after), after.Intersect(before)); // And the others stay in their order.
        Assert.Equal(Everything(level.Document), Everything(_host.Documents.Open(Path1)));
    }

    [Fact]
    public void ALevelOfAnOlderVersionIsOpenedAndSavedAsText()
    {
        var level = Sample();
        var file = Path.Combine(_folder, "new-house.fluint");
        OldLevelFile.Write(file, level.Document);
        var bytes = File.ReadAllBytes(file);

        var old = _host.Documents.Open("new-house.fluint");
        Assert.Equal(Everything(level.Document), Everything(old));
        Assert.Equal("new-house.fluint", old.Path);
        _host.Documents.Save(old);
        Assert.Equal("levels/new-house.level", old.Path);
        Assert.False(old.IsModified);
        Assert.Equal(Everything(level.Document), Everything(_host.Documents.Open("levels/new-house.level")));

        Assert.Equal(bytes, File.ReadAllBytes(file));
        Assert.Equal([".gitattributes", ".gitignore", "levels", "new-house.fluint"], Directory.GetFileSystemEntries(_folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));

        // A second time there is a newer text form, which must not be lost.
        var again = _host.Documents.Open("new-house.fluint");
        Assert.Equal("file_exists", Assert.Throws<LevelEditException>(() => _host.Documents.Save(again)).Code);
        Assert.Equal("invalid_path", Assert.Throws<LevelEditException>(() => _host.Documents.Save(again, "new-house.fluint", true)).Code);
        Assert.Equal(["levels/new-house.level", "new-house.fluint"], LevelFiles.In(_host.Project).Select(entry => entry.Path));
    }

    [Fact]
    public void ComponentsThisVersionDoesNotKnowSurviveLoadingEditingUndoingAndSaving()
    {
        const string json = """{"radius":1.50,"tags":["a","ü"],"deep":{"x":null}}""";
        var level = new Level(_host);
        level.Do("""{"op": "create_box", "name": "box", "min": [0,0,0], "max": [1,1,1]}""");
        _host.Documents.Save(level.Document, Path1);
        File.WriteAllText(Full, File.ReadAllText(Full).Replace("""},"fluint.solid":""", "},\"future.glow\":" + json + ""","fluint.solid":"""));

        var second = new Level(_host, _host.Documents.Open(Path1));
        second.Do("""[{"op": "translate", "objects": ["box"], "by": [1,0,0]}, {"op": "duplicate", "objects": ["box"], "offset": [2,0,0]}]""");
        second.Do("""{"op": "delete", "objects": ["box"]}""");
        _host.Editor.Undo(second.Session);
        _host.Documents.Save(second.Document);

        // Both, also the copy, and untouched, down to the spelling of 1.50.
        Assert.Equal(3, File.ReadAllText(Full).Split("\"future.glow\":" + json).Length);
    }

    [Fact]
    public void ValuesOnSeveralLinesBecomeOneLine()
    {
        var id = new StableId(1, 1);
        OldLevelFile.Write(Path.Combine(_folder, "old.fluint"), [id],
        [
            new LevelFileComponent(id, "fluint.entity", "{\"class_name\": \"light\",\r\n \"properties\": {\"list\": [\n1,\n2]}}"),
            new LevelFileComponent(id, "future.thing", "{\n  \"text\": \"a\\nb\"\n}")
        ]);
        _host.Documents.Save(_host.Documents.Open("old.fluint"));
        var lines = File.ReadAllLines(Path.Combine(_folder, "levels", "old.level"));
        Assert.Equal(2, lines.Length);
        Assert.Contains("""a\nb""", lines[1]);
        _host.Documents.Open("levels/old.level");
    }

    [Fact]
    public void AMergedFileMayHaveAnotherOrderAndOtherLineEnds()
    {
        var level = Saved();
        var lines = File.ReadAllLines(Full);
        File.WriteAllText(Full, "\uFEFF" + string.Join("\r\n", [lines[0], .. lines[1..].Reverse(), "", ""]));
        var loaded = _host.Documents.Open(Path1);
        Assert.Equal(Everything(level.Document), Everything(loaded));
        _host.Documents.Save(loaded);
        Assert.Equal(lines, File.ReadAllLines(Full));
    }

    [Fact]
    public void AMergeConflictIsReportedWithItsLine()
    {
        Saved();
        var lines = File.ReadAllLines(Full).ToList();
        lines.InsertRange(4, ["<<<<<<< HEAD", lines[4], "=======", lines[4], ">>>>>>> other"]);
        var error = Refused(string.Join('\n', lines));
        Assert.Equal("merge_conflict", error.Code);
        Assert.Contains("this file has an unresolved Git merge conflict at line 5", error.Message);
        Assert.NotNull(error.Hint);

        // Also in the first line, and when only the last marker was forgotten.
        Assert.Contains("line 1", Refused("<<<<<<< HEAD\n" + string.Join('\n', lines)).Message);
        Assert.Contains("line 3", Refused(string.Join('\n', [.. lines[..2], ">>>>>>> other"])).Message);
    }

    [Fact]
    public void ADamagedFileIsRefusedWithTheLine()
    {
        Saved();
        var lines = File.ReadAllLines(Full);
        var solid = Array.FindIndex(lines, line => line.Contains("fluint.solid"));

        Line(3, lines[2][..(lines[2].Length / 2)]);
        Line(3, lines[2] + lines[2]);
        Line(3, "[1, 2]");
        Line(3, """{"fluint.name":{"value":"x"}}""", "\"id\"");
        Line(3, """{"id":"hello"}""", "\"id\"");
        Line(4, lines[2], "already in line 3");
        Line(3, lines[2][..^1] + ""","fluint.name":{"value":"x"}}""", "twice");
        Line(3, """{"id":"1-1","fluint.name":5}""", "fluint.name of 1-1");
        Line(3, """{"id":"1-1","fluint.name":null}""", "fluint.name of 1-1");
        Line(3, """{"id":"1-1","fluint.name":{"value":"x","colour":1}}""", "colour");
        Line(solid + 1, lines[solid].Replace("\"vertices\":[[", "\"vertices\":[[\"a\","), "fluint.solid");
        Line(solid + 1, lines[solid].Replace("\"vertices\":[[", "\"vertices\":[[0.5,1,1,1],["), "fluint.solid");
        Line(1, lines[0].Replace("metre", "inch"), "metre");

        var bytes = File.ReadAllBytes(Full);
        File.WriteAllText(Full, string.Join('\n', lines));
        var broken = File.ReadAllBytes(Full);
        broken[lines[0].Length + 5] = 0xFF;
        File.WriteAllBytes(Full, broken);
        Assert.Contains("line 2: it is not text", Assert.Throws<LevelEditException>(() => _host.Documents.Open(Path1)).Message);

        void Line(int number, string text, string expected = "")
        {
            var error = Refused(string.Join('\n', [.. lines[..(number - 1)], text, .. lines[number..]]));
            Assert.Equal("damaged_file", error.Code);
            Assert.Contains($"line {number}:", error.Message);
            Assert.Contains(expected, error.Message);
            Assert.DoesNotContain("LineNumber", error.Message); // That one counts inside of the line.
        }
    }

    [Fact]
    public void OtherFilesAreRefusedAndLeftAlone()
    {
        Saved();
        Assert.Equal("file_not_found", Assert.Throws<LevelEditException>(() => _host.Documents.Open("nothing.level")).Code);
        Assert.Equal("not_a_level", Refused("").Code);
        Assert.Equal("not_a_level", Refused("just text").Code);
        Assert.Equal("not_a_level", Refused("{\"a\": 1}\n").Code);
        var newer = Refused("{\"fluint_level\":2,\"unit\":\"metre\"}\n");
        Assert.Equal("not_a_level", newer.Code);
        Assert.Contains("version 2", newer.Message);

        // Something with the ending of older versions that is none.
        foreach (var name in new[] { "text.fluint", "state.fluint" })
        {
            var file = Path.Combine(_folder, name);
            if (name.StartsWith("text"))
            {
                File.WriteAllText(file, "This is a text file, and quite a long one, so that it is longer than a header of a database file.");
            }
            else
            {
                ApplicationDatabase.Open(file).Dispose(); // SQLite as well, but no level.
            }

            var bytes = File.ReadAllBytes(file);
            Assert.Contains(name, Assert.Throws<LevelEditException>(() => _host.Documents.Open(name)).Message);
            Assert.Equal(bytes, File.ReadAllBytes(file));
        }
    }

    [Fact]
    public void AnOldFileFromANewerVersionOrWithADamagedComponentIsRefused()
    {
        var file = Path.Combine(_folder, "a.fluint");
        var id = new StableId(1, 1);
        OldLevelFile.Write(file, [id], [new LevelFileComponent(id, "fluint.solid", "{\"solid\": 5}")]);
        Assert.Equal("damaged_file", Assert.Throws<LevelEditException>(() => _host.Documents.Open("a.fluint")).Code);
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={file};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version = 99";
            command.ExecuteNonQuery();
        }

        Assert.Equal("not_a_level", Assert.Throws<LevelEditException>(() => _host.Documents.Open("a.fluint")).Code);
    }

    [Fact]
    public void AFileThatSomethingElseChangedIsNotReplaced()
    {
        var level = Saved();
        var text = File.ReadAllText(Full);
        level.Do("""{"op": "delete", "objects": ["trophy"]}""");

        // The same content again, as after going to another branch and back, is no change.
        File.WriteAllText(Full, text);
        Assert.False(_host.Documents.HasChangedOnDisk(level.Document));

        var other = text.Replace("pillar", "column");
        File.WriteAllText(Full, other);
        Assert.True(_host.Documents.HasChangedOnDisk(level.Document));
        Assert.Equal("changed_on_disk", Assert.Throws<LevelEditException>(() => _host.Documents.Save(level.Document)).Code);
        Assert.Equal(other, File.ReadAllText(Full));
        Assert.True(level.Document.IsModified);

        File.Delete(Full);
        Assert.Equal("changed_on_disk", Assert.Throws<LevelEditException>(() => _host.Documents.Save(level.Document)).Code);
        _host.Documents.Save(level.Document, overwrite: true);
        Assert.False(_host.Documents.HasChangedOnDisk(level.Document));
        _host.Documents.Save(level.Document);
        Assert.Equal(Everything(level.Document), Everything(_host.Documents.Open(Path1)));
    }

    [Fact]
    public void AnotherLevelIsOnlyReplacedWhenAskedTo()
    {
        Saved();
        var second = _host.Documents.Create();
        var before = File.ReadAllText(Full);
        Assert.Equal("file_exists", Assert.Throws<LevelEditException>(() => _host.Documents.Save(second, Path1)).Code);
        Assert.Equal("no_path", Assert.Throws<LevelEditException>(() => _host.Documents.Save(second)).Code);
        Assert.Equal(before, File.ReadAllText(Full));
        Assert.Null(second.Path);
        _host.Documents.Save(second, Path1, true);
        Assert.Empty(_host.Documents.Open(Path1).Objects());
    }

    // For a real level of an older version: FLUINT_OLD_LEVEL=/path/to/a/copy.fluint dotnet test ...
    [Fact]
    public void ARealOldLevelIsTheSameAsText()
    {
        if (Environment.GetEnvironmentVariable("FLUINT_OLD_LEVEL") is not { Length: > 0 } source)
        {
            return;
        }

        File.Copy(source, Path.Combine(_folder, "real.fluint"));
        var old = _host.Documents.Open("real.fluint");
        var before = Everything(old);
        _host.Documents.Save(old);
        var text = _host.Documents.Open("levels/real.level");
        Assert.Equal(before, Everything(text));
        var bytes = File.ReadAllBytes(Path.Combine(_folder, "levels", "real.level"));
        _host.Documents.Save(text);
        Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(_folder, "levels", "real.level")));
        File.Copy(Path.Combine(_folder, "levels", "real.level"), source + ".level", true);
        Assert.Contains("fluint_level", Encoding.UTF8.GetString(bytes));
    }
}
