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
