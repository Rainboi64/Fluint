//
// SpeedTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using System.Globalization;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Flows.Tests;

/// <summary>
///     Measures, and only when asked to, because a busy computer would make it fail:
///     <c>FLUINT_FLOW_SPEED=1 dotnet test tests/Fluint.Flows.Tests -c Release --filter SpeedTests</c>.
/// </summary>
public class SpeedTests(ITestOutputHelper output)
{
    private static bool IsAsked => Environment.GetEnvironmentVariable("FLUINT_FLOW_SPEED") == "1";

    [Fact]
    public void TheGameOfLife()
    {
        if (!IsAsked)
        {
            return;
        }

        output.WriteLine("| cells | simple loop, 1 core | boxes, 1 core | boxes, all cores | box in C#, 1 core | box in C#, all cores |");
        foreach (var (size, ticks) in new[] { (32, 1000), (128, 200), (512, 30), (1024, 10), (4096, 2) })
        {
            var boxes = LifeTests.Flow(size, size, "", 0, 0, "wrap", start: "chance");

            // The same rule written as one box that looks at every cell by itself.
            var own = boxes[..boxes.IndexOf("{\"name\":\"count\"", StringComparison.Ordinal)] + """
                {"name":"count","box":"test-life","to":{"out":["result"]}}
                {"name":"result","box":"write-cells","set":{"layer":"alive","own":true}}
                """;
            output.WriteLine($"| {size}² | {Show(Loop(size, ticks))} | {Show(Flow(boxes, size, ticks, 1))} | {Show(Flow(boxes, size, ticks, 0))} | {Show(Flow(own, size, ticks, 1))} | {Show(Flow(own, size, ticks, 0))} |");
        }
    }

    [Theory]
    [InlineData(1000)]
    [InlineData(5000)]
    public void Objects(int blocks)
    {
        if (!IsAsked)
        {
            return;
        }

        foreach (var cores in new[] { 1, 0 })
        {
            using var host = new FlowHost();
            DeterminismTests.Fill(host, blocks);
            var clock = Stopwatch.StartNew();
            host.Start("""
                {"fluint_flow":1,"beat":0.1}
                {"name":"all","box":"find","to":{"out":["turn"]}}
                {"name":"turn","box":"turn","set":{"degrees":0,"spread":180},"to":{"out":["go"]}}
                {"name":"go","box":"forward","to":{"out":["look"]}}
                {"name":"look","box":"neighbours","set":{"distance":2},"to":{"out":["move"]}}
                {"name":"move","box":"move","set":{"needs_room":true}}
                """, cores: cores);
            var start = clock.Elapsed.TotalMilliseconds;
            host.Step(5);
            clock.Restart();
            host.Step(20);
            var tick = clock.Elapsed.TotalMilliseconds / 20;
            clock.Restart();
            var status = host.Runner.Stop(host.Level);
            Assert.Null(status.Problem);
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{blocks} blocks, {(cores == 0 ? "all cores" : "1 core")}: start {start:0} ms, a tick {tick:0.0} ms, writing {status.Changed} changes into the level {clock.Elapsed.TotalMilliseconds:0} ms; in boxes {string.Join(", ", status.Boxes.Select(box => $"{box.Box} {box.Milliseconds / 25:0.0}"))} ms a tick"));
        }
    }

    private static string Show(double cellsPerSecond)
    {
        return $"{(cellsPerSecond / 1e6).ToString(cellsPerSecond < 1e7 ? "0.0" : "0", CultureInfo.InvariantCulture)} M/s";
    }

    /// <summary>The best of some, because other programs run too.</summary>
    private static double Best(Func<double> measure)
    {
        return Enumerable.Range(0, 3).Max(_ => measure());
    }

    private static double Flow(string flow, int size, int ticks, int cores)
    {
        using var host = new FlowHost(services => services.AddModule(typeof(Life)));
        host.Start(flow, cores: cores);
        Assert.Null(host.Step(Math.Max(ticks / 2, 3)).Problem);
        return Best(() =>
        {
            var clock = Stopwatch.StartNew();
            Assert.Null(host.Step(ticks).Problem);
            return (double)size * size * ticks / clock.Elapsed.TotalSeconds;
        });
    }

    private static double Loop(int size, int ticks)
    {
        var random = new Random(1);
        var cells = Enumerable.Range(0, size * size).Select(_ => random.NextDouble() < 0.3 ? (byte)1 : (byte)0).ToArray();
        var next = new byte[cells.Length];
        return Best(() =>
        {
            var clock = Stopwatch.StartNew();
            for (var tick = 0; tick < ticks; tick++)
            {
                Step(cells, next, size);
                (cells, next) = (next, cells);
            }

            return (double)size * size * ticks / clock.Elapsed.TotalSeconds;
        });
    }

    /// <summary>What a programmer writes first.</summary>
    internal static void Step(byte[] cells, byte[] next, int size)
    {
        for (var z = 0; z < size; z++)
        {
            for (var x = 0; x < size; x++)
            {
                var count = 0;
                for (var dz = -1; dz <= 1; dz++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        if (dx != 0 || dz != 0)
                        {
                            count += cells[(z + dz + size) % size * size + (x + dx + size) % size];
                        }
                    }
                }

                next[z * size + x] = count == 3 || (count == 2 && cells[z * size + x] == 1) ? (byte)1 : (byte)0;
            }
        }
    }

    [FlowNode("test-life", "The Game of Life, cell by cell.")]
    [Reach(1)]
    [In<Cell>("in")]
    [Out<Cell>("out")]
    public sealed class Life : IFlowNode
    {
        public void Run(IFlow flow)
        {
            var grid = flow.Grid;
            var size = grid.Info.East;
            var output = flow.Output("out");
            foreach (var cell in flow.Read<Cell>("in"))
            {
                var (x, _, z) = grid.Info.CoordinatesOf(cell.Id);
                var count = 0;
                for (var dz = -1; dz <= 1; dz++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        if (dx != 0 || dz != 0)
                        {
                            count += (int)grid.Read(0, (z + dz + size) % size * size + (x + dx + size) % size);
                        }
                    }
                }

                output.Send(cell, count == 3 || (count == 2 && grid.Read(0, cell.Id) == 1) ? 1 : 0);
            }
        }
    }
}
