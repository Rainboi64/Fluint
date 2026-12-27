//
// CommandTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text;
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
        Assert.Equal(["script-boxes", "script-check", "script-edit", "script-new", "script-open", "script-redo", "script-show", "script-undo"], offered.Select(command => command.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["script-boxes", "script-check", "script-show"], offered.Where(command => command.Access == CommandAccess.Read).Select(command => command.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void AnAgentDrawsAMaterial_AndTakesItBack()
    {
        Do("script-new", new { script = "wood" });
        var changed = Do("script-edit", new
        {
            script = "wood", changes = JsonSerializer.Deserialize<JsonElement>("""
                [{"op":"add_box","box":"point"},{"op":"add_box","box":"noise","name":"rings","set":{"size":0.2}},{"op":"add_box","box":"surface"},
                 {"op":"connect","from":"point.at","to":"rings.at"},{"op":"connect","from":"rings","to":"surface.roughness"}]
                """)
        });
        Assert.True(changed.GetProperty("works").GetBoolean());
        Assert.True(Do("script-check", new { script = "wood" }).GetProperty("works").GetBoolean());
        Assert.Contains("\"from\":{\"roughness\":\"rings\"}", Call("script-show", new { script = "wood" }).Message);

        Assert.Equal(CommandStatus.Failure, Call("script-edit", new { script = "wood", changes = JsonSerializer.Deserialize<JsonElement>("""{"op":"connect","from":"nobody","to":"surface.glow"}""") }).Status);
        Do("script-undo", new { script = "wood" });
        Assert.DoesNotContain("rings", Encoding.UTF8.GetString(_host.Project.Read("materials/wood.script")));
        Do("script-redo", new { script = "wood" });
        Assert.Contains("rings", Encoding.UTF8.GetString(_host.Project.Read("materials/wood.script")));
    }

    [Fact]
    public void AMistakeIsSaidWhenTheFileIsWritten()
    {
        var written = Call("file-write", new { path = "materials/bad.script", content = "{\"fluint_script\":1}\n{\"name\":\"a\",\"box\":\"surfce\"}\n" });
        Assert.Contains("There is no box \"surfce\"", written.Message);
        Assert.Contains("Did you mean \"surface\"", Call("script-check", new { script = "bad" }).Message);
        Assert.False(Do("script-check", new { script = "bad" }).GetProperty("works").GetBoolean());
    }

    [Fact]
    public void WhatAGraphicsCardCannotDoIsAMistakeToo()
    {
        _host.Write("materials/slow.script", """
            {"variable":"sum","type":"number","per":"run"}
            {"name":"p","box":"point","then":"loop"}
            {"name":"loop","box":"repeat","set":{"times":5000},"then":{"after":"surface"}}
            {"name":"surface","box":"surface"}
            """);
        Assert.Contains("It goes around up to 5000 times", Call("script-check", new { script = "slow" }).Message);
    }

    [Fact]
    public void TheBoxesAreDescribed()
    {
        var boxes = Do("script-boxes").GetProperty("boxes").EnumerateArray().ToList();
        Assert.Contains(boxes, box => box.GetProperty("name").GetString() == "surface");
        Assert.Contains(boxes, box => box.GetProperty("name").GetString() == "noise" && box.GetProperty("only_calculates").GetBoolean());
        Assert.All(boxes, box => Assert.NotEqual("", box.GetProperty("about").GetString()));
        Assert.All(boxes.SelectMany(box => box.GetProperty("inputs").EnumerateArray()),
            input => Assert.True(input.GetProperty("about").GetString() is { Length: > 0 } || input.GetProperty("name").GetString()!.Length == 1, input.ToString()));
    }
}
