using System.Collections.Concurrent;
using Fluint.Layer.Threading;

namespace Fluint.Implementation.Threading.Tests;

/// <summary>
///     Stands in for the window loop: a thread of its own that binds the dispatcher and drains it once per
///     "frame". With <c>continuous</c> it keeps running frames like the real loop; without, a frame only runs
///     when a test asks for one, so a test can look at what is still queued.
/// </summary>
internal sealed class TestLoop : IDisposable
{
    private readonly BlockingCollection<TaskCompletionSource<int>> _frameRequests = new();
    private readonly CancellationTokenSource _stopping = new();
    private readonly ManualResetEventSlim _bound = new(false);
    private readonly Thread _thread;
    private IMainThreadPump _pump;

    public TestLoop(IMainThreadDispatcher dispatcher, bool continuous = false)
    {
        Dispatcher = dispatcher;

        _thread = new Thread(() => Run(continuous)) { IsBackground = true, Name = "Test main loop" };
        _thread.Start();
        _bound.Wait();
    }

    public IMainThreadDispatcher Dispatcher
    {
        get;
    }

    public int ThreadId => _thread.ManagedThreadId;

    public ConcurrentQueue<Exception> Errors
    {
        get;
    } = new();

    /// <summary>
    ///     Drains the queue once on the loop thread and returns how many actions ran.
    /// </summary>
    public int RunFrame()
    {
        var frame = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        _frameRequests.Add(frame);

        Assert.True(frame.Task.Wait(TimeSpan.FromSeconds(10)), "The loop thread did not run the frame.");
        return frame.Task.Result;
    }

    /// <summary>
    ///     Ends the loop the way a closing window does: the thread is released.
    /// </summary>
    public void Dispose()
    {
        _stopping.Cancel();
        _thread.Join(TimeSpan.FromSeconds(10));
    }

    private void Run(bool continuous)
    {
        _pump = Dispatcher.BindToCurrentThread(Errors.Enqueue);
        _bound.Set();

        try
        {
            while (!_stopping.IsCancellationRequested)
            {
                if (continuous)
                {
                    _pump.RunPending();
                    Thread.Sleep(1);
                    continue;
                }

                var frame = _frameRequests.Take(_stopping.Token);
                frame.SetResult(_pump.RunPending());
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _pump.Dispose();
        }
    }
}

internal static class OtherThread
{
    /// <summary>
    ///     Waits until <paramref name="thread" /> is parked waiting for something. It has to stay parked for a
    ///     moment to count, because a starting thread also waits briefly on locks inside the runtime.
    /// </summary>
    public static void WaitUntilBlocked(Thread thread)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        var blockedChecks = 0;

        while (blockedChecks < 10)
        {
            Assert.True(DateTime.UtcNow < deadline, "The thread never blocked.");

            blockedChecks = thread.ThreadState.HasFlag(ThreadState.WaitSleepJoin) ? blockedChecks + 1 : 0;
            Thread.Sleep(5);
        }
    }

    /// <summary>
    ///     Runs <paramref name="function" /> on a new thread and returns its result. Used to call the
    ///     dispatcher from "not the main thread".
    /// </summary>
    public static T Run<T>(Func<T> function)
    {
        T result = default;
        Exception failure = null;

        var thread = new Thread(() =>
        {
            try
            {
                result = function();
            }
            catch (Exception e)
            {
                failure = e;
            }
        });

        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)), "The other thread did not finish.");

        if (failure is not null)
        {
            throw new InvalidOperationException("The other thread failed.", failure);
        }

        return result;
    }
}
