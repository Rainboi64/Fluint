//
// SpeedTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using System.Globalization;
using System.Text;
using Fluint.Layer.Playing;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Scripts.Tests;

/// <summary>
///     Measures scripts against flows and against C#, and only when asked to, because a busy computer would make it fail:
///     <c>FLUINT_FLOW_SPEED=1 fluint-queue --alone dotnet test tests/Fluint.Scripts.Tests -c Release --filter SpeedTests</c>.
/// </summary>
public class SpeedTests(ITestOutputHelper output)
{
    private const int East = 128;
    private const int Up = 32;
    private const int FireTicks = 40;

    private const string LifeFlow = """
        {"fluint_flow":1,"beat":1,"grid":{"size":[SIZE,1,SIZE],"edge":"wrap","layers":{"alive":"small"}}}
        {"name":"go","box":"start","to":{"out":["all at first.when"]}}
        {"name":"all at first","box":"cells","to":{"out":["start"]}}
        {"name":"start","box":"chance","set":{"of":0.3},"to":{"yes":["write"]}}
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

    // The rule of samples/scripts/fire.script, with fuel everywhere and nothing to look at.
    private const string Fire = """
        {"fluint_script":1,"beat":1,"grid":{"size":[128,32,128],"cell":1}}
        {"variable":"Catch","type":"number","default":0.35,"setting":true,"min":0,"max":1}
        {"variable":"Fire","type":"truth","per":"cell"}
        {"variable":"Fuel","type":"truth","per":"cell","default":true}
        {"name":"any fire","box":"any-cell-beside","set":{"has":"Fire","within":1}}
        {"name":"at first","box":"start","then":"start"}
        {"name":"beat","box":"every-cell","then":"burning"}
        {"name":"burning","box":"if","from":{"is":"fire"},"then":{"no":"can catch","yes":"dies"}}
        {"name":"burns out","box":"chance","set":{"of":0.12}}
        {"name":"can catch","box":"if","from":{"is":"dry and near"},"then":{"yes":"light"}}
        {"name":"catches","box":"chance","from":{"of":"ease"}}
        {"name":"dies","box":"if","from":{"is":"burns out"},"then":{"yes":"put out"}}
        {"name":"dry and near","box":"all-of","from":{"a":"fuel","b":"any fire","c":"catches"}}
        {"name":"ease","box":"get:Catch"}
        {"name":"fire","box":"get:Fire"}
        {"name":"fuel","box":"get:Fuel"}
        {"name":"light","box":"set:Fire","set":{"to":true}}
        {"name":"put out","box":"set:Fire","set":{"to":false},"then":"used up"}
        {"name":"spark cell","box":"cell-at","set":{"at":[64.5,16.5,64.5]}}
        {"name":"start","box":"set:Fire","from":{"cell":"spark cell"},"set":{"to":true}}
        {"name":"used up","box":"set:Fuel","set":{"to":false}}
        """;

    private const string FireFlow = """
        {"fluint_flow":1,"beat":1,"grid":{"size":[128,32,128],"cell":1,"layers":{"fire":"small","fuel":"small"}}}
        {"name":"go","box":"start","to":{"out":["all at first.when"]}}
        {"name":"all at first","box":"cells","to":{"out":["fill"]}}
        {"name":"fill","box":"write-cells","set":{"layer":"fuel","value":1}}
        {"name":"spark","box":"pattern","set":{"rows":"#","east":64,"south":64,"up":16},"to":{"out":["light"]}}
        {"name":"clock","box":"clock","to":{"out":["later"]}}
        {"name":"later","box":"wait","set":{"seconds":1},"to":{"out":["all.when"]}}
        {"name":"all","box":"cells","to":{"out":["read fire"]}}
        {"name":"read fire","box":"read-cells","set":{"layer":"fire"},"to":{"out":["burning"]}}
        {"name":"burning","box":"if","set":{"is":"more","than":0},"to":{"yes":["burns out"],"no":["read fuel"]}}
        {"name":"burns out","box":"chance","set":{"of":0.12},"to":{"yes":["put out","use up"]}}
        {"name":"put out","box":"write-cells","set":{"layer":"fire","value":0}}
        {"name":"use up","box":"write-cells","set":{"layer":"fuel","value":0}}
        {"name":"read fuel","box":"read-cells","set":{"layer":"fuel"},"to":{"out":["dry"]}}
        {"name":"dry","box":"if","set":{"is":"more","than":0},"to":{"yes":["near"]}}
        {"name":"near","box":"cells-around","set":{"layer":"fire"},"to":{"out":["any"]}}
        {"name":"any","box":"if","set":{"is":"more","than":0},"to":{"yes":["catches"]}}
        {"name":"catches","box":"chance","set":{"of":0.35},"to":{"yes":["light"]}}
        {"name":"light","box":"write-cells","set":{"layer":"fire","value":1}}
        """;

    private static bool IsAsked => Measured.IsAsked;

    [Fact]
    public void TheGameOfLife()
    {
        if (!IsAsked)
        {
            return;
        }

        output.WriteLine("| cells | loop in C#, 1 core | careful loop, 1 core | script, 1 core | script, all cores | flow, 1 core | flow, all cores |");
        foreach (var (size, ticks) in new[] { (128, 200), (512, 30), (1024, 10), (4096, 2) })
        {
            var script = CellTests.Life.Replace("SIZE", $"{size}", StringComparison.Ordinal);
            var flow = LifeFlow.Replace("SIZE", $"{size}", StringComparison.Ordinal);
            output.WriteLine($"| {size}² | {Show(Loop(Life, size, ticks))} | {Show(Loop(CarefulLife, size, ticks))} | {Show(Run(script, 1))} | {Show(Run(script, 0))} | {Show(Run(flow, 1))} | {Show(Run(flow, 0))} |");

            double Run(string text, int cores)
            {
                using var host = Begin(text, cores);
                Assert.Null(host.Step(Math.Max(ticks / 2, 3)).Problem);
                return Enumerable.Range(0, 3).Max(_ => Measure(host, ticks, size * size));
            }
        }
    }

    [Fact]
    public void AFire()
    {
        if (!IsAsked)
        {
            return;
        }

        // The whole fire, from the spark on. The first one is not counted, because .NET is still improving the code.
        output.WriteLine("| | cells per second | burning at the end |");
        Loop();
        var (loop, burning) = Loop();
        output.WriteLine($"| loop in C#, 1 core | {Show(loop)} | {burning} |");
        foreach (var (name, text, cores) in new[] { ("script, 1 core", Fire, 1), ("script, all cores", Fire, 0), ("flow, 1 core", FireFlow, 1), ("flow, all cores", FireFlow, 0) })
        {
            var best = 0.0;
            for (var i = 0; i < 2; i++)
            {
                using var host = Begin(text, cores);
                host.Step();
                best = Math.Max(best, Measure(host, FireTicks, East * Up * East));
                burning = host.Player.ReadGrid(host.Level, text == Fire ? "Fire" : "fire").Count(cell => cell > 0);
            }

            output.WriteLine($"| {name} | {Show(best)} | {burning} |");
        }

        static (double Speed, int Burning) Loop()
        {
            var (fire, fuel) = (new byte[East * Up * East], Enumerable.Repeat((byte)1, East * Up * East).ToArray());
            fire[(16 * East + 64) * East + 64] = 1;
            var (nextFire, nextFuel) = (new byte[fire.Length], new byte[fire.Length]);
            var clock = Stopwatch.StartNew();
            for (var tick = 0; tick < FireTicks; tick++)
            {
                Burn(fire, fuel, nextFire, nextFuel, (ulong)tick);
                (fire, fuel, nextFire, nextFuel) = (nextFire, nextFuel, fire, fuel);
            }

            return ((double)fire.Length * FireTicks / clock.Elapsed.TotalSeconds, fire.Count(cell => cell == 1));
        }
    }

    /// <summary>One million cells whose values are shared, with one script and with five that change the same two.</summary>
    [Fact]
    public void SharedValues()
    {
        if (!IsAsked)
        {
            return;
        }

        const string head = """
            {"fluint_script":1,"beat":0.1,"grid":{"name":"ground","size":[1000,1,1000],"cell":1}}
            {"variable":"Height","type":"number","per":"cell","of":"level"}
            {"variable":"Water","type":"number","per":"cell","of":"level"}
            {"name":"beat","box":"every-cell","then":"do"}

            """;
        string[] scripts =
        [
            """{"name":"do","box":"increase:Water","set":{"by":0.01}}""",
            """
            {"name":"do","box":"set:Water","from":{"to":"less"}}
            {"name":"less","box":"times","from":{"a":"water"},"set":{"b":0.99}}
            {"name":"water","box":"get:Water"}
            """,
            """
            {"name":"do","box":"increase:Height","from":{"by":"bit"}}
            {"name":"bit","box":"random","set":{"from":-0.1,"to":0.1}}
            """,
            """
            {"name":"do","box":"increase:Height","from":{"by":"part"}}
            {"name":"part","box":"times","from":{"a":"off"},"set":{"b":0.25}}
            {"name":"off","box":"minus","from":{"a":"around","b":"height"}}
            {"name":"around","box":"cells-beside","set":{"of":"Height","what":"average"}}
            {"name":"height","box":"get:Height"}
            """,
            """
            {"name":"do","box":"if","from":{"is":"wet"},"then":{"yes":"carve"}}
            {"name":"wet","box":"more-than","from":{"a":"water"},"set":{"b":0.05}}
            {"name":"water","box":"get:Water"}
            {"name":"carve","box":"increase:Height","set":{"by":-0.001}}
            """
        ];

        output.WriteLine("| scripts | 1 core | all cores |");
        for (var i = 0; i < scripts.Length; i++)
        {
            Line($"only number {i + 1}", scripts[i]);
        }

        Line("all five", scripts);

        void Line(string name, params string[] which)
        {
            output.WriteLine($"| {name} | {Beat(which, 1)} | {Beat(which, 0)} |");
        }

        static string Beat(string[] which, int cores)
        {
            const int beats = 20;
            ScriptHost.Cores = cores;
            using var host = new ScriptHost();
            ScriptHost.Cores = 0;
            host.Do("""{"op":"create_box","name":"one","min":[0,50,0],"max":[1,51,1]}""");
            for (var i = 0; i < which.Length; i++)
            {
                host.Write($"scripts/s{i}.script", head + which[i]);
                host.Do($$"""{"op":"add_script","script":"s{{i}}","objects":["one"]}""");
            }

            var clock = host.Packet.GetSingleton<Layer.Machines.ILevelRunner>();
            clock.RunTo(host.Level, 2.05);
            var best = double.MaxValue;
            for (var round = 1; round <= 3; round++)
            {
                var watch = Stopwatch.StartNew();
                clock.RunTo(host.Level, 2.05 + round * beats * 0.1);
                best = Math.Min(best, watch.Elapsed.TotalMilliseconds / beats);
            }

            return $"{best.ToString("0.0", CultureInfo.InvariantCulture)} ms a beat";
        }
    }

    private static ScriptHost Begin(string text, int cores)
    {
        var host = new ScriptHost();
        if (text.Contains("fluint_script", StringComparison.Ordinal))
        {
            host.Start(text, cores: cores);
            return host;
        }

        var start = new RunStart { Path = "flows/a.flow", Speed = 0, Ticks = 0, Seed = 1, Cores = cores, Flow = host.Packet.GetSingleton<IFlowFormat>().Read("flows/a.flow", Encoding.UTF8.GetBytes(text)) };
        host.Packet.GetSingleton<IFlowRunner>().Start(host.Session, start);
        return host;
    }

    private static double Measure(ScriptHost host, int ticks, int cells)
    {
        var clock = Stopwatch.StartNew();
        Assert.Null(host.Step(ticks).Problem);
        return (double)cells * ticks / clock.Elapsed.TotalSeconds;
    }

    private static string Show(double cellsPerSecond)
    {
        return $"{(cellsPerSecond / 1e6).ToString(cellsPerSecond < 1e7 ? "0.0" : "0", CultureInfo.InvariantCulture)} M/s";
    }

    private static double Loop(Action<byte[], byte[], int> life, int size, int ticks)
    {
        var random = new Random(1);
        var cells = Enumerable.Range(0, size * size).Select(_ => random.NextDouble() < 0.3 ? (byte)1 : (byte)0).ToArray();
        var next = new byte[cells.Length];
        return Enumerable.Range(0, 3).Max(_ =>
        {
            var clock = Stopwatch.StartNew();
            for (var tick = 0; tick < ticks; tick++)
            {
                life(cells, next, size);
                (cells, next) = (next, cells);
            }

            return (double)size * size * ticks / clock.Elapsed.TotalSeconds;
        });
    }

    private static void Burn(byte[] fire, byte[] fuel, byte[] nextFire, byte[] nextFuel, ulong seed)
    {
        fire.CopyTo(nextFire, 0);
        fuel.CopyTo(nextFuel, 0);
        for (var y = 0; y < Up; y++)
        {
            for (var z = 0; z < East; z++)
            {
                for (var x = 0; x < East; x++)
                {
                    var cell = (y * East + z) * East + x;
                    if (fire[cell] == 1)
                    {
                        if (SeededDice.ToFraction(SeededDice.Mix(SeededDice.Mix(seed, 1), (ulong)cell)) < 0.12)
                        {
                            (nextFire[cell], nextFuel[cell]) = (0, 0);
                        }
                    }
                    else if (fuel[cell] == 1 && IsNear(x, y, z) && SeededDice.ToFraction(SeededDice.Mix(SeededDice.Mix(seed, 2), (ulong)cell)) < 0.35)
                    {
                        nextFire[cell] = 1;
                    }
                }
            }
        }

        bool IsNear(int x, int y, int z)
        {
            for (var up = Math.Max(0, y - 1); up <= Math.Min(Up - 1, y + 1); up++)
            {
                for (var south = Math.Max(0, z - 1); south <= Math.Min(East - 1, z + 1); south++)
                {
                    for (var east = Math.Max(0, x - 1); east <= Math.Min(East - 1, x + 1); east++)
                    {
                        if (fire[(up * East + south) * East + east] == 1)
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }
    }

    /// <summary>With some thought: every row is added up once, and nothing is asked twice.</summary>
    internal static void CarefulLife(byte[] cells, byte[] next, int size)
    {
        var columns = new byte[size + 2];
        for (var z = 0; z < size; z++)
        {
            var above = cells.AsSpan((z + size - 1) % size * size, size);
            var here = cells.AsSpan(z * size, size);
            var below = cells.AsSpan((z + 1) % size * size, size);
            for (var x = 0; x < size; x++)
            {
                columns[x + 1] = (byte)(above[x] + here[x] + below[x]);
            }

            (columns[0], columns[size + 1]) = (columns[size], columns[1]);
            var row = next.AsSpan(z * size, size);
            for (var x = 0; x < size; x++)
            {
                var count = columns[x] + columns[x + 1] + columns[x + 2] - here[x];
                row[x] = (count | here[x]) == 3 ? (byte)1 : (byte)0;
            }
        }
    }

    /// <summary>What a programmer writes first.</summary>
    internal static void Life(byte[] cells, byte[] next, int size)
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
}
