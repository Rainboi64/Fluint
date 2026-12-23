using System.Collections.Concurrent;
using Fluint.Layer.Work;

namespace Fluint.Work.Tests;

/// <summary>Events, the read model, and everything at once.</summary>
public class MonitoringTests
{
    [Fact]
    public async Task Events_TellTheStoryOfAJobInOrder()
    {
        using var bench = new Bench();
        var recorder = bench.Record();
        bench.Handle("work", work =>
        {
            work.ReportProgress(50);
            return work.Item.Starts == 1 ? throw new IOException("once") : null;
        });
        bench.Queue.Start();

        var job = bench.Add("work", null, r => r with { Attempts = 2 });
        await bench.Queue.WaitAsync(job.Id).WaitAsync(Bench.Patience);
        await bench.Queue.StopAsync(TimeSpan.FromSeconds(1));

        Assert.Equal(["Added", "Active", "Progress", "Retrying", "Active", "Progress", "Completed"], recorder.For(job.Id));
    }

    [Fact]
    public async Task AFailingObserver_DisturbsNobody()
    {
        using var bench = new Bench();
        bench.Modules = [new Grumpy()];
        var recorder = bench.Record();
        bench.Handle("work", _ => null);
        bench.Queue.Start();

        var job = bench.Add("work");
        await bench.Queue.WaitAsync(job.Id).WaitAsync(Bench.Patience);
        await Bench.Until(() => recorder.For(job.Id).Contains("Completed"));
    }

    private sealed class Grumpy : IWorkObserver
    {
        public void OnWorkEvent(WorkEvent workEvent)
        {
            throw new InvalidOperationException("no");
        }
    }

    [Fact]
    public async Task Watch_SeesEverythingAfterTheCall_AndEndsWithTheQueue()
    {
        using var bench = new Bench();
        bench.Handle("work", _ => null);
        bench.Queue.Start();
        var stream = bench.Queue.Watch();

        var job = bench.Add("work");
        await bench.Queue.WaitAsync(job.Id).WaitAsync(Bench.Patience);
        await bench.Queue.StopAsync(TimeSpan.FromSeconds(1));

        var seen = new List<WorkEventKind>();
        await foreach (var workEvent in stream)
        {
            seen.Add(workEvent.Kind);
        }

        Assert.Equal([WorkEventKind.Added, WorkEventKind.Active, WorkEventKind.Completed], seen);
    }

    [Fact]
    public async Task Wait_EndsWhenTheJobIsDeleted_AndKnowsMissingAndFinishedJobs()
    {
        using var bench = new Bench();
        bench.Handle("work", _ => null);
        var removed = bench.Add("nobody");
        var cleaned = bench.Add("nobody");
        var waitForRemoved = bench.Queue.WaitAsync(removed.Id);
        var waitForCleaned = bench.Queue.WaitAsync(cleaned.Id);

        Assert.True(bench.Queue.Remove(removed.Id));
        Assert.Null(await waitForRemoved.WaitAsync(Bench.Patience));
        Assert.Equal(1, bench.Queue.Clean("default", WorkState.Waiting, TimeSpan.Zero));
        Assert.Null(await waitForCleaned.WaitAsync(Bench.Patience));

        Assert.Null(await bench.Queue.WaitAsync("nothing"));
        var done = bench.Add("work");
        await bench.Finish(done.Id);
        Assert.Equal(WorkState.Completed, (await bench.Queue.WaitAsync(done.Id)).State);

        using var impatience = new CancellationTokenSource();
        var waiting = bench.Queue.WaitAsync(bench.Add("nobody").Id, impatience.Token);
        impatience.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
    }

    [Fact]
    public void List_FiltersAndPagesAcrossDurableAndMemoryQueues()
    {
        using var bench = new Bench();
        bench.Define("memory", new WorkQueueOptions { Persistence = WorkPersistence.Memory });
        var agent = new WorkOrigin(WorkOriginKind.Agent, "assistant", "chat-7");

        for (var i = 0; i < 10; i++)
        {
            bench.Add(i < 5 ? "a" : "b", i, r => r with
            {
                Queue = i % 2 == 0 ? "memory" : "default", Origin = i >= 8 ? agent : Bench.Tester
            });
            bench.Clock.Advance(TimeSpan.FromSeconds(1));
        }

        int[] Page(WorkQuery query) => bench.Queue.List(query).Items.Select(item => WorkJson.To<int>(item.Data)).ToArray();

        Assert.Equal([9, 8, 7], Page(new WorkQuery { Limit = 3 }));
        Assert.Equal([6, 5, 4], Page(new WorkQuery { Limit = 3, Offset = 3 }));
        Assert.Equal([0, 1], Page(new WorkQuery { Limit = 2, OldestFirst = true }));
        Assert.Equal([4, 2, 0], Page(new WorkQuery { Name = "a", Queue = "memory" }));
        Assert.Equal([9, 8], Page(new WorkQuery { SessionId = "chat-7" }));
        Assert.Equal([9, 8], Page(new WorkQuery { OriginKind = WorkOriginKind.Agent }));
        Assert.Empty(Page(new WorkQuery { States = [WorkState.Failed] }));
        Assert.Equal(10, bench.Queue.List(new WorkQuery { Limit = 3 }).Total);
        Assert.Equal(["default", "memory"], bench.Queue.Queues().Select(queue => queue.Name));
        Assert.All(bench.Queue.Queues(), queue => Assert.Equal(5, queue.Count(WorkState.Waiting)));
    }

    [Fact]
    public void ALog_KeepsItsNewestLines()
    {
        using var bench = new Bench();
        var job = bench.Add("x", null, r => r with { Id = "chatty" });
        var store = bench.Storage.TemporaryWork;
        store.Add(Bench.Request("x", null, r => r with { Id = "chatty" }), bench.Clock.GetUtcNow());

        for (var i = 0; i < 1005; i++)
        {
            store.AppendLog(job.Id, $"{i}", bench.Clock.GetUtcNow());
        }

        store.AppendLog("no-such-job", "ignored", bench.Clock.GetUtcNow());
        var lines = store.Logs(job.Id, 5000);
        Assert.Equal((1000, "5", "1004"), (lines.Count, lines[0].Message, lines[^1].Message));
        Assert.Equal(["1003", "1004"], store.Logs(job.Id, 2).Select(line => line.Message));
    }

    [Fact]
    public async Task ManyProducersAndConsumers_RunEveryJobExactlyOnce()
    {
        const int producers = 8;
        const int each = 50;

        using var bench = new Bench();
        var runs = new ConcurrentDictionary<int, int>();
        var running = 0;
        var most = 0;

        bench.Define("disk", new WorkQueueOptions { Concurrency = 6, KeepCompleted = new WorkRetention(1000, TimeSpan.MaxValue) });
        bench.Define("memory", new WorkQueueOptions
        {
            Concurrency = 6, Persistence = WorkPersistence.Memory, KeepCompleted = new WorkRetention(1000, TimeSpan.MaxValue)
        });
        bench.Handle("work", async (work, _) =>
        {
            var now = Interlocked.Increment(ref running);
            InterlockedMax(ref most, now);
            runs.AddOrUpdate(work.Data<int>(), 1, (_, count) => count + 1);
            await Task.Yield();
            work.ReportProgress(100);
            Interlocked.Decrement(ref running);
            return null;
        });
        bench.Queue.Start();

        // A second queue in the same process on the same database: two workers competing for the same jobs.
        using var rival = bench.NewQueue();
        rival.Start();

        await Task.WhenAll(Enumerable.Range(0, producers).Select(producer => Task.Run(() =>
        {
            for (var i = 0; i < each; i++)
            {
                var queue = i % 2 == 0 ? "disk" : "memory";
                bench.Add("work", producer * each + i, r => r with { Queue = queue });
            }
        })));

        // Read from the database and not with WaitAsync, because a rival's jobs finish without telling us.
        await Bench.Until(() => bench.Queue.List(new WorkQuery { States = [WorkState.Completed] }).Total == producers * each);

        Assert.Equal(producers * each, runs.Count);
        Assert.All(runs.Values, count => Assert.Equal(1, count));
        Assert.InRange(most, 1, 24);
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int seen;
        while (value > (seen = Volatile.Read(ref target)) && Interlocked.CompareExchange(ref target, value, seen) != seen)
        {
        }
    }
}
