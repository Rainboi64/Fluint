//
// CommandTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text.Json;
using Fluint.Layer.Commands;
using Xunit;

namespace Fluint.Scripts.Tests;

/// <summary>The script commands, called through the gateway the way the console and AI agents call them.</summary>
public sealed class CommandTests : IDisposable
{
    private static readonly CommandCaller Ann = CommandCaller.Agent("ann", "1");

    private readonly ICommandGateway _gateway;
    private readonly ScriptHost _host = new();

    public CommandTests()
    {
        _gateway = _host.Packet.GetSingleton<ICommandGateway>();
    }

    public void Dispose()
    {
        _host.Dispose();
    }

    private CommandResult Call(string name, object? arguments = null)
    {
        return _gateway.Invoke(Ann, name, arguments == null ? default : JsonSerializer.SerializeToElement(arguments));
    }

    private JsonElement Do(string name, object? arguments = null)
    {
        var result = Call(name, arguments);
        Assert.True(result.Status == CommandStatus.Success, result.Message);
        return Assert.IsType<JsonElement>(result.Data);
    }

    [Fact]
    public void AgentsAreOfferedEveryScriptCommand()
    {
        var offered = _gateway.List(Ann).Select(command => command.Descriptor).Where(command => command.Name.StartsWith("script", StringComparison.Ordinal)).ToList();
        Assert.Equal(["script-boxes", "script-change", "script-check", "script-edit", "script-new", "script-open", "script-pause", "script-play", "script-redo", "script-restart", "script-show", "script-start", "script-status", "script-step", "script-stop",
                "script-undo"],
            offered.Select(command => command.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["script-boxes", "script-check", "script-show", "script-status"], offered.Where(command => command.Access == CommandAccess.Read).Select(command => command.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void AnAgentWritesAScript_RunsIt_ChangesIt_AndUndoesIt()
    {
        Assert.Contains("No script was started", Call("script-status").Message);
        Do("file-write", new { path = "scripts/life.script", content = ScriptHost.Sample("life") });
        Assert.True(Do("script-check", new { script = "life" }).GetProperty("can_run").GetBoolean());
        Do("script-start", new { script = "life", speed = 0, ticks = 31 });
        var status = Do("script-status", new { wait = 30 });
        Assert.Equal(("paused", 31), (status.GetProperty("state").GetString(), status.GetProperty("ticks").GetInt32()));
        Assert.Equal("41", status.GetProperty("variables")[0].GetProperty("value").GetString());

        Do("file-write", new { path = "scripts/life.script", content = ScriptHost.Sample("life").Replace("\"green\"", "\"red\""), overwrite = true });
        Do("script-change");
        Do("script-step", new { ticks = 2 });
        Do("script-status", new { wait = 30 });
        Do("script-stop");
        Assert.Contains("\"red\"", _host.State());
        Do("level-history", new { @do = "undo" });
        Assert.Empty(_host.Level.Objects());
    }

    [Fact]
    public void AMistakeIsSaidWhenTheFileIsWritten()
    {
        var written = Call("file-write", new { path = "scripts/bad.script", content = "{\"fluint_script\":1}\n{\"name\":\"a\",\"box\":\"strt\"}\n" });
        Assert.Contains("cannot be run: a: There is no box \"strt\"", written.Message);
        Assert.Contains("Did you mean \"start\"", Call("script-check", new { script = "bad" }).Message);
        Assert.Equal(CommandStatus.Failure, Call("script-start", new { script = "bad" }).Status);
    }

    [Fact]
    public void SettingsAreJson()
    {
        Do("file-write", new { path = "scripts/fire.script", content = ScriptHost.Sample("fire") });
        var status = Do("script-start", new { script = "fire", ticks = 0, settings = new { Catch = 0.9 } });
        Assert.Equal("fire", Path.GetFileNameWithoutExtension(status.GetProperty("script").GetString()));
        Assert.Contains("from 0 to 1", Call("script-start", new { script = "fire", settings = new { Catch = 9 } }).Message);
    }

    [Fact]
    public void TheBoxesAreDescribed()
    {
        var boxes = Do("script-boxes").GetProperty("boxes").EnumerateArray().ToList();
        Assert.Contains(boxes, box => box.GetProperty("name").GetString() == "every-cell" && box.GetProperty("is_event").GetBoolean());
        var chance = boxes.Single(box => box.GetProperty("name").GetString() == "chance");
        Assert.False(chance.GetProperty("needs_dot_net").GetBoolean());
        Assert.All(boxes.Where(box => !box.GetProperty("name").GetString()!.StartsWith("test-", StringComparison.Ordinal)), box => Assert.NotEqual("", box.GetProperty("about").GetString()));
        Assert.All(boxes.Where(box => !box.GetProperty("name").GetString()!.StartsWith("test-", StringComparison.Ordinal)).SelectMany(box => box.GetProperty("inputs").EnumerateArray()),
            input => Assert.True(input.GetProperty("about").GetString() is { Length: > 0 } || input.GetProperty("name").GetString() is "cell" or "block" or "except" or "at" or "from" or "list" or "item" or "otherwise" or "a" or "b" or "number", input.ToString()));
    }
}
