using Fluint.Layer.DependencyInjection;
using Fluint.Layer.SDK;
using Fluint.Layer.Threading;
using Fluint.SDK.Lambdas.Base;

namespace Fluint.Implementation.Threading.Tests;

public class LambdaThreadingTests
{
    private static ILambdaParser Parser(ModulePacket packet) => packet.CreateScoped<ILambdaParser>();

    private static IMainThreadDispatcher Dispatcher(ModulePacket packet) =>
        packet.GetSingleton<IMainThreadDispatcher>();

    [Fact]
    public void Lambda_RunFromAnotherThread_ExecutesOnTheLoopThread_AndReturnsItsResult()
    {
        var packet = TestPacket.Create(typeof(WhereAmI));
        using var loop = new TestLoop(Dispatcher(packet), continuous: true);

        var result = Parser(packet).Parse("whereami", []);

        Assert.Equal(LambdaStatus.Success, result.Status);
        Assert.Equal(loop.ThreadId, result.Data);
        Assert.NotEqual(Environment.CurrentManagedThreadId, result.Data);
    }

    [Fact]
    public void Lambda_WaitsInTheQueue_UntilTheLoopRunsAFrame()
    {
        var packet = TestPacket.Create(typeof(WhereAmI));
        using var loop = new TestLoop(Dispatcher(packet));
        var lambda = packet.GetInstances<WhereAmI>().Single();

        LambdaObject result = null;

        var console = new Thread(() => result = Parser(packet).Parse("whereami", []));
        console.Start();

        // The console thread blocks on its queued command; nothing runs until the loop draws a frame.
        OtherThread.WaitUntilBlocked(console);
        Assert.Equal(0, lambda.Ran.CurrentCount);

        var ran = 0;
        while (!console.Join(TimeSpan.FromMilliseconds(5)))
        {
            ran += loop.RunFrame();
        }

        Assert.Equal(1, ran);
        Assert.Equal(loop.ThreadId, result.Data);
    }

    [Fact]
    public void LambdaMarkedCaller_RunsOnTheThreadThatIssuedIt()
    {
        var packet = TestPacket.Create(typeof(WhereAmIOnCaller));

        // The loop is bound but never runs a frame: if the lambda went through the queue, this would hang.
        using var loop = new TestLoop(Dispatcher(packet));

        var result = Parser(packet).Parse("whereami-caller", []);

        Assert.Equal(Environment.CurrentManagedThreadId, result.Data);
    }

    [Fact]
    public void WithoutAWindowLoop_LambdaRunsInline()
    {
        // This is --sdk mode: nothing ever binds the dispatcher.
        var packet = TestPacket.Create(typeof(WhereAmI));

        var result = Parser(packet).Parse("whereami", []);

        Assert.Equal(LambdaStatus.Success, result.Status);
        Assert.Equal(Environment.CurrentManagedThreadId, result.Data);
    }

    [Fact]
    public void ThrowingLambda_ComesBackAsAFailure_AndTheLoopSurvives()
    {
        var packet = TestPacket.Create(typeof(Boom), typeof(WhereAmI));
        using var loop = new TestLoop(Dispatcher(packet), continuous: true);
        var parser = Parser(packet);

        var failed = parser.Parse("boom", []);
        var next = parser.Parse("whereami", []);

        Assert.Equal(LambdaStatus.Failure, failed.Status);
        Assert.Equal("boom", failed.Data);
        Assert.Equal(LambdaStatus.Success, next.Status);
    }

    [Fact]
    public void WindowClosing_WhileALambdaIsQueued_ReturnsAFailureInsteadOfHanging()
    {
        var packet = TestPacket.Create(typeof(WhereAmI));
        var loop = new TestLoop(Dispatcher(packet));
        LambdaObject result = null;

        var console = new Thread(() => result = Parser(packet).Parse("whereami", []));
        console.Start();

        // Wait until the console thread is blocked on its queued command, then close the "window" without
        // ever running a frame.
        OtherThread.WaitUntilBlocked(console);
        loop.Dispose();

        Assert.True(console.Join(TimeSpan.FromSeconds(10)), "The console thread is still waiting.");
        Assert.Equal(LambdaStatus.Failure, result.Status);
        Assert.Equal(0, packet.GetInstances<WhereAmI>().Single().Ran.CurrentCount);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyCommand_IsIgnored(string command)
    {
        var parser = Parser(TestPacket.Create(typeof(WhereAmI)));

        Assert.Equal(LambdaStatus.Unknown, parser.Parse(command, null).Status);
    }

    [Fact]
    public void Help_WithoutAnArgument_DoesNotThrow()
    {
        var parser = Parser(TestPacket.Create(typeof(WhereAmI)));

        Assert.Equal(LambdaStatus.Unknown, parser.Parse("help", []).Status);
        Assert.Equal(LambdaStatus.Unknown, parser.Parse("help", ["no-such-command"]).Status);
        Assert.Equal(LambdaStatus.Unknown, parser.Parse("help", ["whereami"]).Status);
    }

    [Fact]
    public void LambdaReturningNull_IsTreatedAsUnknown()
    {
        var parser = Parser(TestPacket.Create(typeof(ReturnsNothing)));

        Assert.Equal(LambdaStatus.Unknown, parser.Parse("nothing", []).Status);
    }

    [Theory]
    [InlineData("\"\"")]
    [InlineData("\"\" \"\"")]
    [InlineData("   ")]
    [InlineData("")]
    public void Listener_InputWithNoCommandInIt_DoesNotThrow(string input)
    {
        var listener = TestPacket.Create(typeof(WhereAmI)).CreateScoped<ILambdaListener>();

        listener.Execute(input);
    }

    [Fact]
    public void Listener_Execute_RunsTheCommand()
    {
        var packet = TestPacket.Create(typeof(WhereAmI));
        var listener = packet.CreateScoped<ILambdaListener>();

        listener.Execute("whereami \"some argument\"");

        Assert.Equal(Environment.CurrentManagedThreadId, packet.GetInstances<WhereAmI>().Single().LastThreadId);
    }

    [Fact]
    public void Async_WithoutArguments_ReturnsAnError()
    {
        var packet = TestPacket.Create(typeof(Async));

        var result = Parser(packet).Parse("async", []);

        Assert.Equal(LambdaStatus.Failure, result.Status);
        Assert.Contains("usage", (string)result.Data);
    }

    [Fact]
    public void Async_RunsTheCommandWithoutBlocking_AndStillOnTheLoopThread()
    {
        var packet = TestPacket.Create(typeof(Async), typeof(WhereAmI));
        using var loop = new TestLoop(Dispatcher(packet));
        var lambda = packet.GetInstances<WhereAmI>().Single();

        // Returns although no frame has run yet: 'async' itself does not wait for the command.
        var result = Parser(packet).Parse("async", ["whereami"]);
        Assert.Equal(LambdaStatus.Success, result.Status);

        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!lambda.Ran.Wait(TimeSpan.FromMilliseconds(10)) && DateTime.UtcNow < deadline)
        {
            loop.RunFrame();
        }

        Assert.Equal(loop.ThreadId, lambda.LastThreadId);
    }

    [Fact]
    public void Async_FailingCommand_IsLogged_NotThrownOnItsThread()
    {
        var packet = TestPacket.Create(typeof(Async), typeof(Boom));
        var logger = (RecordingLogger)packet.GetSingleton<Fluint.Layer.Diagnostics.ILogger>();

        Parser(packet).Parse("async", ["boom"]);

        // An exception escaping the thread would end the test process instead of reaching the logger.
        Assert.True(logger.ErrorLogged.Wait(TimeSpan.FromSeconds(10)), "The failure was not logged.");
        Assert.Contains("boom", Assert.Single(logger.Errors));
    }
}
