using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Fluint.Layer.DependencyInjection;
using Xunit;

namespace Fluint.Layer.Tests;

public class ConcurrencyTests
{
    private const int Threads = 16;
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(30);

    /// <summary>
    ///     Runs <paramref name="work" /> on <see cref="Threads" /> real threads that all start at the same
    ///     instant, and fails instead of hanging if they deadlock.
    /// </summary>
    private static T[] RunTogether<T>(Func<int, T> work)
    {
        using var barrier = new Barrier(Threads);
        var results = new T[Threads];
        Exception failure = null;

        var threads = Enumerable.Range(0, Threads).Select(index => new Thread(() =>
        {
            try
            {
                barrier.SignalAndWait(Deadline);
                results[index] = work(index);
            }
            catch (Exception exception)
            {
                Interlocked.CompareExchange(ref failure, exception, null);
            }
        })).ToArray();

        foreach (var thread in threads)
        {
            thread.Start();
        }

        foreach (var thread in threads)
        {
            Assert.True(thread.Join(Deadline), "a thread did not finish: deadlock?");
        }

        Assert.Null(failure);
        return results;
    }

    [Fact]
    public void ManyThreadsAskingForOneSingleton_GetTheSameObject_BuiltOnce()
    {
        var collection = Build.Collection();
        collection.MapSingleton<ISlowService, SlowService>();
        using var packet = collection.GenerateModulePacket(null);

        var results = RunTogether(_ => packet.GetSingleton<ISlowService>());

        Assert.All(results, result => Assert.Same(results[0], result));
        Assert.Equal(1, packet.GetSingleton<IEventLog>().Count("ctor:SlowService"));
    }

    [Fact]
    public void ThreadsAskingForSingletonsThatDependOnEachOther_DoNotDeadlock()
    {
        var collection = Build.Collection();
        collection.MapSingleton<IEngine, Engine>();
        collection.MapSingleton<IFuelTank, FuelTank>();
        using var packet = collection.GenerateModulePacket(null);

        // Half the threads ask for the engine (which needs the tank), half ask for the tank directly.
        var results = RunTogether<object>(index =>
            index % 2 == 0 ? packet.GetSingleton<IEngine>() : packet.GetSingleton<IFuelTank>());

        var engine = packet.GetSingleton<IEngine>();
        var tank = packet.GetSingleton<IFuelTank>();
        var log = packet.GetSingleton<IEventLog>();

        Assert.Same(tank, engine.Tank);
        Assert.All(results, result => Assert.True(ReferenceEquals(result, engine) || ReferenceEquals(result, tank)));
        Assert.Equal(1, log.Count("ctor:Engine"));
        Assert.Equal(1, log.Count("ctor:FuelTank"));
    }

    [Fact]
    public void ManyThreadsAskingForTheInstancedModules_GetTheSameList_BuiltOnce()
    {
        var collection = Build.Collection();
        collection.AddInstanced<AlphaPlugin>();
        collection.AddInstanced<BetaPlugin>();
        using var packet = collection.GenerateModulePacket(null);

        var results = RunTogether(_ => packet.GetInstances().ToArray());
        var log = packet.GetSingleton<IEventLog>();

        Assert.All(results, result =>
        {
            Assert.Same(results[0][0], result[0]);
            Assert.Same(results[0][1], result[1]);
        });
        Assert.Equal(1, log.Count("ctor:AlphaPlugin"));
        Assert.Equal(1, log.Count("ctor:BetaPlugin"));
    }

    [Fact]
    public void TransientsOnManyThreads_AreAllDifferent_AndShareTheSingletonTheyNeed()
    {
        var collection = Build.Collection();
        collection.MapTransient<IBrush, Brush>();
        using var packet = collection.GenerateModulePacket(null);

        var results = RunTogether(_ => packet.CreateTransient<IBrush>());

        Assert.Equal(Threads, results.Distinct().Count());
        Assert.Equal(Threads, packet.GetSingleton<IEventLog>().Count("ctor:Brush"));
    }

    [Fact]
    public async Task ACircleOnOneThread_DoesNotPoisonAnotherThread()
    {
        // Each thread keeps its own "what am I building" chain. A failure on one must not leak into another.
        var collection = Build.Collection();
        collection.MapSingleton<IChicken, Chicken>();
        collection.MapSingleton<IEgg, Egg>();
        collection.MapSingleton<IPalette, Palette>();
        using var packet = collection.GenerateModulePacket(null);

        var failing = Task.Run(() => Assert.Throws<ModuleException>(() => packet.GetSingleton<IChicken>()));
        var working = Task.Run(() => packet.GetSingleton<IPalette>());

        await failing.WaitAsync(Deadline);
        Assert.NotNull(await working.WaitAsync(Deadline));
    }
}
