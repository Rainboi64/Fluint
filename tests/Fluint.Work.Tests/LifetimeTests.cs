using System.Diagnostics;
using Fluint.Layer.Work;
using Fluint.Work.Base;

namespace Fluint.Work.Tests;

/// <summary>What survives: restarts, crashes, shutdown, and modules being replaced.</summary>
public class LifetimeTests
{
    private static Task<object?> Forever(IWorkContext work, CancellationToken cancellation)
    {
        return new TaskCompletionSource<object?>().Task;
    }

    private static async Task<object?> UntilCancelled(IWorkContext work, CancellationToken cancellation)
    {
        await Task.Delay(Timeout.Infinite, cancellation);
        return null;
    }

    [Fact]
    public async Task AfterACrash_ActiveJobsAreFoundStalled_RunAgain_AndFailWhenItKeepsHappening()
    {
        using var crashed = new Bench();
        crashed.Handle("heavy", Forever);
        var job = crashed.Add("heavy");
        crashed.Step();

        // A second process opens the same file. The first one is never told to stop; it is just declared gone.
        using (var second = new Bench(crashed.Folder, crashed.Clock, _ => false))
        {
            var events = second.Handle("heavy", Forever).Record();
            second.Queue.StartEvents();
            second.Step();

            var again = second.Queue.Get(job.Id);
            Assert.Equal((WorkState.Active, 1, 2, 0), (again.State, again.Stalls, again.Starts, again.FailedAttempts));
            Assert.Contains("Stalled", second.Queue.Logs(job.Id).Single().Message);
            await Bench.Until(() => events.For(job.Id).SequenceEqual(["Stalled", "Active"]));

            using var third = new Bench(crashed.Folder, crashed.Clock, _ => false);
            third.Handle("heavy", _ => "never reached");
            var failed = await third.Finish(job.Id);
            Assert.Equal((WorkState.Failed, 2), (failed.State, failed.Stalls));
        }
    }

    [Fact]
    public async Task AWorkerThatLostItsJob_CannotChangeItAnyMore()
    {
        using var first = new Bench();
        var release = new TaskCompletionSource();
        first.Handle("work", async (work, _) =>
        {
            await release.Task;
            work.ReportProgress(99);
            return "from the first";
        });
        var job = first.Add("work");
        first.Step();

        using var second = new Bench(first.Folder, first.Clock, _ => false);
        second.Handle("work", _ => "from the second");
        await second.Finish(job.Id);

        release.SetResult();
        await Bench.Until(() => first.Queue.StopAsync(TimeSpan.FromHours(1)).IsCompleted);
        var item = second.Queue.Get(job.Id);
        Assert.Equal("from the second", item.Result!.Value.GetString());
        Assert.Null(item.Progress);
    }

    [Fact]
    public void AJobOfAProcessThatIsAlive_IsLeftAlone()
    {
        using var first = new Bench();
        first.Handle("work", Forever);
        var job = first.Add("work");
        first.Step();

        using var second = new Bench(first.Folder, first.Clock);
        second.Handle("work", _ => "stolen");
        second.Step();

        Assert.Equal((WorkState.Active, 0), (second.Queue.Get(job.Id).State, second.Queue.Get(job.Id).Stalls));
    }

    [Fact]
    public void WorkerIdentity_KnowsTheLivingFromTheDead()
    {
        var self = WorkerIdentity.Create();
        var parts = self.Split(':');

        Assert.True(WorkerIdentity.IsAlive(self));
        // The same process id, but a process that started an hour earlier: the id was reused.
        Assert.False(WorkerIdentity.IsAlive($"{parts[0]}:{long.Parse(parts[1]) - 3_600_000}:{parts[2]}"));
        Assert.False(WorkerIdentity.IsAlive("rubbish"));

        using var gone = Process.Start(new ProcessStartInfo("dotnet", "--version") { RedirectStandardOutput = true })!;
        var id = gone.Id;
        gone.WaitForExit();
        Assert.False(WorkerIdentity.IsAlive($"{id}:{parts[1]}:x"));
    }

    [Fact]
    public async Task DurableJobs_SurviveARestart_MemoryJobsDoNot()
    {
        using var first = new Bench();
        first.Define("memory", new WorkQueueOptions { Persistence = WorkPersistence.Memory });
        var durable = first.Add("work", "kept");
        var memory = first.Add("work", "lost", r => r with { Queue = "memory" });
        first.Queue.Pause("memory");

        Assert.Equal("m1", memory.Id);
        Assert.Equal(2, first.Queue.List(new WorkQuery()).Total);

        using var second = new Bench(first.Folder);
        second.Handle("work", work => work.Data<string>());
        Assert.Null(second.Queue.Get(memory.Id));
        Assert.Equal("kept", (await second.Finish(durable.Id)).Result!.Value.GetString());
        Assert.True(second.Queue.Queues().Single(queue => queue.Name == "memory").Paused);
    }

    [Fact]
    public async Task MemoryJobs_RunLikeDurableOnes()
    {
        using var bench = new Bench();
        bench.Define("memory", new WorkQueueOptions { Persistence = WorkPersistence.Memory, Concurrency = 4 });
        bench.Handle("part", work => work.Item.Starts == 1 ? throw new IOException("once") : 1);
        bench.Handle("sum", work => work.Children().Count);
        WorkRequest Part() => Bench.Request("part", null, r => r with { Queue = "memory", Attempts = 2 });

        var job = bench.Add("sum", null, r => r with { Queue = "memory", Children = [Part(), Part()] });
        await bench.Round();
        await bench.Round();

        Assert.Equal(2, (await bench.Finish(job.Id)).Result!.Value.GetInt32());
    }

    [Fact]
    public async Task Stop_CancelsHandlers_AndTheirJobsWaitWithoutLosingAnAttempt()
    {
        using var bench = new Bench();
        bench.Handle("long", UntilCancelled);
        var recorder = bench.Record();
        bench.Queue.Start();
        var job = bench.Add("long");
        var next = bench.Add("long");
        await Bench.Until(() => bench.Queue.Get(job.Id).State == WorkState.Active);
        var waiter = bench.Queue.WaitAsync(job.Id);

        var interrupted = await bench.Queue.StopAsync(TimeSpan.FromSeconds(5)).WaitAsync(Bench.Patience);

        Assert.Equal([job.Id], interrupted.Select(item => item.Id));
        Assert.Equal((WorkState.Waiting, 0), (interrupted[0].State, interrupted[0].FailedAttempts));
        Assert.Contains("Interrupted", bench.Queue.Logs(job.Id).Single().Message);
        Assert.Equal(["Added", "Active", "Interrupted"], recorder.For(job.Id));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiter);
        Assert.Throws<ObjectDisposedException>(() => bench.Add("long"));

        // The next queue on the same store, which is what a replaced module or a restart is.
        bench.Modules = [];
        bench.Handle("long", _ => "second time");
        bench.Queue = bench.NewQueue();
        Assert.Equal(WorkState.Completed, (await bench.Finish(job.Id)).State);
        Assert.Equal(WorkState.Completed, (await bench.Finish(next.Id)).State);
    }

    [Fact]
    public async Task Stop_GivesUpOnAHandlerThatIgnoresIt_AtTheDeadline()
    {
        using var bench = new Bench();
        var release = new TaskCompletionSource<object?>();
        var finished = new TaskCompletionSource();
        bench.Handle("deaf", async (work, _) =>
        {
            await release.Task;
            work.ReportProgress(100);
            work.Log("still here");
            finished.SetResult();
            return "too late";
        });
        var job = bench.Add("deaf");
        bench.Step();

        var stopping = bench.Queue.StopAsync(TimeSpan.FromSeconds(5));
        Assert.False(stopping.IsCompleted);
        await Bench.Until(() =>
        {
            bench.Clock.Advance(TimeSpan.FromSeconds(5));
            return stopping.IsCompleted;
        });
        Assert.Equal([job.Id], (await stopping).Select(item => item.Id));

        release.SetResult(null);
        await finished.Task.WaitAsync(Bench.Patience);
        var item = bench.Queue.Get(job.Id);
        Assert.Equal(WorkState.Waiting, item.State);
        Assert.Null(item.Progress);
        Assert.DoesNotContain(bench.Queue.Logs(job.Id), line => line.Message == "still here");
    }

    [Fact]
    public async Task AStoppedQueue_ChangesNothingInItsStore()
    {
        using var bench = new Bench();
        bench.Handle("tick", _ => null);
        bench.Queue.Schedule(new WorkSchedule
        {
            Id = "tick", Every = TimeSpan.FromMinutes(1), Request = Bench.Request("tick")
        });
        var delayed = bench.Add("tick", null, request => request with { Delay = TimeSpan.FromMinutes(1) });
        await bench.Queue.StopAsync(TimeSpan.FromSeconds(5));
        bench.Clock.Advance(TimeSpan.FromHours(1));

        // What the loop does when it was already looking for work at the moment the queue was stopped.
        bench.Step();

        var item = Assert.Single(bench.Queue.List(new WorkQuery()).Items);
        Assert.Equal((delayed.Id, WorkState.Delayed), (item.Id, item.State));
    }

    [Fact]
    public async Task JobsWithoutAHandler_Wait_AndHoldUpNobody_UntilOneAppears()
    {
        using var bench = new Bench();
        bench.Handle("known", _ => null);
        bench.Queue.Start();
        var unknown = bench.Add("unknown");
        var known = bench.Add("known");

        await bench.Queue.WaitAsync(known.Id).WaitAsync(Bench.Patience);
        Assert.Equal((WorkState.Waiting, 0), (bench.Queue.Get(unknown.Id).State, bench.Queue.Get(unknown.Id).Starts));
        Assert.Equal(["unknown"], bench.Queue.Queues().Single().MissingHandlers);

        bench.Handle("unknown", _ => "found");
        bench.Queue.Refresh();
        var job = await bench.Queue.WaitAsync(unknown.Id).WaitAsync(Bench.Patience);
        Assert.Equal("found", job.Result!.Value.GetString());
    }

    [Fact]
    public async Task AReplacedHandler_RunsTheJobsThatWereWaiting()
    {
        using var bench = new Bench();
        bench.Handle("work", _ => "old");
        var first = bench.Add("work");
        var second = bench.Add("work");

        Assert.Equal("old", (await bench.Finish(first.Id)).Result!.Value.GetString());
        bench.Modules = [new Handler("work", (_, _) => Task.FromResult<object?>("new"))];
        Assert.Equal("new", (await bench.Finish(second.Id)).Result!.Value.GetString());
    }
}
