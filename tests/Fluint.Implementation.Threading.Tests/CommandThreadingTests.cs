using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Commands;
using Fluint.Layer.Threading;
using Fluint.SDK.Commands.Base;

namespace Fluint.Implementation.Threading.Tests;

public class CommandThreadingTests
{
    private static ICommandRunner Parser(ModulePacket packet) => packet.CreateScoped<ICommandRunner>();

    private static IMainThreadDispatcher Dispatcher(ModulePacket packet) =>
        packet.GetSingleton<IMainThreadDispatcher>();

    [Fact]
    public void Command_RunFromAnotherThread_ExecutesOnTheLoopThread_AndReturnsItsResult()
    {
        var packet = TestPacket.Create(typeof(WhereAmI));
        using var loop = new TestLoop(Dispatcher(packet), continuous: true);

        var result = Parser(packet).Run("whereami", []);

        Assert.Equal(CommandStatus.Success, result.Status);
        Assert.Equal(loop.ThreadId, result.Data);
        Assert.NotEqual(Environment.CurrentManagedThreadId, result.Data);
    }

    [Fact]
    public void Gateway_InvokedFromAnotherThread_RunsTheCommandOnTheLoopThread_AndRecordsWhoAsked()
    {
        var packet = TestPacket.Create(typeof(WhereAmI));
        using var loop = new TestLoop(Dispatcher(packet), continuous: true);
        var gateway = packet.GetSingleton<ICommandGateway>();
        var agent = CommandCaller.Agent("test-agent", "session-1");

        // This thread plays the part of the MCP server's request thread.
        var result = gateway.Invoke(agent, "whereami", default(System.Text.Json.JsonElement));

        Assert.Equal(CommandStatus.Success, result.Status);
        Assert.Equal(loop.ThreadId, result.Data);
        Assert.NotEqual(Environment.CurrentManagedThreadId, result.Data);

        // The command ran on the loop's thread and still knew who called it from this one.
        Assert.Equal(agent, packet.GetInstances<WhereAmI>().Single().LastCaller);
        Assert.Null(CommandContext.Current);

        var entry = Assert.Single(((RecordingAuditLog)packet.Resolve<ICommandAuditLog>()).Entries);
        Assert.Equal(agent, entry.Caller);
        Assert.Equal("whereami", entry.Command);
        Assert.Equal(CommandAuditOutcome.Ran, entry.Outcome);
    }

    [Fact]
    public void Async_StartedByAnAgent_RunsItsCommandOnTheLoopThread_StillAsThatAgent()
    {
        var packet = TestPacket.Create(typeof(Async), typeof(WhereAmI));
        packet.GetSingleton<Fluint.Layer.Configuration.IConfigurationManager>()
            .Get<Fluint.SDK.Base.CommandGatewayConfiguration>().AllowedForAgents.Add("async");

        using var loop = new TestLoop(Dispatcher(packet), continuous: true);
        var agent = CommandCaller.Agent("test-agent", "session-1");
        var command = packet.GetInstances<WhereAmI>().Single();

        var result = packet.GetSingleton<ICommandGateway>().Invoke(agent, "async", (string[])["whereami"]);

        Assert.Equal(CommandStatus.Success, result.Status);
        Assert.True(command.Ran.Wait(TimeSpan.FromSeconds(10)));

        // Two hops away from the request: a thread started by 'async', then the loop's thread.
        Assert.Equal(loop.ThreadId, command.LastThreadId);
        Assert.Equal(agent, command.LastCaller);
    }

    [Fact]
    public void Gateway_CommandMarkedCaller_RunsOnTheCallingThread()
    {
        var packet = TestPacket.Create(typeof(WhereAmIOnCaller));

        // The loop is bound but never runs a frame: if the command went through the queue, this would hang.
        using var loop = new TestLoop(Dispatcher(packet));

        var result = packet.GetSingleton<ICommandGateway>()
            .Invoke(CommandCaller.Agent("test-agent", null), "whereami-caller", default(System.Text.Json.JsonElement));

        Assert.Equal(Environment.CurrentManagedThreadId, result.Data);
    }

    [Fact]
    public void Command_WaitsInTheQueue_UntilTheLoopRunsAFrame()
    {
        var packet = TestPacket.Create(typeof(WhereAmI));
        using var loop = new TestLoop(Dispatcher(packet));
        var command = packet.GetInstances<WhereAmI>().Single();

        CommandResult result = null;

        var console = new Thread(() => result = Parser(packet).Run("whereami", []));
        console.Start();

        // The console thread blocks on its queued command; nothing runs until the loop draws a frame.
        OtherThread.WaitUntilBlocked(console);
        Assert.Equal(0, command.Ran.CurrentCount);

        var ran = 0;
        while (!console.Join(TimeSpan.FromMilliseconds(5)))
        {
            ran += loop.RunFrame();
        }

        Assert.Equal(1, ran);
        Assert.Equal(loop.ThreadId, result.Data);
    }

    [Fact]
    public void CommandMarkedCaller_RunsOnTheThreadThatIssuedIt()
    {
        var packet = TestPacket.Create(typeof(WhereAmIOnCaller));

        // The loop is bound but never runs a frame: if the command went through the queue, this would hang.
        using var loop = new TestLoop(Dispatcher(packet));

        var result = Parser(packet).Run("whereami-caller", []);

        Assert.Equal(Environment.CurrentManagedThreadId, result.Data);
    }

    [Fact]
    public void WithoutAWindowLoop_CommandRunsInline()
    {
        // This is --sdk mode: nothing ever binds the dispatcher.
        var packet = TestPacket.Create(typeof(WhereAmI));

        var result = Parser(packet).Run("whereami", []);

        Assert.Equal(CommandStatus.Success, result.Status);
        Assert.Equal(Environment.CurrentManagedThreadId, result.Data);
    }

    [Fact]
    public void ThrowingCommand_ComesBackAsAFailure_AndTheLoopSurvives()
    {
        var packet = TestPacket.Create(typeof(Boom), typeof(WhereAmI));
        using var loop = new TestLoop(Dispatcher(packet), continuous: true);
        var parser = Parser(packet);

        var failed = parser.Run("boom", []);
        var next = parser.Run("whereami", []);

        Assert.Equal(CommandStatus.Failure, failed.Status);
        Assert.Equal("boom", failed.Message);
        Assert.Equal(CommandStatus.Success, next.Status);
    }

    [Fact]
    public void WindowClosing_WhileACommandIsQueued_ReturnsAFailureInsteadOfHanging()
    {
        var packet = TestPacket.Create(typeof(WhereAmI));
        var loop = new TestLoop(Dispatcher(packet));
        CommandResult result = null;

        var console = new Thread(() => result = Parser(packet).Run("whereami", []));
        console.Start();

        // Wait until the console thread is blocked on its queued command, then close the "window" without
        // ever running a frame.
        OtherThread.WaitUntilBlocked(console);
        loop.Dispose();

        Assert.True(console.Join(TimeSpan.FromSeconds(10)), "The console thread is still waiting.");
        Assert.Equal(CommandStatus.Failure, result.Status);
        Assert.Equal(0, packet.GetInstances<WhereAmI>().Single().Ran.CurrentCount);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyCommand_IsIgnored(string command)
    {
        var parser = Parser(TestPacket.Create(typeof(WhereAmI)));

        Assert.Equal(CommandStatus.Unknown, parser.Run(command, (string[])null).Status);
    }

    [Fact]
    public void Help_AnswersForNoCommand_AnUnknownCommand_AndAKnownOne()
    {
        var parser = Parser(TestPacket.Create(typeof(WhereAmI)));

        Assert.Equal(CommandStatus.Success, parser.Run("help", []).Status);
        Assert.Equal(CommandStatus.Failure, parser.Run("help", ["no-such-command"]).Status);

        var help = parser.Run("help", ["whereami"]);
        Assert.Equal(CommandStatus.Success, help.Status);
        Assert.Contains("usage:  whereami [note...]", help.Message);
    }

    [Fact]
    public void CommandReturningNull_IsTreatedAsUnknown()
    {
        var parser = Parser(TestPacket.Create(typeof(ReturnsNothing)));

        Assert.Equal(CommandStatus.Unknown, parser.Run("nothing", []).Status);
    }

    [Theory]
    [InlineData("\"\"")]
    [InlineData("\"\" \"\"")]
    [InlineData("   ")]
    [InlineData("")]
    public void Listener_InputWithNoCommandInIt_DoesNotThrow(string input)
    {
        var listener = TestPacket.Create(typeof(WhereAmI)).CreateScoped<ICommandConsole>();

        listener.Execute(input);
    }

    [Fact]
    public void Listener_Execute_RunsTheCommand()
    {
        var packet = TestPacket.Create(typeof(WhereAmI));
        var listener = packet.CreateScoped<ICommandConsole>();

        listener.Execute("whereami \"some argument\"");

        Assert.Equal(Environment.CurrentManagedThreadId, packet.GetInstances<WhereAmI>().Single().LastThreadId);
    }

    [Fact]
    public void Async_WithoutArguments_ReturnsAnError()
    {
        var packet = TestPacket.Create(typeof(Async));

        var result = Parser(packet).Run("async", []);

        Assert.Equal(CommandStatus.Failure, result.Status);
        Assert.Contains("usage", result.Message);
    }

    [Fact]
    public void Async_RunsTheCommandWithoutBlocking_AndStillOnTheLoopThread()
    {
        var packet = TestPacket.Create(typeof(Async), typeof(WhereAmI));
        using var loop = new TestLoop(Dispatcher(packet));
        var command = packet.GetInstances<WhereAmI>().Single();

        // Returns although no frame has run yet: 'async' itself does not wait for the command.
        var result = Parser(packet).Run("async", ["whereami"]);
        Assert.Equal(CommandStatus.Success, result.Status);

        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!command.Ran.Wait(TimeSpan.FromMilliseconds(10)) && DateTime.UtcNow < deadline)
        {
            loop.RunFrame();
        }

        Assert.Equal(loop.ThreadId, command.LastThreadId);
    }

    [Fact]
    public void Async_FailingCommand_IsLogged_NotThrownOnItsThread()
    {
        var packet = TestPacket.Create(typeof(Async), typeof(Boom));
        var logger = (RecordingLogger)packet.GetSingleton<Fluint.Layer.Diagnostics.ILogger>();

        Parser(packet).Run("async", ["boom"]);

        // An exception escaping the thread would end the test process instead of reaching the logger.
        Assert.True(logger.ErrorLogged.Wait(TimeSpan.FromSeconds(10)), "The failure was not logged.");
        Assert.Contains("boom", Assert.Single(logger.Errors));
    }
}
