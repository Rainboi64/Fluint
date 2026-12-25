//
// LifeTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Playing;
using Xunit;

namespace Fluint.Flows.Tests;

/// <summary>Conway's Game of Life, built of general boxes, against what everybody knows about it.</summary>
public class LifeTests
{
    private const string Blinker = "###";
    private const string Glider = ".#./..#/###";

    /// <summary>The boxes of the sample, without the ones that show it.</summary>
    internal static string Flow(int east, int south, string rows, int atEast, int atSouth, string edge = "empty", int up = 1, string start = "pattern")
    {
        var first = start == "pattern"
            ? $$$"""{"name":"start","box":"pattern","set":{"rows":"{{{rows}}}","east":{{{atEast}}},"south":{{{atSouth}}} },"to":{"out":["write"]}}"""
            : """
              {"name":"go","box":"start","to":{"out":["all at first.when"]}}
              {"name":"all at first","box":"cells","to":{"out":["start"]}}
              {"name":"start","box":"chance","set":{"of":0.3},"to":{"yes":["write"]}}
              """;
        return $$$"""
                 {"fluint_flow":1,"beat":1,"grid":{"size":[{{{east}}},{{{up}}},{{{south}}}],"edge":"{{{edge}}}","layers":{"alive":"small"} } }
                 {{{first}}}
                 {"name":"write","box":"write-cells","set":{"layer":"alive"}}
                 {"name":"clock","box":"clock","to":{"out":["later"]}}
                 {"name":"later","box":"wait","set":{"seconds":1},"to":{"out":["all.when"]}}
                 {"name":"all","box":"cells","to":{"out":["count"]}}
                 {"name":"count","box":"cells-around","set":{"layer":"alive"},"to":{"out":["three"]}}
                 {"name":"three","box":"if","set":{"is":"equal","than":3},"to":{"yes":["born"],"no":["two"]}}
                 {"name":"two","box":"if","set":{"is":"equal","than":2},"to":{"no":["die"]}}
                 {"name":"born","box":"write-cells","set":{"layer":"alive","value":1}}
                 {"name":"die","box":"write-cells","set":{"layer":"alive","value":0}}
                 """;
    }

    private static List<(int East, int South)> Alive(FlowHost host, int east, string layer = "alive")
    {
        return host.Runner.ReadGrid(host.Level, layer).Index().Where(cell => cell.Item != 0).Select(cell => (cell.Index % east, cell.Index / east)).ToList();
    }

    [Fact]
    public void ABlinkerTurnsAndComesBack()
    {
        using var host = new FlowHost();
        host.Start(Flow(16, 16, Blinker, 5, 5));
        host.Step(1);
        Assert.Equal([(5, 5), (6, 5), (7, 5)], Alive(host, 16));
        host.Step(1);
        Assert.Equal([(6, 4), (6, 5), (6, 6)], Alive(host, 16));
        host.Step(1);
        Assert.Equal([(5, 5), (6, 5), (7, 5)], Alive(host, 16));
    }

    [Fact]
    public void AGliderMovesByOneCellInFourGenerations_AlsoOverAnEdgeThatWraps()
    {
        using var host = new FlowHost();
        host.Start(Flow(16, 16, Glider, 5, 5, "wrap"));
        host.Step(1);
        var start = Alive(host, 16);
        Assert.Equal([(6, 5), (7, 6), (5, 7), (6, 7), (7, 7)], start);
        host.Step(4);
        Assert.Equal(start.Select(cell => (cell.East + 1, cell.South + 1)), Alive(host, 16));
        host.Step(4 * 15);
        Assert.Equal(start, Alive(host, 16));
    }

    [Fact]
    public void TheGunOfTheSampleShootsAGliderEvery30Generations()
    {
        using var host = new FlowHost();
        host.Write("flows/life.flow", File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "life.flow")));
        Assert.Empty(host.Runner.Check("flows/life.flow"));
        host.Runner.Start(host.Session, new RunStart { Path = "flows/life.flow", Speed = 0, Ticks = 0 });
        host.Step(1);
        var gun = Alive(host, 64);
        Assert.Equal(36, gun.Count);

        // The gun itself is the same again after 30 generations, and there is one more glider of five cells.
        for (var shot = 1; shot <= 3; shot++)
        {
            host.Step(30);
            var now = Alive(host, 64);
            Assert.Equal(36 + 5 * shot, now.Count);
            Assert.Empty(gun.Except(now));
        }

        // What is shown is the generation before.
        var status = host.Step(1);
        Assert.InRange(status.Made, 10, 36 + 15);
        Assert.Equal(status.Made, host.Step(30).Made, 12.0);
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("wrap")]
    public void AnySoupIsTheSameAsWithASimpleLoop(string edge)
    {
        const int size = 101;
        using var host = new FlowHost();
        host.Start(Flow(size, size, "", 0, 0, edge, start: "chance"), 7);
        host.Step(1);
        var cells = host.Runner.ReadGrid(host.Level, "alive").Select(value => (byte)value).ToArray();
        Assert.InRange(cells.Sum(cell => cell), size * size / 5, size * size / 2);
        for (var generation = 0; generation < 50; generation++)
        {
            cells = Next(cells, size, edge == "wrap");
        }

        host.Step(50);
        Assert.Equal(cells, host.Runner.ReadGrid(host.Level, "alive").Select(value => (byte)value));
    }

    [Fact]
    public void AStandingGridAndOneWithDepthHaveTheirOwnNeighbours()
    {
        const string flow = """
            {"fluint_flow":1,"grid":{"size":[SIZE],"layers":{"a":"small","n":"whole"}}}
            {"name":"one","box":"pattern","set":{"rows":"#","east":EAST,"up":1,"south":SOUTH},"to":{"out":["mark"]}}
            {"name":"mark","box":"write-cells","set":{"layer":"a"}}
            {"name":"all","box":"cells","to":{"out":["count"]}}
            {"name":"count","box":"cells-around","set":{"layer":"a","which":"WHICH"},"to":{"out":["write"]}}
            {"name":"write","box":"write-cells","set":{"layer":"n","own":true}}
            """;
        foreach (var (size, which, expected) in new[] { ("5,5,5", "all", 26), ("5,5,5", "sides", 6), ("5,5,1", "all", 8), ("1,5,5", "sides", 4), ("1,5,1", "all", 2) })
        {
            using var host = new FlowHost();
            var parts = size.Split(',');
            host.Start(flow.Replace("SIZE", size).Replace("WHICH", which).Replace("EAST", parts[0] == "1" ? "0" : "2").Replace("SOUTH", parts[2] == "1" ? "0" : "2"));
            host.Step(2);
            Assert.Equal(expected, host.Runner.ReadGrid(host.Level, "n").Sum());
        }
    }

    internal static byte[] Next(byte[] cells, int size, bool wraps)
    {
        var next = new byte[cells.Length];
        for (var z = 0; z < size; z++)
        {
            for (var x = 0; x < size; x++)
            {
                var count = 0;
                for (var dz = -1; dz <= 1; dz++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        var (nx, nz) = (x + dx, z + dz);
                        if (wraps)
                        {
                            (nx, nz) = ((nx + size) % size, (nz + size) % size);
                        }

                        if ((dx != 0 || dz != 0) && nx >= 0 && nz >= 0 && nx < size && nz < size)
                        {
                            count += cells[nz * size + nx];
                        }
                    }
                }

                next[z * size + x] = (byte)(count == 3 || (count == 2 && cells[z * size + x] == 1) ? 1 : 0);
            }
        }

        return next;
    }
}
