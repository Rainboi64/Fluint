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
        Assert.Equal(["script-boxes", "script-change", "script-check", "script-edit", "script-from-flow", "script-new", "script-objects", "script-open", "script-pause", "script-play",
                "script-redo", "script-restart", "script-show", "script-start", "script-status", "script-step", "script-stop", "script-tell", "script-undo", "script-values"],
            offered.Select(command => command.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["script-boxes", "script-check", "script-objects", "script-show", "script-status", "script-values"], offered.Where(command => command.Access == CommandAccess.Read).Select(command => command.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void AllOldFlowsOfAProjectBecomeScripts()
    {
        Assert.Contains("no old flows", Call("script-from-flow").Message);
        _host.Write("flows/life.flow", OldFlowTests.OldSample("life"));
        _host.Write("flows/more/odd.flow", "{\"fluint_flow\":1}\n{\"name\":\"go\",\"box\":\"start\",\"to\":{\"out\":[\"all.in\"]}}\n{\"name\":\"all\",\"box\":\"count\"}");
        _host.Write("flows/broken.flow", "{");
        var answer = Call("script-from-flow");
        Assert.True(answer.Status == CommandStatus.Success, answer.Message);
        Assert.Contains("flows/life.flow is now scripts/life.script.", answer.Message);
        Assert.Contains("all: It counted everything that came at once.", answer.Message); // Box by box.
        Assert.Contains("flows/broken.flow: ", answer.Message);
        Assert.True(Do("script-check", new { script = "life" }).GetProperty("can_run").GetBoolean());
        Assert.Contains("flows/life.flow", Do("files", new { folder = "flows" }).GetRawText());
        Assert.Contains("was already turned into", Call("script-from-flow", new { flow = "life" }).Message);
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
    public void AnAgentPutsAScriptOnAnObject_PlaysTheLevel_AndTalksToIt()
    {
        Do("file-write", new { path = "scripts/hear.script", content = """
            {"fluint_script":1}
            {"variable":"Heard","type":"text"}
            {"variable":"Loud","type":"number","setting":true,"default":1,"max":10}
            {"name":"told","box":"told","then":"keep"}
            {"name":"keep","box":"set:Heard","from":{"to":"told.message"}}
            """ });
        Do("level-edit", new { operations = JsonSerializer.Deserialize<JsonElement>("""
            [{"op":"create_box","name":"a","min":[0,0,0],"max":[1,1,1]},{"op":"create_box","name":"b","min":[2,0,0],"max":[3,1,1]},
             {"op":"add_script","objects":["a","b"],"script":"hear"},{"op":"set_script","objects":["b"],"script":"hear","set":{"Loud":3}}]
            """) });
        Assert.Contains("Nobody listens", Call("script-tell", new { message = "hello" }).Message);
        var scripts = Do("script-objects").GetProperty("scripts");
        Assert.Equal(2, scripts.GetArrayLength());
        Assert.Equal(3, scripts[1].GetProperty("settings").GetProperty("Loud").GetInt32());

        Do("machine-run", new { to = 0.1 });
        Do("script-tell", new { message = "hello", to = "b" });
        Assert.Contains("nobody", Call("script-tell", new { message = "hello", to = "nobody" }).Message);
        Do("machine-run", new { to = 0.2 });
        Assert.Contains("hello", Call("script-objects").Message);
        Assert.Single(_host.Packet.GetSingleton<Fluint.Layer.Scripts.ILevelScripts>().Inspect(_host.Level).Actors, actor => actor.Variables.Any(variable => variable.Value == "\"hello\""));

        // A file that is used cannot go without a word, and a broken one is found by the check of the level.
        Assert.Contains("hear", Call("file-delete", new { path = "scripts/hear.script" }).Message);
        Assert.Equal(CommandStatus.Success, Call("machine-stop").Status);
        Do("file-write", new { path = "scripts/hear.script", content = "nonsense", overwrite = true });
        Assert.Contains("hear.script", Do("level-check").ToString());
    }

    [Fact]
    public void SeveralPlayAtOnce_AndEachIsAddressedByItsName()
    {
        Do("level-edit", new { operations = new[] { new { op = "create_box", min = new[] { 0, 0, 0 }, max = new[] { 1, 1, 1 } } } });
        Do("file-write", new { path = "scripts/paint.script", content = """
            {"fluint_script":1,"beat":0.1}
            {"variable":"with","type":"text","setting":true,"default":"stone"}
            {"name":"beat","box":"every-block","then":"paint"}
            {"name":"with","box":"get:with"}
            {"name":"paint","box":"set-material","from":{"material":"with"}}
            """ });
        Assert.Equal("paint", Do("script-start", new { script = "paint", speed = 0, ticks = 0 }).GetProperty("name").GetString());
        Assert.Equal("paint 2", Do("script-start", new { script = "paint", speed = 0, ticks = 0, settings = new { with = "brick" } }).GetProperty("name").GetString());
        Assert.Equal("glass", Do("script-start", new { script = "paint", speed = 0, ticks = 0, settings = new { with = "glass" }, name = "glass" }).GetProperty("name").GetString());
        Assert.Equal(["paint", "paint 2", "glass"], Names(Do("script-status")));

        // Without a name it is not clear which one is meant, and the answer says which there are.
        var unclear = Call("script-stop");
        Assert.Equal(CommandStatus.Failure, unclear.Status);
        Assert.Contains("\"paint\", \"paint 2\", \"glass\"", unclear.Message);
        Assert.Equal(CommandStatus.Failure, Call("script-pause", new { name = "wood" }).Status);

        Do("script-step", new { name = "paint 2" });
        Assert.Equal(1, Do("script-status", new { name = "paint 2", wait = 30 }).GetProperty("ticks").GetInt32());
        Assert.Equal(0, Do("script-status", new { name = "paint" }).GetProperty("ticks").GetInt32());
        Do("script-stop", new { name = "glass", undo = true });
        Assert.Equal("stopped", Do("script-stop", new { name = "paint 2" }).GetProperty("state").GetString());
        Assert.Contains("brick", _host.State());

        Do("script-start", new { script = "paint", speed = 0, ticks = 0, name = "again" });
        Assert.Equal(["paint", "again"], Names(Do("script-stop", new { all = true })));
        Assert.Contains("brick", _host.State()); // Those two have not done anything.

        static IEnumerable<string?> Names(JsonElement data)
        {
            return data.GetProperty("scripts").EnumerateArray().Select(script => script.GetProperty("name").GetString());
        }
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

    [Fact]
    public void AnAgentSeesWhoDoesWhatWithSharedValues()
    {
        _host.Write("scripts/rain.script", """
            {"fluint_script":1,"beat":0.1,"grid":{"name":"ground","size":[4,1,4]}}
            {"variable":"Water","type":"number","per":"cell","of":"level","max":9}
            {"variable":"Days","type":"whole","of":"level"}
            {"name":"cells","box":"every-cell","then":"more"}
            {"name":"more","box":"increase:Water","set":{"by":1}}
            {"name":"beat","box":"beat","then":"count"}
            {"name":"days","box":"get:Days"}
            {"name":"next","box":"plus","from":{"a":"days"},"set":{"b":1}}
            {"name":"count","box":"set:Days","from":{"to":"next"}}
            """);
        foreach (var name in new[] { "one", "two" })
        {
            _host.Do($$"""{"op":"create_box","name":"{{name}}","min":[0,0,0],"max":[1,1,1]}""");
            _host.Do($$"""{"op":"add_script","script":"rain","objects":["{{name}}"]}""");
        }

        var text = Call("script-values").Message;
        Assert.Contains("2 shared values.", text);
        Assert.Contains("Water: number in every cell of ground", text);
        Assert.Contains("at most 9, brought by a script", text);
        Assert.Contains("scripts/rain.script adds: one, two", text);
        Assert.Contains("scripts/rain.script reads, sets: one, two", text);
        Assert.Contains("grid ground: 4 x 1 x 4 cells of 1 m", text);
        var data = Do("script-values", new { name = "days" });
        Assert.Equal(2, Assert.Single(data.GetProperty("values").EnumerateArray()).GetProperty("users").GetArrayLength());

        _host.Packet.GetSingleton<Fluint.Layer.Machines.ILevelRunner>().RunTo(_host.Level, 0.35);
        Assert.Contains("Days: whole, starts with 0, brought by a script, now 3", Call("script-values").Message);
        Assert.Contains("something in 16 cells", Call("script-values").Message);
    }
}
