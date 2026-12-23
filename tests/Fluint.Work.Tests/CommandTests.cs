using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Work;
using Fluint.SDK.Base;
using Fluint.Work.Commands;

namespace Fluint.Work.Tests;

/// <summary>The job commands, run the way the console and an agent run them.</summary>
public sealed class CommandTests : IDisposable
{
    private readonly Bench _bench = new();
    private readonly ModulePacket _packet;
    private readonly CommandRegistry _registry;
    private readonly CommandRunner _runner;

    public CommandTests()
    {
        var modules = new ModuleCollection();
        modules.AddInstance<IWorkQueue>(_bench.Queue);

        foreach (var type in typeof(WorkAdd).Assembly.GetTypes()
                     .Where(type => !type.IsAbstract && typeof(ICommand).IsAssignableFrom(type)))
        {
            modules.AddInstanced(type);
        }

        modules.AddInstanced(typeof(ListedHandler));
        _packet = modules.GenerateModulePacket(null);
        _registry = new CommandRegistry(_packet);
        _runner = new CommandRunner(_registry);
        _bench.Handle("echo", work => work.Data<JsonElement>());
        _bench.Handle("broken", _ => throw new IOException("bad disk"));
        _bench.Queue.Start();
    }

    public void Dispose()
    {
        _packet.Dispose();
        _bench.Dispose();
    }

    private CommandResult Run(string name, params string[] words)
    {
        return _runner.Run(name, words);
    }

    private JsonElement Data(string name, params string[] words)
    {
        var result = Run(name, words);
        Assert.True(result.Status == CommandStatus.Success, result.Message);
        // The gateway sends the data as JSON, so it has to survive that.
        return JsonSerializer.SerializeToElement(result.Data);
    }

    [Fact]
    public void AJobAddedByAnAgent_IsRecordedForThatAgentAndSession()
    {
        var agent = new CommandContext(CommandCaller.Agent("builder", "session-7"),
            (_, _) => CommandResult.Error("not used"), (_, _) => CommandResult.Error("not used"));

        var result = _runner.Run("work-add", ["echo", "{}"], agent);
        Assert.True(result.Status == CommandStatus.Success, result.Message);

        var origin = _bench.Queue.Get("1").Origin;
        Assert.Equal(new WorkOrigin(WorkOriginKind.Agent, "builder", "session-7"), origin);
    }

    [Fact]
    public void AddWaitShowList_FollowAJobFromStartToEnd()
    {
        var added = Data("work-add", "echo", """{"path":"a b.obj"}""", "--priority", "3");
        Assert.True(added.GetProperty("added").GetBoolean());
        Assert.Equal("1", added.GetProperty("job").GetProperty("id").GetString());

        Assert.Equal("a b.obj", Data("work-wait", "1").GetProperty("result").GetProperty("path").GetString());

        var shown = Data("work-show", "1");
        Assert.Equal(3, shown.GetProperty("priority").GetInt32());
        Assert.Equal("console", shown.GetProperty("job").GetProperty("origin").GetProperty("kind").GetString());
        Assert.StartsWith("console-", shown.GetProperty("job").GetProperty("origin").GetProperty("sessionId").GetString());
        Assert.Contains("a b.obj", Run("work-show", "1").Message);

        Assert.Equal(1, Data("work-list", "--state", "completed").GetProperty("total").GetInt32());
        Assert.Equal(0, Data("work-list", "--state", "failed").GetProperty("total").GetInt32());
        Assert.Equal(1, Data("work-queues")[0].GetProperty("counts").GetProperty("completed").GetInt32());
        Assert.Equal(1, Data("work-clean", "default").GetProperty("deleted").GetInt32());
        Assert.Equal("No jobs.", Run("work-list").Message);
    }

    [Fact]
    public void AnAgentsJson_BindsLikeConsoleWords()
    {
        var arguments = JsonSerializer.SerializeToElement(new { name = "echo", data = "[1,2]", id = "mine" });

        Assert.Equal(CommandStatus.Success, _runner.Run("work-add", arguments).Status);
        Assert.Contains("already exists", _runner.Run("work-add", arguments).Message);
        Assert.Equal(2, Data("work-wait", "mine").GetProperty("result").GetArrayLength());
    }

    [Fact]
    public void AFailedJob_IsAFailedWait_AndCanBeRetried()
    {
        Run("work-add", "broken");
        var waited = Run("work-wait", "1");
        Assert.Equal(CommandStatus.Failure, waited.Status);
        Assert.Contains("bad disk", waited.Message);

        Assert.Equal(CommandStatus.Success, Run("work-retry", "1").Status);
        Assert.Contains("bad disk", Run("work-wait", "1").Message);
        Assert.Equal(CommandStatus.Failure, Run("work-cancel", "1").Status);
    }

    [Fact]
    public void PauseCancelResume_Work()
    {
        Run("work-pause", "default");
        Run("work-add", "echo");
        Run("work-add", "echo");
        Assert.Contains("(paused)", Run("work-queues").Message);
        Assert.Contains("has not finished", Run("work-wait", "1", "--timeout", "0").Message);

        Assert.Contains("is cancelled", Run("work-cancel", "1").Message);
        Run("work-resume", "default");
        Assert.Equal(CommandStatus.Success, Run("work-wait", "2").Status);
    }

    [Fact]
    public void Schedules_CanBeSetListedAndRemoved()
    {
        Assert.Contains("runs next at", Run("work-schedule", "tick", "echo", "--every", "60").Message);
        Assert.Equal(60, Data("work-schedules")[0].GetProperty("everySeconds").GetDouble());
        Assert.Equal(CommandStatus.Failure, Run("work-schedule", "bad", "echo").Status);
        Assert.Equal(CommandStatus.Success, Run("work-unschedule", "tick").Status);
        Assert.Equal(CommandStatus.Failure, Run("work-unschedule", "tick").Status);
    }

    [Fact]
    public void Promote_RunsADelayedJobNow()
    {
        Run("work-add", "echo", "--delay", "3600");
        Assert.Equal(CommandStatus.Success, Run("work-promote", "1").Status);
        Assert.Equal(CommandStatus.Success, Run("work-wait", "1").Status);
        Assert.Contains("not delayed", Run("work-promote", "1").Message);
    }

    [Fact]
    public void Remove_DeletesOneJobOnly()
    {
        Run("work-add", "echo", "--delay", "3600");
        Run("work-add", "echo", "--delay", "3600");
        Assert.Equal(CommandStatus.Success, Run("work-remove", "1").Status);
        Assert.Equal(CommandStatus.Failure, Run("work-remove", "1").Status);
        Assert.Equal("2", Data("work-list").GetProperty("jobs")[0].GetProperty("id").GetString());
        Assert.Equal(1, Data("work-list").GetProperty("total").GetInt32());
    }

    [Fact]
    public void Logs_ShowTheNewestLinesInOrder()
    {
        _bench.Handle("chatty", work =>
        {
            work.Log("one");
            work.Log("two");
            work.Log("three");
            return null;
        });
        Run("work-add", "chatty");
        Run("work-wait", "1");

        var lines = Data("work-logs", "1", "--lines", "2").EnumerateArray()
            .Select(line => line.GetProperty("message").GetString());
        Assert.Equal(["two", "three"], lines);
        Assert.Contains("no job 'x'", Run("work-logs", "x").Message);
    }

    [Fact]
    public void Handlers_AreListedWithTheirModule()
    {
        var handler = Assert.Single(Data("work-handlers").EnumerateArray());
        Assert.Equal("listed", handler.GetProperty("name").GetString());
        Assert.Equal("Fluint.Work.Tests", handler.GetProperty("module").GetString());
    }

    public sealed class ListedHandler : IWorkHandler
    {
        public string Name => "listed";

        public Task<object> RunAsync(IWorkContext work, CancellationToken cancellation)
        {
            return Task.FromResult<object>(null);
        }
    }

    [Fact]
    public void Mistakes_AreExplained()
    {
        Assert.Contains("not valid JSON", Run("work-add", "echo", "{path").Message);
        Assert.Contains("no job 'x'", Run("work-show", "x").Message);
        Assert.Contains("no job 'x'", Run("work-wait", "x").Message);
        Assert.Contains("cannot be deleted", Run("work-clean", "default", "active").Message);
        Assert.Contains("generated job id", Run("work-add", "echo", "--id", "7").Message);
    }

    [Theory]
    [InlineData("work-queues", CommandAccess.Read)]
    [InlineData("work-list", CommandAccess.Read)]
    [InlineData("work-show", CommandAccess.Read)]
    [InlineData("work-schedules", CommandAccess.Read)]
    [InlineData("work-logs", CommandAccess.Read)]
    [InlineData("work-handlers", CommandAccess.Read)]
    [InlineData("work-promote", CommandAccess.Write)]
    [InlineData("work-remove", CommandAccess.Dangerous)]
    [InlineData("work-cancel", CommandAccess.Write)]
    [InlineData("work-pause", CommandAccess.Write)]
    [InlineData("work-resume", CommandAccess.Write)]
    [InlineData("work-unschedule", CommandAccess.Write)]
    [InlineData("work-add", CommandAccess.Dangerous)]
    [InlineData("work-retry", CommandAccess.Dangerous)]
    [InlineData("work-schedule", CommandAccess.Dangerous)]
    [InlineData("work-clean", CommandAccess.Dangerous)]
    [InlineData("work-wait", CommandAccess.Dangerous)]
    public void AccessLevels_ArePinned(string name, CommandAccess access)
    {
        var descriptor = _registry.Find(name)?.Descriptor;
        Assert.NotNull(descriptor);
        Assert.Equal(access, descriptor.Access);
        Assert.Equal(CommandThread.Caller, descriptor.Thread);
        Assert.Equal(name is "work-show" or "work-logs", descriptor.Restricted);
        Assert.Equal(17, _registry.Commands.Count);
    }
}
