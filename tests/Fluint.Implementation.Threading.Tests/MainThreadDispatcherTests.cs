using Fluint.Tasks.Base;

namespace Fluint.Implementation.Threading.Tests;

public class MainThreadDispatcherTests
{
    [Fact]
    public void Post_RunsActionsInTheOrderTheyWereQueued()
    {
        var dispatcher = new MainThreadDispatcher();
        using var loop = new TestLoop(dispatcher);
        var order = new List<int>();

        for (var i = 0; i < 5; i++)
        {
            var captured = i;
            dispatcher.Post(() => order.Add(captured));
        }

        Assert.Empty(order);
        Assert.Equal(5, loop.RunFrame());
        Assert.Equal([0, 1, 2, 3, 4], order);
    }

    [Fact]
    public void Post_OnTheMainThread_StillWaitsForTheNextFrame()
    {
        var dispatcher = new MainThreadDispatcher();
        using var pump = dispatcher.BindToCurrentThread();
        var ran = false;

        dispatcher.Post(() => ran = true);

        Assert.False(ran);
        pump.RunPending();
        Assert.True(ran);
    }

    [Fact]
    public void ActionQueuedDuringADrain_RunsNextFrame()
    {
        var dispatcher = new MainThreadDispatcher();
        using var loop = new TestLoop(dispatcher);
        var ran = new List<string>();

        dispatcher.Post(() =>
        {
            ran.Add("first");
            dispatcher.Post(() => ran.Add("second"));
        });

        Assert.Equal(1, loop.RunFrame());
        Assert.Equal(["first"], ran);

        Assert.Equal(1, loop.RunFrame());
        Assert.Equal(["first", "second"], ran);
    }

    [Fact]
    public void ActionThatAlwaysRequeuesItself_RunsOncePerFrame()
    {
        var dispatcher = new MainThreadDispatcher();
        using var loop = new TestLoop(dispatcher);
        var runs = 0;

        void Again()
        {
            runs++;
            dispatcher.Post(Again);
        }

        dispatcher.Post(Again);

        // With the old "while (queue.Count > 0)" drain this frame would never end.
        Assert.Equal(1, loop.RunFrame());
        Assert.Equal(1, loop.RunFrame());
        Assert.Equal(2, runs);
    }

    [Fact]
    public void ThrowingAction_DoesNotStopTheDrain_AndFaultsItsTask()
    {
        var dispatcher = new MainThreadDispatcher();
        using var loop = new TestLoop(dispatcher);
        var failure = new InvalidOperationException("boom");

        var failing = dispatcher.InvokeAsync(() => throw failure);
        var following = dispatcher.InvokeAsync(() => 42);

        Assert.Equal(2, loop.RunFrame());

        Assert.True(failing.IsFaulted);
        Assert.Same(failure, failing.Exception!.InnerException);
        Assert.Equal(42, following.Result);
        Assert.Same(failure, Assert.Single(loop.Errors));
    }

    [Fact]
    public void ThrowingPost_IsReported_AndTheNextActionStillRuns()
    {
        var dispatcher = new MainThreadDispatcher();
        using var loop = new TestLoop(dispatcher);
        var ranAfter = false;

        dispatcher.Post(() => throw new InvalidOperationException("boom"));
        dispatcher.Post(() => ranAfter = true);

        Assert.Equal(2, loop.RunFrame());
        Assert.True(ranAfter);
        Assert.IsType<InvalidOperationException>(Assert.Single(loop.Errors));
    }

    [Fact]
    public void Invoke_FromAnotherThread_RunsOnTheMainThread_AndReturnsTheResult()
    {
        var dispatcher = new MainThreadDispatcher();
        using var loop = new TestLoop(dispatcher, continuous: true);

        Assert.False(dispatcher.IsMainThread);

        var ranOn = dispatcher.Invoke(() => Environment.CurrentManagedThreadId);

        Assert.Equal(loop.ThreadId, ranOn);
        Assert.NotEqual(Environment.CurrentManagedThreadId, ranOn);
    }

    [Fact]
    public void Invoke_FromAnotherThread_RethrowsTheActionsException()
    {
        var dispatcher = new MainThreadDispatcher();
        using var loop = new TestLoop(dispatcher, continuous: true);

        var thrown = Assert.Throws<InvalidOperationException>(
            () => dispatcher.Invoke(() => throw new InvalidOperationException("boom")));

        Assert.Equal("boom", thrown.Message);
    }

    [Fact]
    public void Invoke_OnTheMainThread_RunsInline()
    {
        var dispatcher = new MainThreadDispatcher();
        using var loop = new TestLoop(dispatcher);

        // The outer action runs on the loop thread. If the inner Invoke were queued instead of run inline,
        // it would wait for a frame that cannot start until the outer action returns.
        var outer = dispatcher.InvokeAsync(() =>
        {
            Assert.True(dispatcher.IsMainThread);
            return dispatcher.Invoke(() => Environment.CurrentManagedThreadId);
        });

        Assert.Equal(1, loop.RunFrame());
        Assert.Equal(loop.ThreadId, outer.Result);
    }

    [Fact]
    public void InvokeAsync_OnTheMainThread_CarriesTheExceptionInTheTask()
    {
        var dispatcher = new MainThreadDispatcher();
        using var pump = dispatcher.BindToCurrentThread();

        var task = dispatcher.InvokeAsync(() => throw new InvalidOperationException("boom"));

        Assert.True(task.IsFaulted);
        Assert.IsType<InvalidOperationException>(task.Exception!.InnerException);
    }

    [Fact]
    public void WithoutALoop_EverythingRunsInlineOnTheCaller()
    {
        var dispatcher = new MainThreadDispatcher();
        var posted = false;

        Assert.False(dispatcher.IsBound);
        Assert.False(dispatcher.IsMainThread);

        dispatcher.Post(() => posted = true);

        Assert.True(posted);
        Assert.Equal(Environment.CurrentManagedThreadId, dispatcher.Invoke(() => Environment.CurrentManagedThreadId));
    }

    [Fact]
    public void ReleasingTheThread_CancelsQueuedWork_AndLaterCallsRunInline()
    {
        var dispatcher = new MainThreadDispatcher();
        var loop = new TestLoop(dispatcher);

        var queued = dispatcher.InvokeAsync(() => 1);
        Assert.False(queued.IsCompleted);

        loop.Dispose();

        Assert.True(queued.IsCanceled);
        Assert.False(dispatcher.IsBound);
        Assert.Equal(2, dispatcher.Invoke(() => 2));
    }

    [Fact]
    public void OnlyTheBoundThreadCanDrain()
    {
        var dispatcher = new MainThreadDispatcher();
        using var pump = dispatcher.BindToCurrentThread();

        var failure = Assert.Throws<InvalidOperationException>(() => OtherThread.Run(() => pump.RunPending()));

        Assert.IsType<InvalidOperationException>(failure.InnerException);
    }

    [Fact]
    public void DrainingFromInsideAQueuedAction_Throws()
    {
        var dispatcher = new MainThreadDispatcher();
        using var pump = dispatcher.BindToCurrentThread();
        Exception failure = null;

        dispatcher.Post(() => failure = Record.Exception(() => pump.RunPending()));
        pump.RunPending();

        Assert.IsType<InvalidOperationException>(failure);
    }

    [Fact]
    public void BindingASecondThread_Throws()
    {
        var dispatcher = new MainThreadDispatcher();
        using var pump = dispatcher.BindToCurrentThread();

        Assert.Throws<InvalidOperationException>(() => dispatcher.BindToCurrentThread());
    }
}
