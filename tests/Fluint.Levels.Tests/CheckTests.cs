//
// CheckTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>The rules of level-check: what they find and, just as important, what they leave alone.</summary>
public class CheckTests
{
    /// <summary>A house with everything a rule could be wrong about, and nothing wrong with it.</summary>
    private const string GoodHouse = """
        [{"op": "create_box", "name": "ground", "min": [-10,-0.5,-10], "max": [16,0,14], "material": "grass"},
         {"op": "create_room", "name": "house", "min": [0,0,0], "max": [6,2.8,4], "wall_thickness": 0.1},
         {"op": "create_door", "wall": "house.south", "at": [3,0,4], "open": 70},
         {"op": "create_window", "wall": "house.north", "at": [3,0,0]},
         {"op": "create_window", "wall": "house.west", "at": [0,0,2], "sill_height": 0.4, "height": 2},
         {"op": "create_gable_roof", "over": "house"},
         {"op": "create_box", "name": "table-top", "min": [4,0.8,1], "max": [5,0.85,2]},
         {"op": "create_box", "name": "table-leg-1", "min": [4,0.1,1], "max": [4.1,0.8,2]},
         {"op": "create_box", "name": "table-leg-2", "min": [4.9,0.1,1], "max": [5,0.8,2]},
         {"op": "create_box", "name": "case-side-1", "min": [0.1,0.1,2.8], "max": [0.4,1.7,2.83]},
         {"op": "create_box", "name": "case-side-2", "min": [0.1,0.1,3.57], "max": [0.4,1.7,3.6]},
         {"op": "create_box", "name": "case-top", "min": [0.1,1.67,2.83], "max": [0.4,1.7,3.57]},
         {"op": "create_stairs", "name": "steps", "min": [8,0,0], "max": [9,3,5], "steps": 17, "rises": "south"},
         {"op": "create_railing", "stairs": "steps"},
         {"op": "create_spiral_stairs", "name": "spiral", "center": [12,0,8], "height": 5, "turns": 1.8},
         {"op": "create_entity", "name": "lamp", "class": "light", "position": [2,2,2]},
         {"op": "create_entity", "name": "start", "class": "player", "position": [3,0.1,2]}]
        """;

    [Fact]
    public void NothingIsReportedInAGoodHouse()
    {
        using var level = new Level();
        level.Do(GoodHouse);
        var report = Check(level);
        Assert.Empty(report.Failed);
        Assert.Empty(report.Findings.Select(finding => finding.Message));
        Assert.Equal(["door", "duplicate", "entity", "floating", "geometry", "living", "material", "overlap", "prefab", "stairs"], report.Rules);
    }

    [Fact]
    public void OverlapsAreReportedButContactIsNot()
    {
        using var level = new Level();
        level.Do("""
                 [{"op": "create_box", "name": "a", "min": [0,0,0], "max": [1,1,1]},
                  {"op": "create_box", "name": "b", "min": [1,0,0], "max": [2,1,1]},
                  {"op": "create_box", "name": "c", "min": [1.5,0,0], "max": [3,1,1]},
                  {"op": "create_box", "name": "hidden", "min": [0,0,0], "max": [3,1,1]},
                  {"op": "arrange", "objects": ["hidden"], "hidden": true}]
                 """);
        var finding = Assert.Single(Check(level, "overlap").Findings);
        Assert.Equal(["b", "c"], finding.Objects.Order());
        Assert.Contains("0.5 m³", finding.Message);
        Assert.Equal(1.75, finding.Place!.Value.X, 2);
        Assert.Empty(Check(level, "overlap", ("overlap.volume", 0.6)).Findings);
    }

    [Fact]
    public void DuplicatesAreReportedOnceAndNotAsOverlap()
    {
        using var level = new Level();
        level.Do("""
                 [{"op": "create_box", "name": "a", "min": [0,0,0], "max": [1,1,1]},
                  {"op": "create_box", "name": "b", "min": [0,0,0], "max": [1,1,1]},
                  {"op": "create_wedge", "name": "ramp", "min": [0,0,0], "max": [1,1,1]},
                  {"op": "create_entity", "name": "l1", "class": "light", "position": [2,2,2]},
                  {"op": "create_entity", "name": "l2", "class": "light", "position": [2,2,2]},
                  {"op": "create_entity", "name": "s", "class": "sound", "position": [2,2,2]}]
                 """);
        Assert.Equal(["a,b", "l1,l2"], Check(level, "duplicate").Findings.Select(finding => string.Join(',', finding.Objects.Order())));
        Assert.Equal(2, Check(level, "overlap").Findings.Count); // The ramp with each of the boxes.
    }

    [Fact]
    public void WhatHangsInTheAirIsReportedTogether()
    {
        using var level = new Level();
        level.Do("""
                 [{"op": "create_box", "name": "floor", "min": [0,-1,0], "max": [9,0,9]},
                  {"op": "create_box", "name": "wall", "min": [0,0,0], "max": [9,3,0.2]},
                  {"op": "create_box", "name": "shelf", "min": [1,1,0.2], "max": [2,1.05,0.5]},
                  {"op": "create_room", "name": "attic", "min": [3,5,3], "max": [6,8,6]},
                  {"op": "create_box", "name": "crate", "min": [4,8.005,4], "max": [5,9,5]}]
                 """);
        var finding = Assert.Single(Check(level, "floating").Findings);
        Assert.Equal(["attic", "crate"], finding.Objects.Order());
        Assert.Equal(2, Check(level, "floating", ("floating.gap", 0.001)).Findings.Count);
        Assert.Empty(Check(level, "floating", ("floating.ground", 5)).Findings);
    }

    [Theory]
    [InlineData(0.6, 2.1, "0.6 m wide")]
    [InlineData(1.0, 1.7, "1.7 m high")]
    [InlineData(1.0, 2.0, null)]
    public void SmallDoorwaysAreReportedForWallsInOneOrMorePieces(double width, double height, string? expected)
    {
        foreach (var turned in new[] { 0, 90, 35 })
        {
            // Once as a hole in one wall, once as the space between three.
            foreach (var operations in new[]
                     {
                         $$"""{"op": "create_box", "name": "wall", "min": [0,0,0], "max": [5,3,0.2]}, {"op": "subtract", "objects": ["wall"], "min": [2,0,-1], "max": [{{2 + width}},{{height}},1]}""",
                         $$"""{"op": "create_box", "name": "left", "min": [0,0,0], "max": [2,3,0.2]}, {"op": "create_box", "name": "right", "min": [{{2 + width}},0,0], "max": [5,3,0.2]}, {"op": "create_box", "name": "top", "min": [2,{{height}},0], "max": [{{2 + width}},3,0.2]}"""
                     })
            {
                using var level = new Level();
                level.Do($"[{FormattableString.Invariant($"{operations}")}]");
                var names = level.Document.Objects().Select(level.Document.NameOf).ToArray();
                level.Do(FormattableString.Invariant($$"""{"op": "rotate", "objects": [{{string.Join(',', names.Select(name => $"\"{name}\""))}}], "axis": "y", "degrees": {{turned}}, "pivot": [0,0,0]}"""));
                level.Do("""{"op": "create_box", "name": "floor", "min": [-9,-1,-9], "max": [9,0,9]}""");
                var findings = Check(level, "door").Findings;
                Assert.Equal(expected == null ? 0 : 1, findings.Count);
                Assert.All(findings, finding => Assert.Contains(expected!, finding.Message));
            }
        }
    }

    [Fact]
    public void SomethingInFrontOfADoorIsReported()
    {
        using var level = new Level();
        level.Do("""
                 [{"op": "create_box", "name": "floor", "min": [-9,-1,-9], "max": [9,0,9]},
                  {"op": "create_box", "name": "wall", "min": [0,0,0], "max": [5,3,0.2]},
                  {"op": "create_door", "wall": "wall", "at": [2,0,0], "open": 90},
                  {"op": "create_box", "name": "wardrobe", "min": [1.5,0,0.5], "max": [2.2,2,1]},
                  {"op": "create_box", "name": "rug", "min": [1,0,0.4], "max": [3,0.02,2]}]
                 """);
        var finding = Assert.Single(Check(level, "door").Findings);
        Assert.Equal(["wardrobe"], finding.Objects.Skip(1));
        Assert.Empty(Check(level, "door", ("door.clearance", 0.25)).Findings);

        level.Do("""{"op": "translate", "objects": ["wardrobe"], "by": [0,0,-0.6]}""");
        Assert.Contains("wardrobe", Assert.Single(Check(level, "door").Findings).Objects);
        Assert.Equal("The doorway in door.frame is only 0.9 m wide; 1 m is the least.",
            Check(level, "door", ("door.min_width", 1), ("door.clearance", -0.2)).Findings[0].Message);
    }

    [Fact]
    public void SteepStairsAndLowCeilingsAreReported()
    {
        using var level = new Level();
        level.Do("""{"op": "create_stairs", "name": "steep", "min": [0,0,0], "max": [1,3,1.5], "steps": 10, "rises": "south"}""");
        Assert.Equal(["steep: each of the 10 steps is 0.3 m high; 0.22 m is the most.", "steep: the steps are only 0.15 m long; 0.2 m is the least."],
            Check(level, "stairs").Findings.Select(finding => finding.Message));
        Assert.Empty(Check(level, "stairs", ("stairs.max_rise", 0.3), ("stairs.min_run", 0.15)).Findings);

        level.Do("""
                 [{"op": "delete", "objects": ["steep"]},
                  {"op": "create_box", "name": "stairs.1", "min": [0,0,0], "max": [1,0.2,0.3], "group": "stairs"},
                  {"op": "create_box", "name": "stairs.2", "min": [0,0,0.3], "max": [1,0.4,0.6], "group": "stairs"},
                  {"op": "create_box", "name": "stairs.3", "min": [0,0,0.6], "max": [1,0.6,0.9], "group": "stairs"},
                  {"op": "create_box", "name": "ceiling", "min": [0,2.4,0], "max": [1,2.6,3]}]
                 """);
        var finding = Assert.Single(Check(level, "stairs").Findings);
        Assert.Equal("stairs: only 1.8 m between a step and ceiling above it; 2 m is the least.", finding.Message);
        Assert.Equal(["stairs", "ceiling"], finding.Objects);

        // Turning too often leaves no room between one turn and the next.
        level.Do("""[{"op": "delete", "objects": ["stairs", "ceiling"]}, {"op": "create_spiral_stairs", "name": "s", "center": [0,0,0], "height": 3, "turns": 2}]""");
        Assert.Contains(Check(level, "stairs").Findings, item => item.Message.Contains("s.steps above it"));
    }

    [Fact]
    public void EntitiesInsideSolidsAreReported()
    {
        using var level = new Level();
        level.Do("""
                 [{"op": "create_box", "name": "wall", "min": [0,0,0], "max": [4,3,1]},
                  {"op": "create_box", "name": "zone", "min": [5,0,0], "max": [9,3,1]},
                  {"op": "set_entity", "objects": ["zone"], "class": "trigger"},
                  {"op": "create_entity", "name": "stuck", "class": "player", "position": [2,1,0.5]},
                  {"op": "create_entity", "name": "ontop", "class": "player", "position": [2,3,0.5]},
                  {"op": "create_entity", "name": "inzone", "class": "player", "position": [6,1,0.5]}]
                 """);
        Assert.Equal(["stuck", "wall"], Assert.Single(Check(level, "entity").Findings).Objects);
    }

    [Fact]
    public void BrokenGeometryIsReported()
    {
        using var level = new Level();
        level.Do("""[{"op": "create_box", "name": "box", "min": [0,0,0], "max": [1,1,1]}, {"op": "delete_faces", "object": "box", "faces": ["up"]}]""");
        Assert.Equal(["box"], Assert.Single(Check(level, "geometry").Findings).Objects);
    }

    [Fact]
    public void ABentFaceIsNoFinding()
    {
        using var level = new Level();
        level.Do("""{"op": "create_box", "name": "box", "min": [0,0,0], "max": [1,1,1]}""");
        level.Do($$"""{"op": "move_elements", "object": "box", "vertices": [{{level.Solid("box").Vertices.First(vertex => vertex.Position.Y > 0).Id}}], "by": [0, 0.5, 0]}""");
        Assert.False(level.Check("box").IsPlanar);
        Assert.Empty(Check(level).Findings);
        Assert.Empty(level.Host.Queries.Describe(level.Document).ObjectsWithProblems);
    }

    [Fact]
    public void UnknownRulesAndSettingsAreRefusedWithTheNamesThereAre()
    {
        using var level = new Level();
        Assert.Contains("overlap", Assert.Throws<LevelEditException>(() => Check(level, "overlaps")).Hint);
        Assert.Contains("door.min_width", Assert.Throws<LevelEditException>(() => Check(level, "door", ("door.width", 1))).Hint);
        Assert.Empty(Check(level).Findings);
        var checker = level.Host.Packet.GetSingleton<ILevelChecker>();
        Assert.All(checker.GetRules(), rule => Assert.Contains("Not noticed", rule.Description));
    }

    [Fact]
    public void AModuleFromOutsideAddsARuleAndABrokenOneDoesNoHarm()
    {
        using var level = new Level(new TestHost("base-extended"));
        level.Do("""{"op": "create_box", "name": "box", "min": [0,0,0], "max": [1,1,1]}""");
        var report = Check(level);
        Assert.Equal("naming", Assert.Single(report.Findings).Rule);
        Assert.StartsWith("broken: ", Assert.Single(report.Failed));
        Assert.DoesNotContain("broken", report.Rules);
        Assert.Contains("overlap", report.Rules);
    }

    private static LevelCheckReport Check(Level level, string? rule = null, params (string Name, double Value)[] settings)
    {
        return level.Host.Packet.GetSingleton<ILevelChecker>().Check(level.Document, rule == null ? null : [rule],
            settings.ToDictionary(setting => setting.Name, setting => setting.Value));
    }
}
