//
// FileCommandTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>What an agent can do with the files of a project, and above all what it cannot.</summary>
public sealed class FileCommandTests : IDisposable
{
    private static readonly CommandCaller Ann = CommandCaller.Agent("ann", "1");

    private readonly string _folder = Directory.CreateTempSubdirectory("fluint-file-commands-").FullName;
    private readonly TestHost _host;
    private readonly ICommandGateway _gateway;

    public FileCommandTests()
    {
        _host = new TestHost("base-commands", new LevelWorkspace(_folder));
        _gateway = _host.Packet.GetSingleton<ICommandGateway>();
    }

    public void Dispose()
    {
        _host.Dispose();
        Directory.Delete(_folder, true);
    }

    private JsonElement Do(string name, object? arguments = null)
    {
        var result = _gateway.Invoke(Ann, name, JsonSerializer.SerializeToElement(arguments ?? new { }));
        Assert.True(result.Status == CommandStatus.Success, result.Message);
        return Assert.IsType<JsonElement>(result.Data);
    }

    private string Fail(string name, object arguments)
    {
        var result = _gateway.Invoke(Ann, name, JsonSerializer.SerializeToElement(arguments));
        Assert.Equal(CommandStatus.Failure, result.Status);
        return result.Message;
    }

    private static string[] Names(JsonElement answer)
    {
        return [.. answer.GetProperty("files").EnumerateArray().Select(name => name.GetString()!)];
    }

    [Fact]
    public void ReadingIsReadAndChangingIsWrite()
    {
        var access = _gateway.List(Ann).ToDictionary(command => command.Descriptor.Name, command => command.Descriptor.Access);
        Assert.Equal((CommandAccess.Read, CommandAccess.Read), (access["files"], access["file-read"]));
        Assert.Equal((CommandAccess.Write, CommandAccess.Write, CommandAccess.Write), (access["file-write"], access["file-move"], access["file-delete"]));
        Assert.Equal(CommandAccess.Write, access["folder-create"]);
    }

    [Fact]
    public void FilesAreListedReadWrittenMovedDeletedAndBroughtBack()
    {
        Assert.Empty(Names(Do("files")));
        Do("file-write", new { path = "notes/ideas.md", content = "one\ntwo\nthree\n" });
        Do("file-write", new { path = "a.txt", content = "ü" });
        Assert.Equal(["a.txt  2 B", "notes/"], Names(Do("files")));
        Assert.Equal(["a.txt  2 B", "notes/", "notes/ideas.md  14 B"], Names(Do("files", new { all = true })));
        Assert.Equal(["notes/ideas.md  14 B"], Names(Do("files", new { folder = "notes" })));
        Assert.Contains("no \"nothing\"", Fail("files", new { folder = "nothing" }));

        var part = Do("file-read", new { path = "notes/ideas.md", from = 2, lines = 1 });
        Assert.Equal(("two\n", 3), (part.GetProperty("text").GetString(), part.GetProperty("lines").GetInt32()));
        Assert.Contains("from 3", part.GetProperty("note").GetString());
        Assert.False(Do("file-read", new { path = "notes/ideas.md" }).TryGetProperty("note", out _));

        Assert.Contains("exists", Fail("file-write", new { path = "a.txt", content = "new" }));
        Do("file-write", new { path = "a.txt", content = "new", overwrite = true });
        Assert.Equal("new", File.ReadAllText(Path.Combine(_folder, "a.txt")));
        Assert.Equal("ü", File.ReadAllText(Assert.Single(Directory.GetFiles(Path.Combine(_folder, ".trash"), "a.txt", SearchOption.AllDirectories))));

        Do("file-move", new { from = "notes", to = "texts/old" });
        Assert.Contains("exists", Fail("file-move", new { from = "a.txt", to = "a.txt" }));
        var trash = Do("file-delete", new { path = "texts/old/ideas.md" }).GetProperty("trash").GetString()!;
        Assert.Contains("no \"texts/old/ideas.md\"", Fail("file-read", new { path = "texts/old/ideas.md" }));
        Do("file-move", new { from = trash, to = "ideas.md" });
        Assert.StartsWith("one", Do("file-read", new { path = "ideas.md" }).GetProperty("text").GetString());
    }

    [Fact]
    public void APrefabWithCopiesIsNotMovedOrDeletedByAccident()
    {
        Do("level-new");
        Do("level-edit", new { operations = new object[] { new { op = "create_box", name = "door", min = new[] { 0, 0, 0 }, max = new[] { 1, 2, 1 } }, new { op = "make_prefab", objects = new[] { "door" }, prefab = "door" } } });
        Assert.Contains("a level that was never saved", Fail("file-move", new { from = "prefabs/door.prefab", to = "prefabs/gate.prefab" }));
        Do("level-save", new { file = "house" });
        Do("level-close");
        // Nobody has the level open. It counts all the same, also for a folder, and when it is damaged.
        Assert.Contains("in levels/house.level,", Fail("file-move", new { from = "prefabs/door.prefab", to = "prefabs/gate.prefab" }));
        Assert.Contains("levels/house.level", Fail("file-move", new { from = "prefabs", to = "parts" }));
        Assert.Contains("break_links", Fail("file-delete", new { path = "prefabs/door.prefab" }));
        var level = Path.Combine(_folder, "levels", "house.level");
        var text = File.ReadAllText(level);
        File.WriteAllText(level, "<<<<<<< HEAD\n" + text);
        Assert.Contains("levels/house.level", Fail("file-delete", new { path = "prefabs" }));
        File.WriteAllText(level, text);

        var trash = Do("file-delete", new { path = "prefabs/door.prefab", break_links = true }).GetProperty("trash").GetString()!;
        var opened = Do("level-open", new { level = "house" });
        Assert.Contains("There is no prefab", opened.GetProperty("prefab_problems")[0].GetString());
        Assert.Equal(1, Do("level-check").GetProperty("findings").GetArrayLength());
        Do("file-move", new { from = trash, to = "prefabs/door.prefab" });
        Assert.False(Do("level-open", new { level = "house" }).TryGetProperty("prefab_problems", out var problems) && problems.ValueKind != JsonValueKind.Null);
        Assert.Equal(0, Do("level-check").GetProperty("findings").GetArrayLength());

        // Without copies it is a file like any other.
        Do("file-write", new { path = "prefabs/empty.prefab", content = """{"fluint_prefab":1,"unit":"metre"}""" });
        Do("file-move", new { from = "prefabs/empty.prefab", to = "prefabs/nothing.prefab" });
    }

    [Fact]
    public void APrefabIsOpenedChangedAndSavedLikeALevel()
    {
        Do("level-new");
        Do("level-edit", new { operations = new object[] { new { op = "create_box", name = "crate", min = new[] { 0, 0, 0 }, max = new[] { 1, 1, 1 } }, new { op = "make_prefab", objects = new[] { "crate" }, prefab = "crate" } } });
        Do("level-save", new { file = "house" });
        Assert.Equal("prefabs/crate.prefab", Do("level").GetProperty("prefabs")[0].GetString());

        Assert.Equal("prefabs/crate.prefab", Do("level-open", new { level = "crate.prefab" }).GetProperty("file").GetString());
        Do("level-edit", new { operations = new object[] { new { op = "scale", objects = new[] { "crate" }, factor = new[] { 1, 3, 1 }, pivot = new[] { 0, 0, 0 } } } });
        Do("level-save");
        Do("level-open", new { level = "house" });
        var crate = Do("level-describe", new { objects = new[] { "crate" } }).GetProperty("objects")[0];
        Assert.Equal(("copy", "prefabs/crate.prefab"), (crate.GetProperty("kind").GetString(), crate.GetProperty("prefab").GetString()));
        Assert.Equal(3, crate.GetProperty("bounds").GetProperty("max")[1].GetDouble());
        Assert.Equal(1, Do("level-describe").GetProperty("copies").GetProperty("prefabs/crate.prefab").GetInt32());
        Assert.False(Do("level").GetProperty("open")[0].GetProperty("unsaved").GetBoolean());
        Assert.Contains("no prefab \"gate.prefab\"", Fail("level-open", new { level = "gate.prefab" }));
        Assert.Contains("cannot be opened", string.Join(' ', Do("file-write", new { path = "prefabs/bad.prefab", content = "bad" }).GetProperty("notes").EnumerateArray().Select(note => note.GetString())));
    }

    [Theory]
    [InlineData("../a.txt")]
    [InlineData("/tmp/a.txt")]
    [InlineData(".git/config.txt")]
    [InlineData(".vscode/tasks.json")]
    [InlineData("run.sh")]
    [InlineData("a.command")]
    [InlineData("a.dll")]
    [InlineData("a.cs")]
    [InlineData("a.JSON")]
    [InlineData("Makefile")]
    [InlineData("a.txt:evil.txt")]
    public void NothingIsWrittenThatCouldRunOrIsElsewhere(string path)
    {
        Do("file-write", new { path = "ok.txt", content = "echo hello" });
        Fail("file-write", new { path, content = "x", overwrite = true });
        Fail("file-move", new { from = "ok.txt", to = path });
        Assert.Equal(["ok.txt"], Directory.GetFileSystemEntries(_folder).Select(Path.GetFileName));
    }

    [Fact]
    public void AgentsReadTheChatsButDoNotChangeThem()
    {
        _host.Project.Write("chats/ann.md", "hello"u8.ToArray());
        _host.Project.Write("chats/old/bob.md", "hi"u8.ToArray());
        Do("file-write", new { path = "notes/a.md", content = "x" });
        Assert.Equal("hello\n", Do("file-read", new { path = "chats/ann.md" }).GetProperty("text").GetString());
        Assert.Equal(["chats/ann.md  5 B", "chats/old/"], Names(Do("files", new { folder = "chats" })));

        foreach (var path in new[] { "chats/ann.md", "chats/new.md", "Chats/new.md", "chats/old/bob.md", "chats/new/deep.md" })
        {
            Assert.Contains("chats", Fail("file-write", new { path, content = "x", overwrite = true }));
        }

        Fail("file-delete", new { path = "chats" });
        Fail("file-delete", new { path = "chats/old" });
        Fail("file-move", new { from = "chats", to = "talks" });
        Fail("file-move", new { from = "chats", to = "Chats" });
        Fail("file-move", new { from = "chats/ann.md", to = "ann.md" });
        Fail("file-move", new { from = "notes/a.md", to = "chats/a.md" });
        Fail("folder-create", new { path = "chats/new" });
        Fail("folder-create", new { path = "CHATS" });
        Assert.Equal("hello", File.ReadAllText(Path.Combine(_folder, "chats", "ann.md")));
        Assert.Equal("hi", File.ReadAllText(Path.Combine(_folder, "chats", "old", "bob.md")));
        Assert.Equal(["chats", "notes"], _host.Project.List("").Select(entry => entry.Path));

        // Only this folder: another one with that name, or a name that begins like it, is a folder like any other.
        Do("file-write", new { path = "notes/chats/a.md", content = "x" });
        Do("file-write", new { path = "chats2/a.md", content = "x" });
        _host.Project.Delete("chats/ann.md"); // The program itself, which keeps them.
    }

    [Fact]
    public void AFolderIsMadeAndTheTrashIsOnlyEmptiedByAPerson()
    {
        Do("folder-create", new { path = "textures/walls" });
        Do("folder-create", new { path = "textures/walls" });
        Assert.True(_host.Project.Find("textures/walls")!.IsFolder);
        Assert.Contains("not inside", Fail("folder-create", new { path = "../out" }));

        Do("file-delete", new { path = "textures" });
        var refused = _gateway.Invoke(Ann, "trash-empty", JsonSerializer.SerializeToElement(new { }));
        Assert.NotEqual(CommandStatus.Success, refused.Status);
        Assert.Equal(1, _host.Project.CountTrash());
        Assert.Equal(CommandStatus.Success, _gateway.Invoke(CommandCaller.Console, "trash-empty", JsonSerializer.SerializeToElement(new { })).Status);
        Assert.Equal(0, _host.Project.CountTrash());
    }

    [Fact]
    public void WhatIsHiddenCannotBeRead()
    {
        Directory.CreateDirectory(Path.Combine(_folder, ".git"));
        File.WriteAllText(Path.Combine(_folder, ".git", "config"), "token");
        File.WriteAllText(Path.Combine(_folder, ".env"), "token");
        Fail("file-read", new { path = ".git/config" });
        Fail("file-read", new { path = ".env" });
        Fail("files", new { folder = ".git" });
        Fail("file-delete", new { path = ".git" });
        Assert.Empty(Names(Do("files", new { all = true })));
    }

    [Fact]
    public void AnswersStayShort()
    {
        File.WriteAllText(Path.Combine(_folder, "long.txt"), new string('a', 200_000) + "\nend");
        var part = Do("file-read", new { path = "long.txt" });
        Assert.InRange(part.GetProperty("text").GetString()!.Length, 40_000, 60_000);
        Assert.Contains("from 2", part.GetProperty("note").GetString());

        File.WriteAllBytes(Path.Combine(_folder, "picture.png"), [0x89, 0x50, 0, 1, 2]);
        Assert.Contains("not a text file", Fail("file-read", new { path = "picture.png" }));

        for (var i = 0; i < 400; i++)
        {
            File.WriteAllText(Path.Combine(_folder, $"{i}.txt"), "");
        }

        var list = Do("files");
        Assert.Equal(300, Names(list).Length);
        Assert.Contains("first 300", list.GetProperty("more").GetString());
    }

    [Fact]
    public void AnOpenLevelIsNotChangedBehindSomebodysBack()
    {
        Do("level-new");
        Do("level-edit", new { operations = """{"op": "create_box", "name": "box", "min": [0,0,0], "max": [1,1,1]}""" });
        Do("level-save", new { file = "a" });
        var text = Do("file-read", new { path = "levels/a.level" }).GetProperty("text").GetString()!;
        Do("level-edit", new { operations = """{"op": "translate", "objects": ["box"], "by": [1,0,0]}""" });

        Assert.Contains("unsaved changes", Fail("file-write", new { path = "levels/a.level", content = text, overwrite = true }));
        Assert.Contains("open", Fail("file-delete", new { path = "levels/a.level" }));
        Assert.Contains("open", Fail("file-delete", new { path = "levels" }));

        // A move takes the open level along.
        Do("file-move", new { from = "levels", to = "maps" });
        Assert.Equal("maps/a.level", _host.Workspace.Current!.Path);
        Do("level-save");
        Assert.True(File.Exists(Path.Combine(_folder, "maps", "a.level")));
        Assert.False(Directory.Exists(Path.Combine(_folder, "levels")));

        // Without unsaved changes it may be written, and saving then refuses until somebody decides.
        var notes = Do("file-write", new { path = "maps/a.level", content = text, overwrite = true }).GetProperty("notes").GetRawText();
        Assert.Contains("reload", notes);
        Fail("level-save", new { });
        Do("level-open", new { level = "maps/a.level", reload = true });
        Do("level-save");
    }

    [Fact]
    public void ABrokenLevelIsReportedToWhoeverWroteIt()
    {
        var notes = Do("file-write", new { path = "levels/a.level", content = "{\"fluint_level\":1,\"unit\":\"metre\",\"axes\":\"right-handed, x east, y up, z south\"}\noops\n" })
            .GetProperty("notes").GetRawText();
        Assert.Contains("line 2", notes);
    }
}
