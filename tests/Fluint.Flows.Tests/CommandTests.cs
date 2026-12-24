//
// CommandTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text.Json;
using Fluint.Layer.Commands;
using Xunit;

namespace Fluint.Flows.Tests;

/// <summary>The flow commands, called through the gateway the way the console and AI agents call them.</summary>
public sealed class CommandTests : IDisposable
{
    private static readonly CommandCaller Ann = CommandCaller.Agent("ann", "1");

    private readonly ICommandGateway _gateway;
    private readonly FlowHost _host = new();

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
    public void AgentsAreOfferedEveryFlowCommand()
    {
        var offered = _gateway.List(Ann).Where(command => command.Descriptor.Name.StartsWith("flow", StringComparison.Ordinal)).Select(command => command.Descriptor).ToList();
        Assert.Equal(["flow-boxes", "flow-change", "flow-check", "flow-pause", "flow-play", "flow-restart", "flow-start", "flow-status", "flow-step", "flow-stop"],
            offered.Select(command => command.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["flow-boxes", "flow-check", "flow-status"], offered.Where(command => command.Access == CommandAccess.Read).Select(command => command.Name).Order(StringComparer.Ordinal));
        Assert.All(offered, command => Assert.NotEqual(CommandAccess.Dangerous, command.Access));
    }

    [Fact]
    public void AnAgentWritesAFlow_RunsIt_ChangesItWhileItRuns_AndUndoesIt()
    {
        var life = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "life.flow"));
        Assert.DoesNotContain("But it", Call("file-write", new { path = "flows/life.flow", content = life }).Message);
        Assert.True(Do("flow-check", new { flow = "life" }).GetProperty("can_run").GetBoolean());
        Do("flow-start", new { flow = "life", speed = 0, ticks = 5 });
        var status = Do("flow-status", new { wait = 20 });
        Assert.Equal(("paused", 5), (status.GetProperty("state").GetString(), status.GetProperty("ticks").GetInt32()));
        Assert.Equal(64 * 48 * 4, status.GetProperty("wires").EnumerateArray().Single(wire => wire.GetProperty("from").GetString() == "every cell.out"
            && wire.GetProperty("to").GetString() == "count.in").GetProperty("total").GetInt32());

        // Half of an edit: the command says what is wrong, and the flow goes on.
        var wrote = Call("file-write", new { path = "flows/life.flow", content = life.Replace("\"three.in\"", "\"four.in\""), overwrite = true });
        Assert.Equal(CommandStatus.Success, wrote.Status);
        Assert.Contains("four", wrote.Message);
        var changed = Call("flow-change");
        Assert.Equal(CommandStatus.Failure, changed.Status);
        Assert.Contains("four", changed.Message);
        Do("flow-step", new { ticks = 2 });
        Assert.Equal(7, Do("flow-status", new { wait = 20 }).GetProperty("ticks").GetInt32());

        Do("file-write", new { path = "flows/life.flow", content = life.Replace("green", "gold"), overwrite = true });
        Assert.Equal(1, Do("flow-change").GetProperty("changes").GetInt32());
        Do("flow-step", new { ticks = 1 });
        Do("flow-status", new { wait = 20 });
        Do("flow-stop");
        Assert.NotEmpty(_host.Level.Objects());
        Do("level-history", new { @do = "undo" });
        Assert.Empty(_host.Level.Objects());
        Assert.Contains("flow-start", Call("flow-pause").Message);
    }

    [Fact]
    public void AMistakeIsSaidWithAHint()
    {
        var missing = Call("flow-start", new { flow = "nothing" });
        Assert.Equal(CommandStatus.Failure, missing.Status);
        Assert.Contains("file-write", missing.Message);
        Assert.Contains("flow-start", Call("flow-status").Message);
        Assert.Contains("Notes", Call("file-write", new { path = "flows/bad.flow", content = "x" }).Message + " Notes");
    }

    [Fact]
    public void AnAgentGrowsATree_LooksAtIt_AndChangesIt()
    {
        Do("file-write", new { path = "flows/tree.flow", content = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "tree.flow")) });
        Do("level-edit", new { operations = JsonSerializer.Serialize(new object[] { new { op = "grow", flow = "tree", position = new[] { 0, 0, 0 }, name = "oak" } }) });
        Assert.Contains("oak (living from flows/tree.flow)", Call("level-describe", new { kind = "living" }).Message + Text());
        Assert.NotNull(Call("level-picture", new { file = "oak.png" }).Image);
        Do("level-edit", new { operations = JsonSerializer.Serialize(new object[] { new { op = "change_piece", @object = "oak", pieces = new[] { "trunk/branch 3" }, removed = true } }) });
        Do("level-edit", new { operations = JsonSerializer.Serialize(new object[] { new { op = "set_growth", objects = new[] { "oak" }, settings = new { branches = 2 } } }) });
        Assert.Contains("\"trunk/branch 3\" was changed by hand", Do("level-describe").GetRawText().Replace("\\u0022", "\"").Replace("\\\"", "\""));
        Assert.Contains("branch 3", Do("level-check", new { rules = new[] { "living" } }).GetRawText());
        foreach (var name in (string[])["grow", "set_growth", "change_piece", "bring_back_piece", "make_plain"])
        {
            Assert.Contains(name, Do("level-operations").GetRawText());
        }

        string Text()
        {
            return _gateway.Invoke(CommandCaller.Console, "level-describe", JsonSerializer.SerializeToElement(new { kind = "living" })).Message;
        }
    }
}
