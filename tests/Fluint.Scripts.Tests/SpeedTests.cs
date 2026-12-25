//
// SpeedTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using System.Globalization;
using Fluint.Layer.Playing;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Scripts.Tests;

/// <summary>
///     Measures scripts against C#, and only when asked to, because a busy computer would make it fail:
///     <c>FLUINT_SPEED=1 fluint-queue --alone dotnet test tests/Fluint.Scripts.Tests -c Release --filter SpeedTests</c>.
/// </summary>
public class SpeedTests(ITestOutputHelper output)
{
    private const int East = 128;
    private const int Up = 32;
    private const int FireTicks = 40;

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

    private static bool IsAsked => Measured.IsAsked;

    [Fact]
    public void TheGameOfLife()
    {
        if (!IsAsked)
        {
            return;
        }

        output.WriteLine("| cells | loop in C#, 1 core | careful loop, 1 core | script, 1 core | script, all cores |");
        foreach (var (size, ticks) in new[] { (128, 200), (512, 30), (1024, 10), (4096, 2) })
        {
            var script = CellTests.Life.Replace("SIZE", $"{size}", StringComparison.Ordinal);
            output.WriteLine($"| {size}² | {Show(Loop(Life, size, ticks))} | {Show(Loop(CarefulLife, size, ticks))} | {Show(Run(script, 1))} | {Show(Run(script, 0))} |");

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
        foreach (var (name, cores) in new[] { ("script, 1 core", 1), ("script, all cores", 0) })
        {
            var best = 0.0;
            for (var i = 0; i < 2; i++)
            {
                using var host = Begin(Fire, cores);
                host.Step();
                best = Math.Max(best, Measure(host, FireTicks, East * Up * East));
                burning = host.Player.ReadGrid(host.Level, "Fire").Count(cell => cell > 0);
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

    private static ScriptHost Begin(string text, int cores)
    {
        var host = new ScriptHost();
        host.Start(text, cores: cores);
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
