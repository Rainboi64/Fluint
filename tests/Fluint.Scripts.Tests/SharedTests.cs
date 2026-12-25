//
// SharedTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;
using Xunit;

namespace Fluint.Scripts.Tests;

/// <summary>Values that scripts share by their names in a level.</summary>
public sealed class SharedTests : IDisposable
{
    private const string Grid = """{"fluint_script":1,"beat":0.1,"grid":{"name":"ground","size":[100,1,90],"at":[-50,0,-45],"cell":1}}""";

    // Every cell gets a bit more on each beat.
    private const string Rain = Grid + """

        {"variable":"Water","type":"number","per":"cell","of":"level"}
        {"variable":"Fallen","type":"whole","of":"level"}
        {"name":"beat","box":"every-cell","then":"more"}
        {"name":"more","box":"increase:Water","set":{"by":2}}
        {"name":"clock","box":"beat","then":"count"}
        {"name":"count","box":"increase:Fallen"}
        """;

    private const string Dry = Grid + """

        {"variable":"Water","type":"number","per":"cell","of":"level"}
        {"name":"beat","box":"every-cell","then":"less"}
        {"name":"less","box":"set:Water","from":{"to":"half"}}
        {"name":"half","box":"times","from":{"a":"water"},"set":{"b":0.5}}
        {"name":"water","box":"get:Water"}
        """;

    private readonly ScriptHost _host = new();

    private LevelDocument Level => _host.Level;

    private ILevelRunner Clock => _host.Packet.GetSingleton<ILevelRunner>();

    private ILevelScripts Scripts => _host.Packet.GetSingleton<ILevelScripts>();

    public void Dispose()
    {
        _host.Dispose();
    }

    private void Put(string name, params string[] scripts)
    {
        _host.Do($$"""{"op":"create_box","name":"{{name}}","min":[0,50,0],"max":[1,51,1]}""");
        for (var i = 0; i < scripts.Length; i++)
        {
            _host.Write($"scripts/{name}{i}.script", scripts[i]);
            _host.Do($$"""{"op":"add_script","script":"{{name}}{{i}}","objects":["{{name}}"]}""");
        }
    }

    private float[] Cells(string value)
    {
        return Assert.IsType<float[]>(Level.Values.FieldOf(value)!.Cells);
    }

    private static void All(double expected, float[] cells)
    {
        Assert.Equal((expected, expected), (Math.Round(cells.Min(), 4), Math.Round(cells.Max(), 4)));
    }

    private SharedValueReport Report(string value)
    {
        return Assert.Single(Scripts.ValuesOf(Level), report => report.Value.Name == value);
    }

    private string Fail(string json)
    {
        var result = _host.Editor.ExecuteJson(_host.Session, json);
        Assert.False(result.Ok);
        return result.Error!.Code;
    }

    [Fact]
    public void Scripts_MeetInAValue_AndNothingOfItIsInTheLevel()
    {
        Put("sky", Rain);
        Put("sun", Dry);
        var before = _host.State();
        Assert.Null(Level.Values.FieldOf("Water"));

        Clock.RunTo(Level, 0.15);
        All(2, Cells("Water")); // Half of nothing is set, and two are added on top.
        Clock.RunTo(Level, 0.25);
        All(3, Cells("Water"));
        Clock.RunTo(Level, 0.35);
        All(3.5f, Cells("Water"));
        Assert.Equal("3", Level.Values.ValueOf("Fallen"));
        Assert.Equal(before, _host.State());

        Clock.Stop(Level);
        Assert.Null(Level.Values.FieldOf("Water"));
        Assert.Null(Level.Values.ValueOf("Fallen"));
    }

    [Theory]
    [InlineData(0, 1, 9)] // The last one that sets counts, and what is added comes on top wherever it stands.
    [InlineData(1, 0, 8)]
    public void OfSeveralThatSet_TheLastCounts(int first, int second, double expected)
    {
        string[] sets = [Setter(3), Setter(4)];
        Put("one", sets[first], Grid + """

            {"variable":"A","type":"number","per":"cell","of":"level"}
            {"variable":"B","type":"number","of":"level"}
            {"name":"beat","box":"every-cell","then":"a"}
            {"name":"a","box":"increase:A","set":{"by":5}}
            {"name":"beat 2","box":"beat","then":"b"}
            {"name":"b","box":"increase:B","set":{"by":5}}
            """, sets[second]);
        Clock.RunTo(Level, 0.15);
        All(expected, Cells("A"));
        Assert.Equal($"{expected}", Level.Values.ValueOf("B"));

        static string Setter(int to)
        {
            return Grid + $$"""

                {"variable":"A","type":"number","per":"cell","of":"level"}
                {"variable":"B","type":"number","of":"level"}
                {"name":"beat","box":"every-cell","then":"a"}
                {"name":"a","box":"set:A","set":{"to":{{to}} } }
                {"name":"beat 2","box":"beat","then":"b"}
                {"name":"b","box":"set:B","set":{"to":{{to}} } }
                """;
        }
    }

    // Everything at once: own cells, other cells, one value, and chance.
    private const string Wild = Grid + """

        {"variable":"Height","type":"number","per":"cell","of":"level","default":1,"min":-3,"max":6}
        {"variable":"Wet","type":"truth","per":"cell","of":"level"}
        {"variable":"Steps","type":"whole","per":"cell","of":"level"}
        {"variable":"Sum","type":"number","of":"level"}
        {"name":"beat","box":"every-cell","then":"lucky"}
        {"name":"lucky","box":"if","from":{"is":"chance"},"then":{"yes":"up","no":"count"}}
        {"name":"chance","box":"chance","set":{"of":0.3}}
        {"name":"amount","box":"random","set":{"from":-0.7,"to":0.9}}
        {"name":"up","box":"increase:Height","from":{"by":"amount"},"then":"wet"}
        {"name":"wet","box":"set:Wet","from":{"to":"high"},"then":"beside"}
        {"name":"height","box":"get:Height"}
        {"name":"high","box":"more-than","from":{"a":"height"},"set":{"b":1.2}}
        {"name":"east","box":"cell-beside","from":{"cell":"beat"},"set":{"east":1,"south":2}}
        {"name":"beside","box":"set:Height","from":{"cell":"east","to":"amount"}}
        {"name":"count","box":"increase:Steps","from":{"cell":"east"},"then":"sum"}
        {"name":"sum","box":"increase:Sum","from":{"by":"amount"}}
        """;

    [Fact]
    public void TheSame_OnEveryNumberOfCores()
    {
        var results = new List<string>();
        foreach (var cores in new[] { 1, 2, 7 })
        {
            ScriptHost.Cores = cores;
            using var host = new ScriptHost();
            ScriptHost.Cores = 0;
            host.Do("""{"op":"create_box","name":"one","min":[0,50,0],"max":[1,51,1]}""");
            host.Write("scripts/wild.script", Wild);
            host.Write("scripts/dry.script", Dry.Replace("Water", "Height", StringComparison.Ordinal));
            foreach (var script in new[] { "wild", "dry", "wild" })
            {
                host.Do($$"""{"op":"add_script","script":"{{script}}","objects":["one"]}""");
            }

            host.Packet.GetSingleton<ILevelRunner>().RunTo(host.Level, 1.05);
            var values = host.Level.Values;
            results.Add(string.Join(' ', new[] { "Height", "Wet", "Steps" }.Select(name => Hash(values.FieldOf(name)!.Cells)).Append(values.ValueOf("Sum")!)));
        }

        Assert.Equal(results[0], results[1]);
        Assert.Equal(results[0], results[2]);

        static string Hash(Array cells)
        {
            var bytes = new byte[Buffer.ByteLength(cells)];
            Buffer.BlockCopy(cells, 0, bytes, 0, bytes.Length);
            Assert.True(bytes.Distinct().Count() > 1);
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))[..16];
        }
    }

    [Fact]
    public void TwoTypesByOneName_NameBothScripts()
    {
        Put("sky", Rain);
        Put("pond", Grid + """

            {"variable":"Water","type":"truth","per":"cell","of":"level"}
            {"name":"beat","box":"every-cell","then":"wet"}
            {"name":"wet","box":"set:Water","set":{"to":true}}
            """);
        var error = Assert.Throws<LevelEditException>(() => Clock.RunTo(Level, 0.1));
        Assert.Contains("\"Water\" is a number in every cell in scripts/sky0.script on sky, and a truth in every cell in scripts/pond0.script on pond", error.Message);
        Assert.Contains("scripts/pond0.script on pond", Assert.Single(Report("Water").Problems).Message);
    }

    [Fact]
    public void WhoDoesWhat_IsKnown_AtRestAndWhilePlaying()
    {
        Put("sky", Rain, Dry);
        foreach (var plays in new[] { false, true })
        {
            if (plays)
            {
                Clock.RunTo(Level, 0.15);
            }

            var water = Report("Water");
            Assert.False(water.IsInLevel);
            Assert.Equal([("scripts/sky0.script", "sky", false, false, true), ("scripts/sky1.script", "sky", true, true, false)], water.Users.Select(user => (user.Script, user.Name, user.Reads, user.Sets, user.Adds)));
            Assert.Equal(plays ? 9000 : 0, water.Cells);
            Assert.Equal(plays ? "1" : "0", Report("Fallen").Now);
            Assert.Equal((100, 90), Assert.Single(Scripts.GridsOf(Level)) is var grid ? (grid.East, grid.South) : default);
        }
    }

    [Fact]
    public void WhatTheLevelHas_IsUsed()
    {
        _host.Do("""{"op":"set_grid","grid":"ground","size":[10,1,10],"cell":2}""");
        _host.Do("""{"op":"set_value","value":"Water","grid":"ground","default":7,"max":8}""");
        Put("sky", Rain);
        Clock.RunTo(Level, 0.15);
        Assert.Equal(100, Cells("Water").Length);
        All(8, Cells("Water"));
        Assert.True(Report("Water").IsInLevel);
        Clock.Stop(Level);
        All(7, Cells("Water"));
    }

    [Fact]
    public void AnotherGrid_ReadsWhereTheMiddleOfItsCellsIs()
    {
        _host.Do("""{"op":"set_grid","grid":"ground","size":[4,1,4],"cell":1}""");
        _host.Do("""{"op":"set_value","value":"Water","grid":"ground","default":3}""");
        _host.Do("""{"op":"set_value","value":"Seen","grid":""}""");
        Put("sky", """
            {"fluint_script":1,"beat":0.1,"grid":{"name":"coarse","size":[4,2,4],"at":[-2,0,0],"cell":2}}
            {"variable":"Water","type":"number","per":"cell","of":"level"}
            {"variable":"Copy","type":"number","per":"cell","of":"level"}
            {"name":"beat","box":"every-cell","then":"copy"}
            {"name":"copy","box":"set:Copy","from":{"to":"water"}}
            {"name":"water","box":"get:Water"}
            """, """
            {"fluint_script":1,"beat":0.1,"grid":{"name":"ground"}}
            {"variable":"Water","type":"number","per":"cell","of":"level"}
            {"name":"beat","box":"start","then":"set"}
            {"name":"set","box":"set:Water","from":{"cell":"cell"},"set":{"to":9}}
            {"name":"cell","box":"cell-at","set":{"at":[1.5,0.5,1.5]}}
            """);
        Clock.RunTo(Level, 0.15);

        // Cells of 2 m from -2 on: the first is outside, and the middle of the second one is at 1, 1.
        var copy = Cells("Copy");
        Assert.Equal([3, 9, 3, 3], copy[..4]);
        Assert.Equal([3, 9, 3, 3], copy[16..20]); // A flat grid is the same at all heights.
        _host.Write("scripts/sky0.script", """
            {"fluint_script":1,"beat":0.1,"grid":{"name":"coarse","size":[4,2,4],"at":[-2,0,0],"cell":2}}
            {"variable":"Water","type":"number","per":"cell","of":"level"}
            {"name":"beat","box":"every-cell","then":"copy"}
            {"name":"copy","box":"set:Water","set":{"to":1}}
            """);
        Clock.Stop(Level);
        Assert.Contains("can read it, but not change it", Assert.Throws<LevelEditException>(() => Clock.RunTo(Level, 0.15)).Message);
    }

    [Fact]
    public void Near_RunsOnlyWhereSomethingIs()
    {
        Put("sky", """
            {"fluint_script":1,"beat":0.1,"grid":{"name":"ground","size":[200,1,150],"cell":1,"edge":"wrap"}}
            {"variable":"Water","type":"number","per":"cell","of":"level"}
            {"variable":"Seen","type":"whole","per":"cell","of":"level"}
            {"name":"start","box":"start","then":"a"}
            {"name":"a","box":"set:Water","from":{"cell":"in the middle"},"set":{"to":1},"then":"b"}
            {"name":"b","box":"set:Water","from":{"cell":"corner"},"set":{"to":1}}
            {"name":"in the middle","box":"cell-at","set":{"at":[90.5,0.5,41.5]}}
            {"name":"corner","box":"cell-at","set":{"at":[0.5,0.5,0.5]}}
            {"name":"beat","box":"every-cell","set":{"near":"Water"},"then":"seen"}
            {"name":"seen","box":"increase:Seen"}
            """);
        Clock.RunTo(Level, 0.15);
        var info = Level.Values.FieldOf("Seen")!.Info;
        var seen = Assert.IsType<int[]>(Level.Values.FieldOf("Seen")!.Cells);
        var expected = new HashSet<int>();
        for (var x = -1; x <= 1; x++)
        {
            for (var z = -1; z <= 1; z++)
            {
                expected.Add(info.IdOf(90 + x, 0, 41 + z));
                expected.Add(info.IdOf((200 + x) % 200, 0, (150 + z) % 150));
            }
        }

        Assert.Equal(expected.Order(), Enumerable.Range(0, seen.Length).Where(cell => seen[cell] != 0));
        Assert.All(expected, cell => Assert.Equal(1, seen[cell]));
    }

    private void Ground()
    {
        _host.Do("""{"op":"set_grid","grid":"ground","size":[100,1,90],"at":[-50,0,-45]}""");
        _host.Do("""{"op":"set_value","value":"Water","grid":"ground","default":1}""");
        _host.Do("""{"op":"create_surface","name":"lake","value":"Water","material":"water"}""");
    }

    [Fact]
    public void ByHand_LiesOnTop_AlsoWhilePlaying()
    {
        Ground();
        _host.Do("""{"op":"shape_surface","surface":"lake","how":"raise","points":[[0.5,0,0.5]],"size":6,"strength":4}""");
        var middle = Level.Values.FieldOf("Water")!.CellAt(new Vector3(0.5f, 0, 0.5f));
        Assert.Equal(5, Cells("Water")[middle], 4);
        Assert.Equal(1, Cells("Water")[0]);
        Put("sky", Rain);
        Clock.RunTo(Level, 0.15);
        Assert.Equal(7, Cells("Water")[middle], 4);

        // The level goes on with it, and it stays after the end.
        _host.Do("""{"op":"shape_surface","surface":"lake","how":"lower","points":[[0.5,0,0.5]],"size":6,"strength":1}""");
        Clock.RunTo(Level, 0.25);
        Assert.Equal(8, Cells("Water")[middle], 4);
        Assert.Equal(5, Cells("Water")[0]);
        Clock.Stop(Level);
        Assert.Equal(4, Cells("Water")[middle], 4);
        _host.Editor.Undo(_host.Session);
        _host.Do("""{"op":"clear_shaping","surface":"lake"}""");
        All(1, Cells("Water"));
    }

    [Fact]
    public void Keeping_IsOneStep_AndLeavesWhatWasDoneByHandApart()
    {
        Ground();
        _host.Do("""{"op":"shape_surface","surface":"lake","how":"raise","points":[[0.5,0,0.5]],"size":6,"strength":4}""");
        Put("sky", Rain);
        Clock.RunTo(Level, 0.25);
        var now = Cells("Water").ToArray();
        Assert.True(_host.Editor.ExecuteJson(_host.Session, KeepRequest.For(Level, Scripts)) is { Ok: true });
        Assert.Null(Level.Motion.Message); // It could go on.
        Clock.RunTo(Level, 0.26);
        Clock.Stop(Level);
        Assert.Equal(now, Cells("Water"));
        Assert.Equal("2", Level.Values.ValueOf("Fallen"));
        _host.Do("""{"op":"clear_shaping","surface":"lake"}""");
        All(5, Cells("Water"));
        _host.Editor.Undo(_host.Session);
        _host.Editor.Undo(_host.Session);
        Assert.Null(Level.Values.ValueOf("Fallen"));
        Assert.Equal(1, Cells("Water")[0]);
    }

    [Fact]
    public void AnotherGrid_KeepsWhatIsInTheCellsInItsPlace()
    {
        Ground();
        _host.Do("""{"op":"shape_surface","surface":"lake","how":"raise","points":[[20.5,0,20.5]],"size":10,"strength":4}""");
        _host.Do("""{"op":"set_grid","grid":"ground","size":[200,1,200],"at":[-100,0,-100]}""");
        Assert.Equal(5, Level.Values.At("Water", new Vector3(20.5f, 0, 20.5f))!.Value, 4);
        Assert.Equal(1, Level.Values.At("Water", new Vector3(-20.5f, 0, 20.5f))!.Value, 4);
        Assert.Equal("in_use", Fail("""{"op":"remove_value","value":"Water"}"""));
        Assert.Equal("in_use", Fail("""{"op":"remove_grid","grid":"ground"}"""));
        Assert.Equal("invalid_grid", Fail("""{"op":"set_grid","grid":"ground","size":[20,2,20]}"""));
        _host.Do("""{"op":"delete","objects":["lake"]}""");
        _host.Do("""{"op":"remove_value","value":"Water"}""");
        _host.Do("""{"op":"remove_grid","grid":"ground"}""");
        Assert.Empty(Level.Everything());
    }

    [Fact]
    public void AScriptThatIsChangedWhilePlaying_FindsTheValuesAsTheyAre()
    {
        Put("sky", Rain);
        Clock.RunTo(Level, 0.15);
        _host.Write("scripts/sky0.script", Rain.Replace("\"by\":2", "\"by\":10", StringComparison.Ordinal));
        Clock.RunTo(Level, 0.25);
        All(12, Cells("Water"));
        Assert.Equal("2", Level.Values.ValueOf("Fallen"));
    }

    [Theory]
    [InlineData("""{"variable":"A","type":"number","of":"level","setting":true}""", "cannot be a setting")]
    [InlineData("""{"variable":"A","type":"number","of":"level","per":"run"}""", "every run")]
    [InlineData("""{"variable":"A","type":"number","of":"level","per":"cell"}""", "has no name")]
    [InlineData("""{"variable":"A","type":"number","of":"level"}""", "add_script")]
    public void WhatCannotBe_SaysWhy(string variable, string message)
    {
        var text = $$"""
            {"fluint_script":1,"grid":{"size":[4,1,4]} }
            {{variable}}
            {"name":"start","box":"start","then":"a"}
            {"name":"a","box":"set:A","set":{"to":1} }
            """;
        Assert.Contains(message, _host.Problems(text) + string.Join(' ', Problem(text)));

        string Problem(string script)
        {
            try
            {
                return _host.Start(script).Problem?.ToString() ?? "";
            }
            catch (LevelEditException exception)
            {
                return $"{exception.Message} {exception.Hint}";
            }
        }
    }
}
