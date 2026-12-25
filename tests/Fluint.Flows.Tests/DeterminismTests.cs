//
// DeterminismTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Fluint.Layer.Flows;
using Xunit;

namespace Fluint.Flows.Tests;

/// <summary>The same flow on the same level with the same seed gives the same, to the last bit, on any number of cores.</summary>
public class DeterminismTests
{
    // Writes to the same cells from several sides with other values, adds numbers up that do not add up exactly, and counts.
    private const string Grid = """
        {"fluint_flow":1,"beat":0.1,"grid":{"size":[300,1,300],"edge":"wrap","layers":{"a":"number","b":"small","c":"whole"}}}
        {"name":"all","box":"cells","to":{"out":["dice","mean","low"]}}
        {"name":"dice","box":"chance","set":{"of":0.3},"to":{"yes":["value","value 2"]}}
        {"name":"value","box":"random","set":{"from":-3,"to":3},"to":{"out":["write a","write b"]}}
        {"name":"value 2","box":"random","set":{"from":0,"to":9,"whole":true},"to":{"out":["write a","write b","write c"]}}
        {"name":"mean","box":"cells-around","set":{"layer":"a","what":"average","reach":2},"to":{"out":["write a","sum"]}}
        {"name":"low","box":"cells-around","set":{"layer":"b","what":"sum"},"to":{"out":["much"]}}
        {"name":"much","box":"if","set":{"is":"more","than":20},"to":{"yes":["write c"],"no":["half"]}}
        {"name":"half","box":"calculate","set":{"do":"divide","by":3},"to":{"out":["write a"]}}
        {"name":"sum","box":"count","set":{"what":"sum"},"to":{"out":["big"]}}
        {"name":"big","box":"if","set":{"is":"more","than":0},"to":{"yes":["mark.when"]}}
        {"name":"mark","box":"pattern","set":{"rows":"987/654/321","east":3},"to":{"out":["write a","write c"]}}
        {"name":"write a","box":"write-cells","set":{"layer":"a","own":true}}
        {"name":"write b","box":"write-cells","set":{"layer":"b","own":true}}
        {"name":"write c","box":"write-cells","set":{"layer":"c","own":true}}
        """;

    // A crowd in which everybody wants somewhere, makes others, and dies when it gets too full.
    private const string Objects = """
        {"fluint_flow":1,"beat":0.5}
        {"name":"all","box":"find","to":{"out":["turn","look","born"]}}
        {"name":"turn","box":"turn","set":{"degrees":0,"spread":180},"to":{"out":["go"]}}
        {"name":"go","box":"forward","to":{"out":["move"]}}
        {"name":"move","box":"move","set":{"needs_room":true}}
        {"name":"look","box":"neighbours","set":{"distance":1.2},"to":{"out":["full","number"],"near":["paint"]}}
        {"name":"number","box":"change","set":{"property":"crowd"}}
        {"name":"paint","box":"change","set":{"material":"red"}}
        {"name":"full","box":"if","set":{"is":"more","than":3},"to":{"yes":["die"]}}
        {"name":"die","box":"remove"}
        {"name":"born","box":"chance","set":{"of":0.1},"to":{"yes":["beside"]}}
        {"name":"beside","box":"turn","set":{"spread":90},"to":{"out":["there"]}}
        {"name":"there","box":"forward","set":{"distance":2},"to":{"out":["child"]}}
        {"name":"child","box":"place","set":{"material":"child"}}
        """;

    // Everybody has a clock of their own, and some of the clocks meet.
    private const string Clocks = """
        {"fluint_flow":1,"beat":1,"grid":{"size":[64,1,64],"layers":{"trail":"small"}}}
        {"name":"go","box":"start","to":{"out":["find.when"]}}
        {"name":"find","box":"find","to":{"out":["wait","steady"]}}
        {"name":"wait","box":"wait","set":{"seconds":0.05,"spread":0.4},"to":{"out":["read"]}}
        {"name":"steady","box":"wait","set":{"seconds":0.25},"to":{"out":["mark","steady"]}}
        {"name":"mark","box":"write-cells","set":{"layer":"trail","value":7}}
        {"name":"read","box":"read-cells","set":{"layer":"trail"},"to":{"out":["is marked"],"outside":["back"]}}
        {"name":"is marked","box":"if","to":{"yes":["left"],"no":["right"]}}
        {"name":"left","box":"turn","set":{"degrees":90},"to":{"out":["forward"]}}
        {"name":"right","box":"turn","set":{"degrees":-37.5},"to":{"out":["forward","write"]}}
        {"name":"back","box":"turn","set":{"degrees":180},"to":{"out":["forward"]}}
        {"name":"write","box":"write-cells","set":{"layer":"trail","value":1}}
        {"name":"forward","box":"forward","to":{"out":["move","wait"]}}
        {"name":"move","box":"move"}
        """;

    private static readonly int[] Cores = [1, 2, Environment.ProcessorCount];

    public static TheoryData<string> Flows => new() { "grid", "objects", "clocks" };

    [Theory]
    [MemberData(nameof(Flows))]
    public void TheSameOnAnyNumberOfCores(string kind)
    {
        var (flow, blocks, ticks) = kind switch { "grid" => (Grid, 0, 12), "objects" => (Objects, 900, 12), _ => (Clocks, 400, 150) };
        var results = new HashSet<string>();
        var levels = new HashSet<string>();
        for (var time = 0; time < 4; time++)
        {
            // One core has nobody to race with, so once is enough. It is also by far the slowest.
            foreach (var cores in Cores.Where(cores => cores > 1 || time == 0))
            {
                using var host = new FlowHost();
                Fill(host, blocks);
                host.Start(flow, 42, cores);
                var status = host.Step(ticks);
                Assert.True(status.State == FlowState.Paused, status.Problem?.ToString());
                results.Add(status.Fingerprint!);
                Assert.Equal(FlowState.Stopped, host.Runner.Stop(host.Level).State);
                levels.Add(host.State());
            }
        }

        Assert.Single(results);
        Assert.Single(levels);

        // And it is not just that nothing happens.
        using var other = new FlowHost();
        Fill(other, blocks);
        other.Start(flow, 43);
        Assert.DoesNotContain(other.Step(ticks).Fingerprint!, results);
    }

    [Fact]
    public void RandomFlowsAreTheSameOnAnyNumberOfCores()
    {
        var moved = 0L;
        var different = new ConcurrentQueue<string>();
        // Several at a time, because one core is what takes the longest. That they disturb each other only makes it harder.
        Parallel.For(0, 30, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) }, seed =>
        {
            using var host = new FlowHost();
            Fill(host, 300);
            var flow = RandomFlow(new Random(seed));
            var results = new HashSet<string>();
            foreach (var cores in Cores)
            {
                host.Start(flow, seed, cores, new FlowLimits { SecondsPerTick = 10_000, MadeObjects = 2000 });
                var status = host.Step(15);
                Interlocked.Add(ref moved, status.Wires.Sum(wire => wire.Total));
                results.Add($"{status.State} {status.Problem} {status.Ticks} {status.Fingerprint} {string.Join(' ', status.Wires.Select(wire => wire.Total))}");
                if (!status.HasEnded)
                {
                    host.Runner.Stop(host.Level, false); // The next one finds the level as this one did.
                }
            }

            if (results.Count != 1)
            {
                different.Enqueue($"Seed {seed}:\n{string.Join('\n', results)}\n{flow}");
            }
        });

        Assert.Empty(different);
        Assert.True(moved > 500_000, $"Only {moved} things went through the wires.");
    }

    /// <summary>Boxes in a row, each fed from some of those before it, and some loops through a box that waits.</summary>
    private static string RandomFlow(Random random)
    {
        var text = new StringBuilder("""{"fluint_flow":1,"beat":0.1,"grid":{"size":[64,2,64],"at":[-32,0,-32],"edge":"wrap","layers":{"n":"number","s":"small"}}}""").Append('\n');
        text.Append(Kinds(random));
        return text.ToString();

        static string Kinds(Random random)
        {
            var lines = new StringBuilder();
            foreach (var kind in new[] { "cell", "block" })
            {
                var names = Enumerable.Range(0, random.Next(6, 14)).Select(i => $"{kind} {i}").ToList();
                var wires = names.ToDictionary(name => name, _ => new List<string>());
                var boxes = new Dictionary<string, (string Box, string Set)>();
                for (var i = 0; i < names.Count; i++)
                {
                    boxes[names[i]] = i == 0 ? (kind == "cell" ? "cells" : "find", "{}") : Pick(random, kind);
                    if (i == 0)
                    {
                        continue;
                    }

                    var senders = names.Take(i).Where(name => !IsEnd(boxes[name].Box)).ToList();
                    for (var wire = 0; wire < random.Next(1, 3); wire++)
                    {
                        wires[senders[random.Next(senders.Count)]].Add($"{names[i]}.in");
                    }
                }

                foreach (var name in names)
                {
                    var (box, set) = boxes[name];
                    var outputs = box is "if" or "chance" ? new[] { "yes", "no" } : ["out"];
                    var ports = wires[name].GroupBy(_ => outputs[random.Next(outputs.Length)])
                        .Select(port => $"\"{port.Key}\":[{string.Join(',', port.Distinct().Select(target => $"\"{target}\""))}]");
                    lines.Append(CultureInfo.InvariantCulture, $"{{\"name\":\"{name}\",\"box\":\"{box}\",\"set\":{set},\"to\":{{{string.Join(',', ports)}}}}}\n");
                }
            }

            return lines.ToString();
        }

        static bool IsEnd(string box)
        {
            return box is "write-cells" or "move" or "place" or "change" or "remove";
        }

        static (string, string) Pick(Random random, string kind)
        {
            (string, string)[] both =
            [
                ("if", $$"""{"is":"at_least","than":{{random.Next(-1, 3)}}}"""), ("chance", $$"""{"of":0.{{random.Next(1, 9)}}}"""), ("random", """{"from":-1,"to":4}"""),
                ("calculate", $$"""{"do":"multiply","by":1.{{random.Next(1, 9)}}}"""), ("wait", $$"""{"seconds":0.{{random.Next(1, 4)}},"spread":{{random.Next(2)}}}"""),
                ("write-cells", """{"layer":"n","own":true}"""), ("write-cells", """{"layer":"s","own":true}"""), ("compare", """{"is":"more","than":1}""")
            ];
            (string, string)[] own = kind == "cell"
                ? [("cells-around", """{"layer":"n","what":"sum"}"""), ("cells-around", """{"layer":"s","what":"largest","which":"sides"}"""), ("read-cells", """{"layer":"n"}""")]
                :
                [
                    ("neighbours", """{"distance":2}"""), ("turn", """{"degrees":10,"spread":90}"""), ("forward", """{"distance":1.5}"""), ("move", """{"needs_room":true}"""), ("move", "{}"),
                    ("place", """{"up":1,"width":0.5}"""), ("change", """{"property":"p"}"""), ("remove", "{}"), ("read-cells", """{"layer":"n"}""")
                ];
            var all = both.Concat(own).Concat(own).ToArray();
            return all[random.Next(all.Length)];
        }
    }

    internal static void Fill(FlowHost host, int blocks)
    {
        if (blocks == 0)
        {
            return;
        }

        var random = new Random(5);
        var side = (int)Math.Sqrt(blocks);
        host.Do("[" + string.Join(',', Enumerable.Range(0, blocks).Select(i =>
        {
            var (x, z) = (i % side * 2 + random.Next(2), i / side * 2 + random.Next(2));
            return $$"""{"op":"create_box","name":"b{{i}}","min":[{{x}},0,{{z}}],"max":[{{x + 1}},1,{{z + 1}}]}""";
        })) + "]");
    }
}
