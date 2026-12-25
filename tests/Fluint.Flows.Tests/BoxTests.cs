//
// BoxTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Concurrent;
using Fluint.Layer;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Xunit;

namespace Fluint.Flows.Tests;

public class BoxTests
{
    [Fact]
    public void ABoxOfAPersonIsLikeTheBuiltInOnes()
    {
        using var host = new FlowHost(services => services.AddModule(typeof(NothingAbove)));
        host.Do("""[{"op":"create_box","name":"low","min":[0,0,0],"max":[1,1,1]},{"op":"create_box","name":"high","min":[0,1,0],"max":[1,2,1]},{"op":"create_box","name":"alone","min":[5,0,0],"max":[6,1,1]}]""");
        host.Start("""
            {"fluint_flow":1}
            {"name":"all","box":"find","to":{"out":["above"]}}
            {"name":"above","box":"nothing-above","to":{"yes":["red"],"rest":["blue"]}}
            {"name":"red","box":"change","set":{"material":"red"}}
            {"name":"blue","box":"change","set":{"material":"blue"}}
            """);
        Assert.Null(host.Step(1).Problem);
        host.Runner.Stop(host.Level);
        Assert.Equal(["alone red", "high red", "low blue"], Blocks(host).Select(block => $"{block.Name} {block.Material}").Order());
    }

    [Fact]
    public void BlocksBecomeCells_AndCellsBecomeFewBlocks()
    {
        using var host = new FlowHost();
        host.Do("""[{"op":"create_box","min":[0,0,0],"max":[4,2,3]},{"op":"create_box","min":[6,0,6],"max":[7,3,8]}]""");
        host.Start("""
            {"fluint_flow":1,"grid":{"size":[8,4,8],"layers":{"full":"small"}}}
            {"name":"start","box":"start","to":{"out":["all.when"]}}
            {"name":"all","box":"find","to":{"out":["fill"]}}
            {"name":"fill","box":"blocks-to-cells","to":{"out":["write"]}}
            {"name":"write","box":"write-cells","set":{"layer":"full"}}
            {"name":"later","box":"clock","set":{"seconds":1},"to":{"out":["cells.when"]}}
            {"name":"cells","box":"cells","to":{"out":["read"]}}
            {"name":"read","box":"read-cells","set":{"layer":"full"},"to":{"out":["show"]}}
            {"name":"show","box":"cells-to-blocks","set":{"material":"shown"}}
            """);
        var status = host.Step(2);
        Assert.Null(status.Problem);
        Assert.Equal(4 * 2 * 3 + 1 * 3 * 2, host.Runner.ReadGrid(host.Level, "full").Sum());
        host.Step(1);
        host.Runner.Stop(host.Level);

        // The grid has three dimensions, and what was two blocks is two blocks again.
        var shown = Blocks(host).Where(block => block.Material == "shown").Select(block => block.Bounds).OrderBy(bounds => bounds.Min.X).ToList();
        Assert.Equal([(new Vector3(0, 0, 0), new Vector3(4, 2, 3)), (new Vector3(6, 0, 6), new Vector3(7, 3, 8))], shown.Select(bounds => (bounds.Min, bounds.Max)));
    }

    [Fact]
    public void TheAntsLeaveTrails_EachAtItsOwnSpeed()
    {
        var results = new HashSet<string>();
        foreach (var cores in new[] { 1, Environment.ProcessorCount })
        {
            using var host = new FlowHost();
            host.Start(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "ants.flow")), 7, cores);
            var early = host.Step(60);
            Assert.Null(early.Problem);
            var trail = host.Runner.ReadGrid(host.Level, "trail").Sum();
            var late = host.Step(3000);
            Assert.Null(late.Problem);
            Assert.True(trail > 0 && host.Runner.ReadGrid(host.Level, "trail").Sum() > trail);
            results.Add(late.Fingerprint!);
            host.Runner.Stop(host.Level);
            Assert.Equal(5, Blocks(host).Count(block => block.Material == "red"));
        }

        Assert.Single(results);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(6)]
    public void WhichPartRunsWhereAndWhenDoesNotMatter(int order)
    {
        const string flow = """
            {"fluint_flow":1,"beat":0.1,"grid":{"size":[256,1,256],"edge":"wrap","layers":{"a":"number","b":"small"}}}
            {"name":"all","box":"cells","to":{"out":["dice","mean"]}}
            {"name":"dice","box":"random","set":{"from":-3,"to":3},"to":{"out":["a","sum"]}}
            {"name":"mean","box":"cells-around","set":{"layer":"a","what":"average","reach":3},"to":{"out":["a","sum"]}}
            {"name":"a","box":"write-cells","set":{"layer":"a","own":true}}
            {"name":"sum","box":"count","set":{"what":"sum"},"to":{"out":["none"]}}
            {"name":"none","box":"if"}
            """;
        using var normal = new FlowHost();
        normal.Start(flow);
        var expected = normal.Step(10).Fingerprint;

        var shuffled = new Shuffled(order);
        using var host = new FlowHost(services => services.AddInstance<ICoreScheduler>(shuffled));
        host.Start(flow, cores: 7);
        Assert.Equal(expected, host.Step(10).Fingerprint);
        Assert.True(shuffled.Parts > 100, $"Only {shuffled.Parts} parts were shared out.");
    }

    [Fact]
    public void SeveralCoresWork_AndASmallFlowStaysOnOne()
    {
        if (Environment.ProcessorCount < 4)
        {
            return;
        }

        using var host = new FlowHost(services => services.AddModule(typeof(Heavy)));
        Heavy.Threads.Clear();
        host.Start("""
            {"fluint_flow":1,"grid":{"size":[512,1,512],"layers":{"a":"small"}}}
            {"name":"all","box":"cells","to":{"out":["heavy"]}}
            {"name":"heavy","box":"test-heavy"}
            """, cores: 4);
        host.Step(10);
        Assert.InRange(Heavy.Threads.Count, 2, 4);
        host.Runner.Stop(host.Level);

        Heavy.Threads.Clear();
        host.Start("""
            {"fluint_flow":1,"grid":{"size":[8,1,8],"layers":{"a":"small"}}}
            {"name":"all","box":"cells","to":{"out":["heavy"]}}
            {"name":"heavy","box":"test-heavy"}
            """, cores: 4);
        host.Step(10);
        Assert.Single(Heavy.Threads);
    }

    private static List<(string Name, string Material, LevelBounds Bounds)> Blocks(FlowHost host)
    {
        return host.Level.Objects().Where(entity => host.Level.Registry.Has<SolidShape>(entity))
            .Select(entity => (host.Level.NameOf(entity), host.Level.Registry.TryGet<SolidShape>(entity, out var solid) ? MaterialOf(solid) : "", host.Level.BoundsOf(entity)!.Value)).ToList();
    }

    private static string MaterialOf(SolidShape solid)
    {
        return solid.Solid.Faces[0].Material;
    }

    /// <summary>The box from docs/articles/flows.md, letter by letter.</summary>
    [FlowNode("nothing-above", "Tells blocks that have something on top from those that have not.")]
    [Reach(1)]
    [In<Block>("in", "The blocks.")]
    [Out<Block>("yes", "Nothing is on top of these.")]
    [Out<Block>("rest", "All others.")]
    public sealed class NothingAbove : IFlowNode
    {
        public void Run(IFlow flow)
        {
            foreach (var block in flow.Read<Block>("in"))
            {
                flow.Send(block.Above.IsEmpty ? "yes" : "rest", block);
            }
        }
    }

    [FlowNode("test-heavy", "Takes a while for every cell.")]
    [Reach(0)]
    [In<Cell>("in")]
    public sealed class Heavy : IFlowNode
    {
        public static readonly ConcurrentDictionary<int, bool> Threads = new();

        public void Run(IFlow flow)
        {
            Threads.TryAdd(Environment.CurrentManagedThreadId, true);
            foreach (var _ in flow.Read<Cell>("in"))
            {
                Thread.SpinWait(5);
            }
        }
    }

    /// <summary>The worst scheduler there can be: every part on a thread of its own, in a mixed order, with pauses.</summary>
    private sealed class Shuffled(int seed) : ICoreScheduler
    {
        public int Parts { get; private set; }

        public void Run(int parts, int cores, Action<int, int> work)
        {
            Parts += parts;
            var random = new Random(seed * 1000 + parts);
            var order = Enumerable.Range(0, parts).ToArray();
            random.Shuffle(order);
            var next = -1;
            var threads = Enumerable.Range(0, Math.Min(cores, seed)).Select(worker => new Thread(() =>
            {
                for (int i; (i = Interlocked.Increment(ref next)) < parts;)
                {
                    Thread.SpinWait(order[i] * 37 % 5000);
                    work(order[i], worker);
                }
            })).ToList();
            threads.ForEach(thread => thread.Start());
            threads.ForEach(thread => thread.Join());
        }
    }
}
