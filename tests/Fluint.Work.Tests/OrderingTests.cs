using System.Collections.Concurrent;
using Fluint.Layer.Work;

namespace Fluint.Work.Tests;

/// <summary>Which job runs when: order, priority, concurrency, delay, deduplication.</summary>
public class OrderingTests
{
    [Fact]
    public async Task Jobs_RunInTheOrderTheyWereAdded_AndLowerPriorityNumbersFirst()
    {
        using var bench = new Bench();
        var order = new ConcurrentQueue<string>();
        bench.Handle("note", work =>
        {
            order.Enqueue(work.Data<string>());
            return null;
        });

        bench.Add("note", "first");
        bench.Add("note", "second");
        bench.Add("note", "later", r => r with { Priority = 10 });
        bench.Add("note", "urgent", r => r with { Priority = -1 });

        for (var i = 0; i < 4; i++)
        {
            await bench.Round();
        }

        Assert.Equal(["urgent", "first", "second", "later"], order);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task AQueue_NeverRunsMoreThanItsConcurrency_AndQueuesDoNotShareIt(int concurrency)
    {
        using var bench = new Bench();
        var release = new TaskCompletionSource();
        bench.Define("busy", new WorkQueueOptions { Concurrency = concurrency });
        bench.Handle("wait", async (_, _) =>
        {
            await release.Task;
            return null;
        });

        var ids = Enumerable.Range(0, 5).Select(_ => bench.Add("wait", null, r => r with { Queue = "busy" }).Id).ToList();
        var other = bench.Add("wait");
        bench.Step();
        bench.Step();

        var busy = bench.Queue.Queues().Single(queue => queue.Name == "busy");
        Assert.Equal(concurrency, busy.Count(WorkState.Active));
        Assert.Equal(5 - concurrency, busy.Count(WorkState.Waiting));
        Assert.Equal(WorkState.Active, bench.Queue.Get(other.Id).State);

        release.SetResult();
        foreach (var id in ids)
        {
            while (!bench.Queue.Get(id).State.IsFinished())
            {
                await bench.Round();
            }
        }
    }

    [Fact]
    public async Task ADelayedJob_StartsWhenItsTimeComes_AndNotBefore()
    {
        using var bench = new Bench();
        bench.Handle("later", _ => null);

        var job = bench.Add("later", null, r => r with { Delay = TimeSpan.FromMinutes(10) });
        Assert.Equal(WorkState.Delayed, job.State);
        Assert.Equal(bench.Clock.GetUtcNow() + TimeSpan.FromMinutes(10), bench.Step());

        bench.Clock.Advance(TimeSpan.FromMinutes(10) - TimeSpan.FromMilliseconds(1));
        bench.Step();
        Assert.Equal(WorkState.Delayed, bench.Queue.Get(job.Id).State);

        bench.Clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(WorkState.Completed, (await bench.Finish(job.Id)).State);
    }

    [Fact]
    public async Task TheLoop_WakesByItselfForNewAndDelayedJobs()
    {
        using var bench = new Bench();
        bench.Handle("work", _ => null);
        bench.Queue.Start();

        var now = bench.Add("work");
        Assert.Equal(WorkState.Completed, (await bench.Queue.WaitAsync(now.Id).WaitAsync(Bench.Patience)).State);

        var later = bench.Add("work", null, r => r with { Delay = TimeSpan.FromHours(1) });
        var waiting = bench.Queue.WaitAsync(later.Id);
        Assert.False(waiting.IsCompleted);

        bench.Clock.Advance(TimeSpan.FromHours(1));
        // The loop may still have been on its way to sleep when the clock moved; Refresh is what a timer calls.
        bench.Queue.Refresh();
        Assert.Equal(WorkState.Completed, (await waiting.WaitAsync(Bench.Patience)).State);
    }

    [Fact]
    public async Task Promote_RunsADelayedJobNow()
    {
        using var bench = new Bench();
        bench.Handle("later", _ => null);
        var job = bench.Add("later", null, r => r with { Delay = TimeSpan.FromDays(1) });

        Assert.Equal(WorkState.Waiting, bench.Queue.Promote(job.Id).State);
        Assert.Null(bench.Queue.Promote(job.Id));
        Assert.Equal(WorkState.Completed, (await bench.Finish(job.Id)).State);
    }

    [Fact]
    public async Task AnId_IsUsedOnce_UntilTheJobIsRemovedOrMayBeReplaced()
    {
        using var bench = new Bench();
        bench.Handle("save", _ => null);
        WorkRequest Save(int data, bool replace = false) =>
            Bench.Request("save", data, r => r with { Id = "save:castle", ReplaceFinished = replace });

        Assert.True(bench.Queue.Add(Save(1)).Added);
        var second = bench.Queue.Add(Save(2, true));
        Assert.False(second.Added);
        Assert.Equal(1, WorkJson.To<int>(second.Item.Data));

        await bench.Finish("save:castle");
        Assert.False(bench.Queue.Add(Save(3)).Added);

        var replaced = bench.Queue.Add(Save(4, true));
        Assert.True(replaced.Added);
        Assert.Equal(4, WorkJson.To<int>(replaced.Item.Data));
        Assert.Equal(1, bench.Queue.List(new WorkQuery()).Total);

        Assert.True(bench.Queue.Remove("save:castle"));
        Assert.True(bench.Queue.Add(Save(5)).Added);
    }

    [Fact]
    public void AnId_CannotBelongToTwoQueues_OrLookLikeAGeneratedOne()
    {
        using var bench = new Bench();
        bench.Define("memory", new WorkQueueOptions { Persistence = WorkPersistence.Memory });
        bench.Add("x", null, r => r with { Id = "mine" });

        Assert.Throws<InvalidOperationException>(() => bench.Add("x", null, r => r with { Id = "mine", Queue = "b" }));
        Assert.Throws<InvalidOperationException>(() =>
            bench.Add("x", null, r => r with { Id = "mine", Queue = "memory" }));
        Assert.Throws<ArgumentException>(() => bench.Add("x", null, r => r with { Id = "17" }));
        Assert.Throws<ArgumentException>(() => bench.Add("x", null, r => r with { Id = "m17" }));
        Assert.Equal(1, bench.Queue.List(new WorkQuery()).Total);
    }

    [Fact]
    public void Threads_AddingTheSameId_AddOneJob()
    {
        using var bench = new Bench();
        var added = 0;

        Parallel.For(0, 32, _ =>
        {
            if (bench.Queue.Add(Bench.Request("x", null, r => r with { Id = "once" })).Added)
            {
                Interlocked.Increment(ref added);
            }
        });

        Assert.Equal(1, added);
    }

    [Fact]
    public async Task APausedQueue_StartsNothingUntilItIsResumed()
    {
        using var bench = new Bench();
        bench.Handle("work", _ => null);
        bench.Queue.Pause("default");
        var job = bench.Add("work");

        bench.Step();
        Assert.Equal(WorkState.Waiting, bench.Queue.Get(job.Id).State);
        Assert.True(bench.Queue.Queues().Single().Paused);

        bench.Queue.Resume("default");
        Assert.Equal(WorkState.Completed, (await bench.Finish(job.Id)).State);
    }
}
