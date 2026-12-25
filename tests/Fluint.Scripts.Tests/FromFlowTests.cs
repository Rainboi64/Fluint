//
// FromFlowTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Scripts.Tests;

/// <summary>Old flows that are turned into scripts.</summary>
public sealed partial class FromFlowTests(ITestOutputHelper output) : IDisposable
{
    private readonly ScriptHost _host = new();

    public void Dispose()
    {
        _host.Dispose();
    }

    private static string Flow(string name)
    {
        return File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "flows", $"{name}.flow"));
    }

    private OldFlowResult Convert(string name, string text)
    {
        _host.Write($"flows/{name}.flow", text);
        return _host.Packet.GetSingleton<IOldFlows>().Convert($"flows/{name}.flow", CommandCaller.Console);
    }

    [Theory]
    [InlineData("tree")]
    [InlineData("tree-first")]
    [InlineData("snowflake")]
    [InlineData("snowflake-first")]
    [InlineData("ivy")]
    [InlineData("stones")]
    [InlineData("fence")]
    [InlineData("life")]
    [InlineData("ants")]
    [InlineData("belt")]
    [InlineData("moss")]
    [InlineData("half-done")]
    public void AFlowBecomesAScriptThatCanRun(string name)
    {
        var result = Convert(name, Flow(name));
        output.WriteLine(Encoding.UTF8.GetString(_host.Project.Read(result.Script)));
        output.WriteLine(string.Join('\n', result.Problems));
        var problems = _host.Runner.Check(result.Script);
        Assert.True(problems.Count == 0 || name == "half-done", string.Join('\n', problems));
    }

    [Theory]
    [InlineData("tree", "point")]
    [InlineData("tree-first", "point")]
    [InlineData("snowflake", "point")]
    [InlineData("snowflake-first", "point")]
    [InlineData("ivy", "point")]
    [InlineData("stones", "area")]
    [InlineData("fence", "line")]
    [InlineData("fence", "area")]
    public void WhatGrowsHasTheSamePiecesWithTheSameNames(string name, string kind)
    {
        var from = kind == "point" ? GrownFrom.Point : kind == "line" ? OldFlowTests.Bent : OldFlowTests.Square;
        ISurface? wall = name == "ivy" ? new OldFlowTests.Corner() : null;
        var calm = ByChance().Replace(Flow(name), "\"$1_by_chance\":0").Replace("\"box\":\"scatter\",\"set\":{", "\"box\":\"scatter\",\"set\":{\"chance\":0,\"turn\":false,");
        var result = Convert(name, calm);
        var few = name.StartsWith("tree", StringComparison.Ordinal) ? "{\"levels\":3}" : name == "ivy" ? "{\"levels\":4}" : "{}";
        var settings = System.Text.Json.JsonDocument.Parse(few).RootElement.EnumerateObject().Aggregate(PropertyMap.Empty, (map, setting) => map.With(setting.Name, setting.Value.GetRawText()));
        var after = Grow(result.Script);
        var before = Before($"{name} {kind}").Select(Read).ToList();
        output.WriteLine($"{before.Count} and {after.Length} pieces");
        OldFlowTests.AssertSame(before, after);
        Assert.Equal(before.Select(piece => piece.Name.ToString()).Order(), after.Select(piece => piece.Name.ToString()).Order());

        System.Collections.Immutable.ImmutableArray<Piece> Grow(string path)
        {
            return _host.Packet.GetSingleton<IGrowthCalculator>().Grow(new GrowthStart(path, 1, settings, from) { On = wall }, null, CancellationToken.None).Pieces;
        }

        static Piece Read(string line)
        {
            var parts = line.Split('|');
            var n = parts[2].Split(' ').Select(one => float.Parse(one, CultureInfo.InvariantCulture)).ToArray();
            return new Piece(new PieceName(parts[0]), new Pose(new Vector3(n[3], n[4], n[5]), new Quaternion(n[6], n[7], n[8], n[9])), new Vector3(n[0], n[1], n[2]), "", parts[1]);
        }
    }

    /// <summary>What the old flow gave. It was written down before the old system was deleted.</summary>
    private static IReadOnlyList<string> Before(string name)
    {
        return File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "flows", "results", $"{name}.txt"));
    }

    /// <summary>What there is in the level after some seconds: every block with where it is and what it is.</summary>
    private List<string> Play(string text, double seconds, string? level, string? other = null)
    {
        using var host = new ScriptHost();
        if (level != null)
        {
            host.Do(level);
        }

        host.Write("flows/x.flow", text);
        if (other != null)
        {
            host.Write("flows/other.flow", other);
        }

        var result = host.Packet.GetSingleton<IOldFlows>().Convert("flows/x.flow", CommandCaller.Console);
        Assert.Empty(result.Problems.Where(problem => problem.Box != "random"));
        Assert.Empty(host.Runner.Check(result.Script));
        output.WriteLine(Encoding.UTF8.GetString(host.Project.Read(result.Script)));
        host.Runner.Start(host.Session, new RunStart { Path = result.Script, Speed = 0, Seed = 3, Until = seconds });

        var status = host.Wait();
        Assert.True(status.Problem == null, status.Problem?.ToString());
        output.WriteLine($"{status.Time} s, made {status.Made}, changed {status.Changed}, removed {status.Removed}");
        var registry = host.Level.Registry;
        return host.Level.Objects().Where(registry.Has<SolidShape>).Select(entity =>
        {
            var bounds = host.Level.BoundsOf(entity)!.Value;
            registry.TryGet<SolidShape>(entity, out var shape);
            var what = registry.TryGet<EntityClass>(entity, out var type) ? $" {type.ClassName} {string.Join(' ', type.Properties.Select(one => $"{one.Key}={one.Value}"))}" : "";
            return $"{Text(bounds.Min)} to {Text(bounds.Max)} {shape.Solid.Faces[0].Material}{what}".TrimEnd();
        }).Order(StringComparer.Ordinal).ToList();
    }

    private static string Text(Vector3 at)
    {
        return string.Join(' ', new[] { at.X, at.Y, at.Z }.Select(one => (Math.Round(one, 2) + 0.0).ToString("0.##", CultureInfo.InvariantCulture)));
    }

    private void AssertPlaysTheSame(string name, string text, double seconds, string? level, string? other = null)
    {
        var (before, after) = (Before(name), Play(text, seconds, level, other));
        output.WriteLine(string.Join('\n', before.Take(30)));
        output.WriteLine($"{before.Count} and {after.Count} objects");
        Assert.Equal(before, after);
    }

    [Theory]
    [InlineData("life", 0.0)]
    [InlineData("life", 3.0)]
    [InlineData("belt", 0.4)]
    [InlineData("belt", 2.0)]
    [InlineData("ants", 2.0)]
    [InlineData("ants", 10.0)]
    public void WhatPlaysDoesTheSame(string name, double seconds)
    {
        AssertPlaysTheSame(string.Create(CultureInfo.InvariantCulture, $"{name} {seconds} s"), Flow(name).Replace("\"spread\":0.04", "\"spread\":0"), seconds, name == "belt" ? """
            [{"op":"create_box","name":"chute","min":[3,0.5,2],"max":[3.6,1.5,2.6],"material":"metal"},{"op":"create_box","name":"gate","min":[-1,0,1],"max":[-0.7,2,4],"material":"green"}]
            """ : null);
    }

    private const string Blocks = """
        [{"op":"create_box","name":"lamp a","min":[0,0,0],"max":[1,1,1],"material":"red"},{"op":"create_box","name":"lamp b","min":[1.5,0,0],"max":[2.5,2,1],"material":"red"},
         {"op":"create_box","name":"chair","min":[3,0,0],"max":[4,1,1],"material":"wood"},{"op":"create_box","name":"far","min":[9,0,9],"max":[10,1,10],"material":"wood"}]
        """;

    public static TheoryData<string, double, string> Small()
    {
        return new TheoryData<string, double, string>
        {
            // Whatever says when: a clock, the start, a wait between, several in a row, and one after another box.
            { "names", 1, """
                {"name":"start","box":"start","to":{"out":["lamps.when"]}}
                {"name":"lamps","box":"find","set":{"name":"lamp*","material":"red"},"to":{"out":["blue"]}}
                {"name":"blue","box":"change","set":{"material":"blue","class":"light"}}
                """ },
            { "waits", 1.05, """
                {"name":"clock","box":"clock","set":{"seconds":0.5},"to":{"out":["later"]}}
                {"name":"later","box":"wait","set":{"seconds":0.2},"to":{"out":["all.when"]}}
                {"name":"all","box":"find","set":{"material":"wood"},"to":{"out":["up"]}}
                {"name":"up","box":"forward","set":{"distance":1,"up":2},"to":{"out":["move"]}}
                {"name":"move","box":"move"}
                """ },
            { "near", 1, """
                {"name":"start","box":"start","to":{"out":["all.when"]}}
                {"name":"all","box":"find","to":{"out":["look"]}}
                {"name":"look","box":"neighbours","set":{"distance":0.7,"material":"red"},"to":{"out":["number"],"near":["mark"]}}
                {"name":"number","box":"change","set":{"property":"crowd","class":"counted"}}
                {"name":"mark","box":"wait","set":{"seconds":0.1},"to":{"out":["green"]}}
                {"name":"green","box":"change","set":{"material":"green"}}
                """ },
            { "numbers", 1, """
                {"name":"start","box":"start","to":{"out":["all.when"]}}
                {"name":"all","box":"find","to":{"out":["look"]}}
                {"name":"look","box":"neighbours","set":{"distance":3},"to":{"out":["twice","less"]}}
                {"name":"twice","box":"calculate","set":{"do":"multiply","by":2},"to":{"out":["most"]}}
                {"name":"most","box":"calculate","set":{"do":"smaller","by":"$most"},"to":{"out":["much"]}}
                {"name":"much","box":"if","set":{"is":"at_least","than":2},"to":{"yes":["keep"],"no":["remove"]}}
                {"name":"keep","box":"change","set":{"property":"twice","class":"kept"}}
                {"name":"less","box":"compare","set":{"is":"less","than":2},"to":{"out":["say"]}}
                {"name":"say","box":"change","set":{"property":"few"}}
                {"name":"remove","box":"remove"}
                """ },
            { "properties", 0.45, """
                {"name":"start","box":"start","to":{"out":["all.when"]}}
                {"name":"all","box":"find","to":{"out":["make"]}}
                {"name":"make","box":"change","set":{"class":"thing","property":"age"}}
                {"name":"often","box":"clock","set":{"seconds":0.1},"to":{"out":["things.when"]}}
                {"name":"things","box":"find","set":{"class":"thing"},"to":{"out":["age"]}}
                {"name":"age","box":"property","set":{"name":"age"},"to":{"out":["older"]}}
                {"name":"older","box":"calculate","set":{"by":1},"to":{"out":["store"]}}
                {"name":"store","box":"change","set":{"property":"age"}}
                """ },
            { "a grid", 0.95, """
                {"name":"dots","box":"pattern","set":{"rows":"#.2/.3./1.#","east":1,"south":1},"to":{"out":["write"]}}
                {"name":"write","box":"write-cells","set":{"layer":"heat","own":true}}
                {"name":"clock","box":"clock","set":{"seconds":0.3},"to":{"out":["later"]}}
                {"name":"later","box":"wait","set":{"seconds":0.3},"to":{"out":["cells.when"]}}
                {"name":"cells","box":"cells","to":{"out":["sum","read"]}}
                {"name":"sum","box":"cells-around","set":{"layer":"heat","what":"average","which":"sides"},"to":{"out":["half"]}}
                {"name":"half","box":"calculate","set":{"do":"divide","by":2},"to":{"out":["write"]}}
                {"name":"read","box":"read-cells","set":{"layer":"heat"},"to":{"out":["warm"]}}
                {"name":"warm","box":"if","set":{"is":"more","than":0.2},"to":{"yes":["show"]}}
                {"name":"show","box":"cells-to-blocks","set":{"material":"orange","height":0.5}}
                """ },
            { "materials", 0.5, """
                {"name":"dots","box":"pattern","set":{"rows":"12/34"},"to":{"out":["show"]}}
                {"name":"show","box":"cells-to-blocks","set":{"material":"c{value}x","class":"cell"}}
                """ },
            { "a grid under blocks", 0.5, """
                {"name":"start","box":"start","to":{"out":["all.when"]}}
                {"name":"all","box":"find","to":{"out":["look"]}}
                {"name":"look","box":"read-cells","set":{"layer":"heat"},"to":{"out":["inside"],"outside":["outside"]}}
                {"name":"inside","box":"change","set":{"material":"inside"},"to":{}}
                {"name":"outside","box":"change","set":{"material":"outside"}}
                {"name":"where","box":"cell-at","to":{"out":["put"]}}
                {"name":"put","box":"place","set":{"height":0.2,"up":5,"width":0.3,"depth":0.6,"class":"mark"}}
                {"name":"again","box":"start","to":{"out":["lamps.when"]}}
                {"name":"lamps","box":"find","set":{"name":"lamp*"},"to":{"out":["where"]}}
                """ },
            { "cells after another box", 0.9, """
                {"name":"start","box":"start","to":{"out":["yes"]}}
                {"name":"yes","box":"compare","set":{"is":"at_least","than":0},"to":{"out":["later"]}}
                {"name":"later","box":"wait","set":{"seconds":0.25},"to":{"out":["cells.when"]}}
                {"name":"cells","box":"cells","to":{"out":["count"]}}
                {"name":"count","box":"cells-around","set":{"layer":"heat","which":"all"},"to":{"out":["none"]}}
                {"name":"none","box":"if","set":{"is":"equal","than":0},"to":{"yes":["wait"]}}
                {"name":"wait","box":"wait","set":{"seconds":0.25},"to":{"out":["put"]}}
                {"name":"put","box":"place","set":{"height":0.2,"width":0.3,"depth":0.6}}
                """ }
        };
    }

    [Theory]
    [MemberData(nameof(Small))]
    public void EveryBoxDoesTheSame(string name, double seconds, string boxes)
    {
        AssertPlaysTheSame(name, """
            {"fluint_flow":1,"beat":0.1,"settings":{"most":5},"grid":{"size":[5,1,5],"cell":1,"layers":{"heat":"number"}}}

            """ + boxes, seconds, name.StartsWith("a grid u", StringComparison.Ordinal) || !boxes.Contains("cells", StringComparison.Ordinal) ? Blocks : null);
    }

    [Fact]
    public void WhatIsDrawnAtTheStartIsNotLostToAClock()
    {
        var result = Convert("both", """
            {"fluint_flow":1,"grid":{"size":[3,1,3],"layers":{"on":"small"}}}
            {"name":"A dot","box":"pattern","set":{"rows":"#"},"to":{"out":["on"]}}
            {"name":"on","box":"write-cells"}
            {"name":"clock","box":"clock","set":{"seconds":5},"to":{"out":["cells.when"]}}
            {"name":"cells","box":"cells","to":{"out":["off"]}}
            {"name":"off","box":"write-cells","set":{"value":0}}
            """);
        _host.Runner.Start(_host.Session, new RunStart { Path = result.Script, Speed = 0, Ticks = 1 });
        _host.Wait();
        Assert.Equal(1, _host.Player.ReadGrid(_host.Level, "on").Sum());
    }

    private const string Tree = """
        [{"op":"grow","script":"tree","name":"oak","position":[1,0,2],"seed":3,"settings":{"height":8,"levels":2}},{"op":"grow","script":"tree","name":"elm","position":[9,0,2],"seed":4,"settings":{"levels":2}},
         {"op":"change_piece","object":"oak","pieces":["trunk/branch 2"],"material":"gold"},{"op":"change_piece","object":"elm","pieces":["trunk/branch 1"],"removed":true}]
        """;

    [Fact]
    public void LivingThingsOfOpenAndClosedLevelsGoOnWithTheScript_AndKeepWhatWasChangedByHand()
    {
        _host.Write("flows/tree.flow", ByChance().Replace(Flow("tree"), "\"$1_by_chance\":0"));
        var prefabs = _host.Packet.GetSingleton<IPrefabs>();
        var documents = _host.Packet.GetSingleton<ILevelDocuments>();
        // With the script first, to know the form. Then the levels are as an older version of Fluint has saved them.
        Convert("tree", Encoding.UTF8.GetString(_host.Project.Read("flows/tree.flow")));
        _host.Do(Tree);
        var before = ShapeOf(_host.Level);
        Assert.Contains(before, one => one.EndsWith("gold", StringComparison.Ordinal));
        documents.SaveCopy(_host.Level, "levels/closed.level");
        _host.Project.Delete("scripts/tree.script");
        var saved = Encoding.UTF8.GetString(_host.Project.Read("levels/closed.level"));
        Assert.Contains("\"script\":\"scripts/tree.script\"", saved);
        _host.Write("levels/closed.level", saved.Replace("\"script\":\"scripts/tree.script\"", "\"flow\":\"flows/tree.flow\""));
        foreach (var entity in _host.Level.Objects().Where(_host.Level.Registry.Has<Grown>).ToList())
        {
            _host.Level.Registry.TryGet<Grown>(entity, out var one);
            _host.Level.Registry.Set(entity, one with { Script = "flows/tree.flow" });
        }

        documents.Save(_host.Level, "levels/open.level");

        // Nobody has turned the flow into a script yet. The level opens with everything in it, and says what to do.
        var old = documents.Open("levels/closed.level");
        prefabs.Update(old, TimeSpan.MaxValue);
        Assert.All(Grown(old), grown => Assert.Equal("flows/tree.flow", grown.Script));
        Assert.Equal(2, old.PrefabProblems().Count(problem => problem.Problem.Contains("script-from-flow", StringComparison.Ordinal)));
        Assert.Equal(_host.Level.Objects().Count, old.Objects().Count);

        var result = _host.Packet.GetSingleton<IOldFlows>().Convert("flows/tree.flow", CommandCaller.Console);
        Assert.Equal(["levels/closed.level", "levels/open.level"], result.Levels.Order());
        Assert.Equal(["levels/open.level"], result.NotSaved);
        Assert.Empty(result.Problems);
        Assert.NotNull(_host.Project.Find("flows/tree.flow"));
        foreach (var level in new[] { _host.Level, documents.Open("levels/closed.level") })
        {
            Assert.All(Grown(level), grown => Assert.Equal("scripts/tree.script", grown.Script));
            Assert.Equal("{\"height\":8,\"levels\":2}", LevelJson.Serialize(Grown(level)[0].Settings));
            Assert.Equal(before, ShapeOf(level));
        }

        // Once more changes nothing, not even what a person has changed in the script since then.
        var editor = _host.Packet.GetSingleton<IScriptEditor>();
        editor.Change(result.Script, [new SetScript("Mine now.")], "tester");
        Assert.False(_host.Packet.GetSingleton<IOldFlows>().Convert("flows/tree.flow", CommandCaller.Console).IsNew);
        Assert.Equal("Mine now.", editor.Look(result.Script).Script.About);

        static List<Grown> Grown(LevelDocument level)
        {
            var all = new List<Grown>();
            foreach (var row in level.Registry.View<Grown>())
            {
                all.Add(row.Item1);
            }

            return [.. all.OrderBy(grown => grown.Seed)];
        }

        List<string> ShapeOf(LevelDocument level)
        {
            // Growing is calculated in other threads, and both kinds have to be through.
            prefabs.Update(level, TimeSpan.MaxValue);
            return [.. level.Objects().SelectMany(entity => level.PiecesOf(entity)).Select(piece =>
            {
                var bounds = piece.Bounds()!.Value;
                return $"{piece.Name} {Text(bounds.Min)} to {Text(bounds.Max)} {piece.Solid!.Faces[0].Material}";
            }).Order(StringComparer.Ordinal)];
        }
    }

    [Fact]
    public void AScriptOfSomebodyElseIsNeverReplaced()
    {
        _host.Write("scripts/life.script", "{\"fluint_script\":1}");
        Assert.Equal("scripts/life-2.script", Convert("life", Flow("life")).Script);
        Assert.Equal("scripts/life-2.script", Convert("life", Flow("life")).Script);
        Assert.Equal("{\"fluint_script\":1}", Encoding.UTF8.GetString(_host.Project.Read("scripts/life.script")));
    }

    [Fact]
    public void AFlowInAFlowIsDrawnInItsPlace()
    {
        AssertPlaysTheSame("a flow in a flow", """
            {"fluint_flow":1}
            {"name":"start","box":"start","to":{"out":["all.when"]}}
            {"name":"all","box":"find","set":{"material":"red"},"to":{"out":["further.blocks"]}}
            {"name":"further","box":"flows/other.flow","set":{"far":3},"to":{"done":["blue"]}}
            {"name":"blue","box":"change","set":{"material":"blue"}}
            """, 1, Blocks, """
            {"fluint_flow":1,"settings":{"far":1}}
            {"name":"blocks","box":"input","to":{"out":["go"]}}
            {"name":"go","box":"forward","set":{"distance":"$far"},"to":{"out":["move","done"]}}
            {"name":"move","box":"move"}
            {"name":"done","box":"output"}
            """);
        _host.Write("flows/part.flow", """
            {"fluint_flow":1}
            {"name":"blocks","box":"input","to":{"out":["red"]}}
            {"name":"red","box":"change","set":{"material":"red"}}
            """);
        Assert.Equal("only_a_part", Assert.Throws<LevelEditException>(() => _host.Packet.GetSingleton<IOldFlows>().Convert("flows/part.flow", CommandCaller.Console)).Code);
    }

    [GeneratedRegex("\"(\\w+)_by_chance\":[0-9.]+")]
    private static partial Regex ByChance();
}
