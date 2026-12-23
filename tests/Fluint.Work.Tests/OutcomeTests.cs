using Fluint.Layer.Work;

namespace Fluint.Work.Tests;

/// <summary>How a run can end: result, retry, failure, cancellation, and what is recorded about it.</summary>
public class OutcomeTests
{
    private sealed record Input(string Path, int[] Sizes);

    [Fact]
    public async Task ACompletedJob_KeepsItsDataResultProgressLogAndOrigin()
    {
        using var bench = new Bench();
        bench.Handle("measure", work =>
        {
            work.Log("started");
            work.ReportProgress(10);
            work.ReportProgress(new { step = "two" });
            work.Log("done");
            return new { total = work.Data<Input>().Sizes.Sum() };
        });

        var job = await bench.Finish(bench.Add("measure", new Input("a.obj", [1, 2, 3])).Id);

        Assert.Equal(WorkState.Completed, job.State);
        Assert.Equal(6, job.Result!.Value.GetProperty("total").GetInt32());
        // The second report followed too quickly to be stored on its own, but the last one is never lost.
        Assert.Equal("two", job.Progress!.Value.GetProperty("step").GetString());
        Assert.Equal(["started", "done"], bench.Queue.Logs(job.Id).Select(line => line.Message));
        Assert.Equal(Bench.Tester, job.Origin);
        Assert.Equal("a.obj", WorkJson.To<Input>(job.Data).Path);
        Assert.NotNull(job.FinishedAt);
    }

    [Fact]
    public async Task Progress_ThatWasHeldBack_IsStoredWhileTheHandlerIsQuiet()
    {
        using var bench = new Bench();
        var release = new TaskCompletionSource();
        var reported = new TaskCompletionSource();
        bench.Handle("slow", async (work, _) =>
        {
            work.ReportProgress(1);
            work.ReportProgress(2);
            work.ReportProgress(3);
            reported.SetResult();
            await release.Task;
            return null;
        });

        var job = bench.Add("slow");
        bench.Step();
        await reported.Task.WaitAsync(Bench.Patience);
        Assert.Equal(1, bench.Queue.Get(job.Id).Progress!.Value.GetInt32());

        bench.Clock.Advance(TimeSpan.FromMilliseconds(100));
        Assert.Equal(3, bench.Queue.Get(job.Id).Progress!.Value.GetInt32());
        release.SetResult();
        await bench.Idle();
    }

    [Fact]
    public async Task ExponentialBackoff_DoublesTheWaitBetweenAttempts()
    {
        using var bench = new Bench();
        bench.Handle("flaky", work => work.Item.FailedAttempts < 3 ? throw new IOException("busy") : "finally");
        var job = bench.Add("flaky", null, r => r with
        {
            Attempts = 4, Backoff = WorkBackoff.Exponential(TimeSpan.FromSeconds(1))
        });

        foreach (var seconds in new[] { 1, 2, 4 })
        {
            await bench.Round();
            var waiting = bench.Queue.Get(job.Id);
            Assert.Equal(WorkState.Delayed, waiting.State);
            Assert.Equal(bench.Clock.GetUtcNow() + TimeSpan.FromSeconds(seconds), waiting.RunAt);
            Assert.Equal("busy", waiting.Error);
            bench.Clock.Advance(TimeSpan.FromSeconds(seconds));
        }

        var done = await bench.Finish(job.Id);
        Assert.Equal(WorkState.Completed, done.State);
        Assert.Equal(3, done.FailedAttempts);
        Assert.Equal(4, done.Starts);
        Assert.Null(done.Error);
    }

    [Fact]
    public void Backoff_DoesNotOverflow()
    {
        Assert.Equal(TimeSpan.FromSeconds(5), WorkBackoff.Fixed(TimeSpan.FromSeconds(5)).DelayAfter(9));
        Assert.Equal(WorkBackoff.Longest, WorkBackoff.Exponential(TimeSpan.FromSeconds(1)).DelayAfter(5000));
    }

    [Fact]
    public async Task AJobOutOfAttempts_FailsWithReasonAndStack_AndCanBeRetriedByHand()
    {
        using var bench = new Bench();
        var broken = true;
        bench.Handle("import", _ => broken ? throw new InvalidDataException("no faces") : "ok");
        var job = bench.Add("import", null, r => r with { Attempts = 2 });

        await bench.Round();
        await bench.Round();
        var failed = bench.Queue.Get(job.Id);

        Assert.Equal(WorkState.Failed, failed.State);
        Assert.Equal(2, failed.FailedAttempts);
        Assert.Equal("no faces", failed.Error);
        Assert.Contains("OutcomeTests", failed.ErrorDetails);

        broken = false;
        var again = bench.Queue.Retry(job.Id);
        Assert.Equal((WorkState.Waiting, 0), (again.State, again.FailedAttempts));
        Assert.Equal(WorkState.Completed, (await bench.Finish(job.Id)).State);
    }

    [Fact]
    public async Task AnUnrecoverableError_UsesNoMoreAttempts()
    {
        using var bench = new Bench();
        bench.Handle("import", _ => throw new UnrecoverableWorkException("File not found"));

        var job = await bench.Finish(bench.Add("import", null, r => r with { Attempts = 10 }).Id);

        Assert.Equal((WorkState.Failed, 1), (job.State, job.FailedAttempts));
    }

    [Fact]
    public async Task Cancel_StopsAWaitingJobAtOnce_AndARunningOneThroughItsToken()
    {
        using var bench = new Bench();
        bench.Handle("long", async (_, cancellation) =>
        {
            await Task.Delay(Timeout.Infinite, cancellation);
            return null;
        });

        var running = bench.Add("long", null, r => r with { Attempts = 5 });
        var waiting = bench.Add("long");
        bench.Step();

        Assert.Equal(WorkState.Cancelled, bench.Queue.Cancel(waiting.Id).State);
        var asked = bench.Queue.Cancel(running.Id);
        Assert.True(asked.CancelRequested);

        var job = await bench.Queue.WaitAsync(running.Id).WaitAsync(Bench.Patience);
        Assert.Equal((WorkState.Cancelled, 0), (job.State, job.FailedAttempts));
        Assert.Null(bench.Queue.Cancel(running.Id));
        Assert.Null(bench.Queue.Cancel("no-such-job"));
    }

    [Fact]
    public async Task AJobThatFinishesDespiteBeingCancelled_IsCompleted()
    {
        using var bench = new Bench();
        var release = new TaskCompletionSource();
        bench.Handle("stubborn", async (_, _) =>
        {
            await release.Task;
            return "done anyway";
        });

        var job = bench.Add("stubborn");
        bench.Step();
        bench.Queue.Cancel(job.Id);
        release.SetResult();

        Assert.Equal(WorkState.Completed, (await bench.Queue.WaitAsync(job.Id).WaitAsync(Bench.Patience)).State);
    }

    [Fact]
    public async Task ACancellationFromAnotherProcess_ArrivesWithTheNextProgressReport()
    {
        using var bench = new Bench();
        var go = new TaskCompletionSource();
        bench.Handle("long", async (work, cancellation) =>
        {
            await go.Task;
            work.ReportProgress(50);
            await Task.Delay(Timeout.Infinite, cancellation);
            return null;
        });

        var job = bench.Add("long");
        bench.Step();
        // Straight into the database, past this queue: what another process would do.
        bench.Storage.Work.Cancel(job.Id, bench.Clock.GetUtcNow());
        go.SetResult();

        Assert.Equal(WorkState.Cancelled, (await bench.Queue.WaitAsync(job.Id).WaitAsync(Bench.Patience)).State);
    }

    [Fact]
    public async Task AParent_WaitsForItsChildren_AndReadsTheirResults()
    {
        using var bench = new Bench();
        bench.Handle("part", work => work.Data<int>() * 10);
        bench.Handle("sum", work => work.Children().Sum(child => child.Result!.Value.GetInt32()));

        var parent = bench.Add("sum", null, r => r with
        {
            Children = [Bench.Request("part", 1), Bench.Request("part", 2)]
        });
        Assert.Equal(WorkState.Blocked, parent.State);

        await bench.Round();
        Assert.Equal(WorkState.Blocked, bench.Queue.Get(parent.Id).State);
        // Its result is still needed.
        Assert.Equal(0, bench.Queue.Clean("default", WorkState.Completed, TimeSpan.Zero));
        await bench.Round();

        Assert.Equal(30, (await bench.Finish(parent.Id)).Result!.Value.GetInt32());
    }

    [Fact]
    public async Task AFailedChild_FailsItsParents_AndRetryingTheTopRetriesTheChild()
    {
        using var bench = new Bench();
        var broken = true;
        bench.Handle("leaf", _ => broken ? throw new IOException("bad disk") : null);
        bench.Handle("node", _ => null);

        var top = bench.Add("node", null, r => r with
        {
            Children = [Bench.Request("node", null, m => m with { Children = [Bench.Request("leaf")] })]
        });

        var failed = await bench.Finish(top.Id);
        Assert.Equal(WorkState.Failed, failed.State);
        Assert.Contains("bad disk", failed.Error);

        broken = false;
        Assert.Equal(WorkState.Blocked, bench.Queue.Retry(top.Id).State);
        for (var i = 0; i < 3; i++)
        {
            await bench.Round();
        }

        Assert.Equal(WorkState.Completed, bench.Queue.Get(top.Id).State);
    }

    [Fact]
    public async Task CancellingAParent_CancelsItsChildren()
    {
        using var bench = new Bench();
        var top = bench.Add("node", null, r => r with { Children = [Bench.Request("leaf")] });

        bench.Queue.Cancel(top.Id);

        Assert.All(bench.Queue.List(new WorkQuery()).Items, item => Assert.Equal(WorkState.Cancelled, item.State));
        await Task.CompletedTask;
    }

    [Fact]
    public void AFlowWithATakenChildId_AddsNothing()
    {
        using var bench = new Bench();
        bench.Add("x", null, r => r with { Id = "taken" });

        Assert.Throws<InvalidOperationException>(() => bench.Add("parent", null,
            r => r with { Children = [Bench.Request("free"), Bench.Request("x", null, c => c with { Id = "taken" })] }));
        Assert.Equal(1, bench.Queue.List(new WorkQuery()).Total);
    }

    [Fact]
    public async Task Retention_KeepsTheNewestAndDropsTheOld()
    {
        using var bench = new Bench();
        bench.Define("default", new WorkQueueOptions { KeepCompleted = new WorkRetention(2, TimeSpan.FromHours(1)) });
        bench.Handle("work", _ => null);
        var ids = new List<string>();

        for (var i = 0; i < 4; i++)
        {
            ids.Add(bench.Add("work").Id);
            await bench.Finish(ids[^1]);
        }

        Assert.Equal(ids[2..], bench.Queue.List(new WorkQuery { OldestFirst = true }).Items.Select(item => item.Id));

        bench.Clock.Advance(TimeSpan.FromHours(2));
        var last = bench.Add("work");
        await bench.Finish(last.Id);
        Assert.Equal([last.Id], bench.Queue.List(new WorkQuery()).Items.Select(item => item.Id));
        // Numbers are not used again.
        Assert.Equal("5", last.Id);
    }

    [Fact]
    public void InvalidRequests_AreRefusedWhenAdded()
    {
        using var bench = new Bench();
        bench.Define("memory", new WorkQueueOptions { Persistence = WorkPersistence.Memory });

        Assert.ThrowsAny<ArgumentException>(() => bench.Add(" "));
        Assert.ThrowsAny<ArgumentException>(() => bench.Add("x", null, r => r with { Attempts = 0 }));
        Assert.ThrowsAny<ArgumentException>(() => bench.Add("x", null, r => r with { Origin = null! }));
        Assert.ThrowsAny<ArgumentException>(() => bench.Add("x", null, r => r with { Delay = TimeSpan.FromSeconds(-1) }));
        Assert.ThrowsAny<ArgumentException>(() => bench.Add("x", null,
            r => r with { Children = [Bench.Request("y", null, c => c with { Queue = "memory" })] }));
    }
}
