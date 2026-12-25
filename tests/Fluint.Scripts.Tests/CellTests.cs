//
// CellTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Playing;
using Xunit;

namespace Fluint.Scripts.Tests;

/// <summary>Fire and life: every cell sees what was before, and all change together.</summary>
public class CellTests
{
    internal const string Life = """
        {"fluint_script":1,"beat":1,"grid":{"size":[SIZE,1,SIZE],"cell":1,"edge":"wrap"}}
        {"variable":"Alive","type":"truth","per":"cell"}
        {"name":"at first","box":"every-cell-at-start","then":"begin"}
        {"name":"begin","box":"set:Alive","from":{"to":"dice"}}
        {"name":"dice","box":"chance","set":{"of":0.3}}
        {"name":"beat","box":"every-cell","set":{"every":1},"then":"next"}
        {"name":"alive","box":"get:Alive"}
        {"name":"count","box":"count-cells-beside","set":{"has":"Alive"}}
        {"name":"three","box":"equal","from":{"a":"count"},"set":{"b":3}}
        {"name":"two","box":"equal","from":{"a":"count"},"set":{"b":2}}
        {"name":"lives on","box":"all-of","from":{"a":"alive","b":"two"}}
        {"name":"will live","box":"any-of","from":{"a":"three","b":"lives on"}}
        {"name":"next","box":"set:Alive","from":{"to":"will live"}}
        """;

    private static double[] Read(ScriptHost host, string variable)
    {
        return host.Player.ReadGrid(host.Level, variable);
    }

    [Theory]
    [InlineData(33)]
    [InlineData(150)]
    public void LifeIsTheSameAsALoop(int size)
    {
        using var host = new ScriptHost();
        host.Start(Life.Replace("SIZE", $"{size}"));
        host.Step();
        var cells = Read(host, "Alive").Select(cell => (byte)cell).ToArray();
        Assert.InRange(cells.Count(cell => cell == 1), size * size / 5, size * size / 2);
        for (var i = 0; i < 20; i++)
        {
            var next = new byte[cells.Length];
            SpeedTests.Life(cells, next, size);
            var careful = new byte[cells.Length];
            SpeedTests.CarefulLife(cells, careful, size);
            Assert.Equal(next, careful);
            cells = next;
            host.Step();
            Assert.Equal(cells, Read(host, "Alive").Select(cell => (byte)cell));
        }
    }

    [Fact]
    public void TheGunOfTheSampleShoots()
    {
        using var host = new ScriptHost();
        host.Start(ScriptHost.Sample("life"));
        host.Step();
        Assert.Equal("36", host.Value("Alive"));
        host.Step(30);
        Assert.Equal("41", host.Value("Alive"));

        // What is shown is what lives, a beat behind, because it looks at what was before. Cells beside each other are one block.
        var status = host.Step(30);
        Assert.Equal("46", host.Value("Alive"));
        Assert.InRange(status.Made, 15, 35);
        host.Player.Stop(host.Level);
        Assert.InRange(host.Level.Objects().Where(one => host.Level.KindOf(one) == LevelObjectKind.Solid).Sum(one => host.Level.BoundsOf(one) is { } bounds ? Math.Round(bounds.Size.X) * Math.Round(bounds.Size.Z) : 0), 41, 60);
        Assert.True(host.Editor.Undo(host.Session).Ok);
        Assert.Empty(host.Level.Objects());
    }

    [Fact]
    public void TheFireOfTheSampleBurnsWhatIsThere_TheSameOnAnyNumberOfCores()
    {
        var results = new HashSet<(string?, string, string, string)>();
        foreach (var cores in new[] { 1, 2, 3, Environment.ProcessorCount })
        {
            using var host = new ScriptHost();
            host.Do("""{"op":"create_box","min":[-5,0,-5],"max":[5,3,5]}""");
            host.Start(ScriptHost.Sample("fire"), 7, cores);
            host.Step();
            Assert.Equal(("2400", "1"), (host.Value("Fuel"), host.Value("Fire")));
            var status = host.Step(12);
            Assert.True(int.Parse(host.Value("Fire")) > 20);
            Assert.True(int.Parse(host.Value("Fuel")) < 2400);
            Assert.True(status.Made > 5);
            results.Add((status.Fingerprint, host.Value("Fire"), host.Value("Fuel"), host.State()));
        }

        Assert.Single(results);
    }

    [Fact]
    public void ASettingFromOutsideCounts()
    {
        using var host = new ScriptHost();
        host.Do("""{"op":"create_box","min":[-5,0,-5],"max":[5,3,5]}""");
        host.Start(ScriptHost.Sample("fire"), settings: """{"Catch":0}""");
        host.Step(5);
        Assert.InRange(int.Parse(host.Value("Fire")), 0, 1);
        Assert.Equal("0", host.Value("Catch"));
        host.Player.Stop(host.Level, false);
        Assert.Contains("from 0 to 1", Assert.Throws<Fluint.Layer.Levels.LevelEditException>(() => host.Start(ScriptHost.Sample("fire"), settings: """{"Catch":3}""")).Hint);
        Assert.Contains("Catch, Spark", Assert.Throws<Fluint.Layer.Levels.LevelEditException>(() => host.Start(ScriptHost.Sample("fire"), settings: """{"Cat":3}""")).Hint);
    }

    // Every cell adds to its neighbour, to all of the script and sets a cell that many want.
    private const string Others = """
        {"fluint_script":1,"beat":1,"grid":{"size":[100,1,100],"cell":1,"edge":"wrap"}}
        {"variable":"All","type":"number"}
        {"variable":"Heat","type":"number","per":"cell","default":1}
        {"variable":"Mark","type":"whole","per":"cell"}
        {"name":"beat","box":"every-cell","then":"warm"}
        {"name":"east","box":"cell-beside","set":{"east":1}}
        {"name":"some","box":"random"}
        {"name":"warm","box":"increase:Heat","from":{"by":"some","cell":"east"},"then":"all"}
        {"name":"all","box":"increase:All","from":{"by":"some"},"then":"mark"}
        {"name":"numbers","box":"numbers-of-cell"}
        {"name":"first","box":"cell-at","set":{"at":[0.5,0.5,0.5]}}
        {"name":"mark","box":"set:Mark","from":{"to":"numbers.east","cell":"first"},"then":"own"}
        {"name":"own","box":"increase:Mark","set":{"by":2}}
        """;

    [Fact]
    public void CellsChangeOthersAndAddUp_TheSameOnAnyNumberOfCores()
    {
        var results = new HashSet<(string?, string)>();
        foreach (var cores in new[] { 1, 2, Environment.ProcessorCount, 1 })
        {
            using var host = new ScriptHost();
            host.Start(Others, 3, cores);
            var status = host.Step(4);
            Assert.Null(status.Problem);
            var all = double.Parse(host.Value("All"), System.Globalization.CultureInfo.InvariantCulture);
            Assert.InRange(all, 19000, 21000);
            Assert.Equal(10000 + all, Read(host, "Heat").Sum(), 0.5);
            Assert.All(Read(host, "Mark").Skip(1), mark => Assert.Equal(8, mark));
            Assert.InRange(Read(host, "Mark")[0], 0, 99);
            results.Add((status.Fingerprint, host.Value("All")));
        }

        Assert.Single(results);
    }

    [Fact]
    public void AnotherSeedIsAnotherRun()
    {
        string? With(long seed)
        {
            using var host = new ScriptHost();
            host.Start(Others, seed);
            return host.Step(2).Fingerprint;
        }

        Assert.NotEqual(With(1), With(2));
        Assert.Equal(With(1), With(1));
    }

    [Fact]
    public void ShownCellsOfAnotherHeightStandOnTheFloor_AndStillBecomeLargerBlocks()
    {
        using var host = new ScriptHost();
        host.Start("""
            {"fluint_script":1,"grid":{"size":[4,1,3],"at":[0,2,0],"cell":0.7}}
            {"name":"all","box":"every-cell-at-start","then":"show"}
            {"name":"show","box":"show-cell","set":{"high":0.1,"class":"light"}}
            """);
        host.Step(2);
        host.Player.Stop(host.Level);
        var bounds = host.Level.BoundsOf(Assert.Single(host.Level.Objects(), entity => host.Level.KindOf(entity) == Fluint.Layer.Levels.LevelObjectKind.Solid))!.Value;
        Assert.Equal((2f, 2.1f), (bounds.Min.Y, bounds.Max.Y));
        Assert.Equal(2.8f, bounds.Size.X, 4);
        Assert.Equal(2.1f, bounds.Size.Z, 4);
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(0.9, 24)]
    public void ShownCellsThatAreFullAndTouch_BecomeLargerBlocks(double size, int blocks)
    {
        using var host = new ScriptHost();
        host.Start("""
            {"fluint_script":1,"grid":{"size":[4,2,3],"cell":0.5}}
            {"name":"all","box":"every-cell-at-start","then":"show"}
            {"name":"number","box":"numbers-of-cell"}
            {"name":"west","box":"less-than","from":{"a":"number.east"},"set":{"b":2}}
            {"name":"what","box":"choose","from":{"is":"west"},"set":{"yes":"brick","no":"wood"}}
            {"name":"show","box":"show-cell","from":{"material":"what"},"set":{"size":SIZE}}
            """.Replace("SIZE", size.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        host.Step(2);
        host.Player.Stop(host.Level);
        var solids = host.Level.Objects().Where(entity => host.Level.KindOf(entity) == Fluint.Layer.Levels.LevelObjectKind.Solid).ToList();
        Assert.Equal(blocks, solids.Count);
        Assert.Equal(24 * 0.125 * Math.Pow(size, 3), solids.Sum(entity => (double)Volume(host.Level.BoundsOf(entity)!.Value.Size)), 4);

        static float Volume(Fluint.Layer.Mathematics.Vector3 box)
        {
            return box.X * box.Y * box.Z;
        }
    }
}
