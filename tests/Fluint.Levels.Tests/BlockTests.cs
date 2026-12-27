//
// BlockTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>The building blocks: doors, windows, roofs, railings and spiral stairs.</summary>
public class BlockTests
{
    private const string House = """{"op": "create_room", "name": "house", "min": [0,0,0], "max": [6,3,4], "wall_thickness": 0.2}""";

    [Theory]
    [InlineData("north", "[3,0,0]")]
    [InlineData("south", "[3,1.5,4]")]
    [InlineData("east", "[6,0,2]")]
    [InlineData("west", "[0,0,2]")]
    public void ADoorFitsIntoAnyWall(string side, string at)
    {
        using var level = new Level();
        level.Do(House);
        var before = level.State();
        var wall = level.Check($"house.{side}").Volume!.Value;
        level.Do($$"""{"op": "create_door", "wall": "house.{{side}}", "at": {{at}}, "width": 1, "height": 2.1}""");

        var info = level.Info("house.door");
        Assert.Equal("house", info.Group);
        Assert.Equal(["house.door.frame", "house.door.leaf"], info.Members!.Order());
        Assert.Equal("door", level.Info("house.door.leaf").Class);
        Assert.Equal(wall - 1 * 2.1 * 0.2, level.Check($"house.{side}").Volume!.Value, 3);
        Sound(level);

        level.Host.Editor.Undo(level.Session);
        Assert.Equal(before, level.State());
    }

    [Fact]
    public void TheLeafOpensToTheSideAskedFor()
    {
        foreach (var hinge in new[] { "left", "right" })
        {
            foreach (var (side, sign) in new[] { ("south", 1), ("north", -1) })
            {
                using var level = new Level();
                level.Do(House);
                level.Do($$"""{"op": "create_door", "wall": "house.south", "at": [3,0,4], "opens_to": "{{side}}", "open": 90, "hinge": "{{hinge}}", "name": "d"}""");
                var box = level.Info("d.leaf").Bounds!.Value;
                var wall = level.Info("house.south").Bounds!.Value;
                Assert.True(sign > 0 ? box.Max.Z > wall.Max.Z + 0.8 : box.Min.Z < wall.Min.Z - 0.8, $"{side} {hinge}: {box}");

                // Looking at the door from the side it opens to: facing north, left is west; facing south, left is east.
                Assert.Equal(hinge == "left" == sign > 0, box.Center.X < 3);
                Sound(level);
            }
        }
    }

    [Fact]
    public void ASlantedWallWorksToo()
    {
        using var level = new Level();
        level.Do("""
                 [{"op": "create_box", "name": "wall", "min": [0,0,0], "max": [6,3,0.3]},
                  {"op": "rotate", "objects": ["wall"], "axis": "y", "degrees": 30}]
                 """);
        var center = level.Info("wall").Bounds!.Value.Center;
        level.Do(FormattableString.Invariant($$"""
                 [{"op": "create_door", "wall": "wall", "at": [{{center.X}}, 0, {{center.Z}}], "open": 40, "name": "door"},
                  {"op": "create_window", "wall": "wall", "at": [{{center.X + 1.8 * Math.Cos(Math.PI / 6)}}, 0, {{center.Z - 1.8 * Math.Sin(Math.PI / 6)}}], "name": "window"}]
                 """));
        Assert.Equal(6 * 3 * 0.3 - 1 * 2.1 * 0.3 - 1.2 * 1.2 * 0.3, level.Check("wall").Volume!.Value, 2);
        Sound(level);
    }

    [Fact]
    public void AWindowHasAFrameAPaneAndASillOutside()
    {
        using var level = new Level();
        level.Do(House);
        level.Do("""{"op": "create_window", "wall": "house.north", "at": [2,0,0], "width": 1.4, "height": 1, "sill_height": 1, "name": "house.kitchen-window"}""");
        Assert.Equal(["frame", "pane", "sill"], level.Info("house.kitchen-window").Members!.Select(name => name.Split('.')[^1]).Order());
        var wall = level.Info("house.north").Bounds!.Value;
        var sill = level.Info("house.kitchen-window.sill").Bounds!.Value;
        Assert.Equal(wall.Min.Z, sill.Max.Z, 3); // Outside is north, away from the house.
        Assert.Equal(1 + wall.Min.Y, sill.Max.Y, 3);
        Assert.Equal(["glass"], level.Info("house.kitchen-window.pane").Materials);
        Sound(level);
    }

    [Fact]
    public void WhatDoesNotFitIsRefusedWithTheReason()
    {
        using var level = new Level();
        level.Do(House);
        level.Do("""{"op": "create_door", "wall": "house.south", "at": [3,0,4]}""");
        Assert.Equal("does_not_fit", level.Fail("""{"op": "create_window", "wall": "house.south", "at": [3.9,0,4]}""").Code);
        Assert.Equal("no_wall_here", level.Fail("""{"op": "create_window", "wall": "house.south", "at": [3,0,4]}""").Code);
        Assert.Equal("does_not_fit", level.Fail("""{"op": "create_window", "wall": "house.south", "at": [0.3,0,4]}""").Code);
        Assert.Equal("does_not_fit", level.Fail("""{"op": "create_door", "wall": "house.south", "at": [1,0,4], "height": 3.5}""").Code);
        Assert.Equal("not_a_solid", level.Fail("""{"op": "create_door", "wall": "house", "at": [1,0,4]}""").Code);
        Assert.Equal("out_of_range", level.Fail("""{"op": "create_door", "wall": "house.south", "at": [1,0,4], "open": 200}""").Code);
    }

    [Theory]
    [InlineData("longer")]
    [InlineData("north_south")]
    public void AGableRoofRestsOnTheWalls(string ridge)
    {
        using var level = new Level();
        level.Do(House);
        var walls = level.Info("house").Bounds!.Value;
        level.Do($$"""{"op": "create_gable_roof", "over": "house", "pitch": 40, "overhang": 0.4, "ridge": "{{ridge}}"}""");
        Assert.Equal("house", level.Info("house.roof").Group);
        Assert.Equal(3, level.Info("house.roof").Members!.Count);
        var roof = level.Info("house.roof").Bounds!.Value;
        Assert.Equal(walls.Size.X + 0.8, roof.Size.X, 3);
        Assert.Equal(walls.Size.Z + 0.8, roof.Size.Z, 3);
        var half = (ridge == "longer" ? walls.Size.Z : walls.Size.X) / 2;
        Assert.Equal(walls.Max.Y + half * Math.Tan(40 * Math.PI / 180) + 0.15 / Math.Cos(40 * Math.PI / 180), roof.Max.Y, 3);
        Sound(level);
    }

    [Fact]
    public void ARoofCanCoverARectangle()
    {
        using var level = new Level();
        level.Do("""{"op": "create_gable_roof", "min": [0,3,0], "max": [4,3,8], "gable_thickness": 0, "name": "shed-roof"}""");
        Assert.Equal(["shed-roof.slopes"], level.Info("shed-roof").Members);
        Assert.Equal(8.8, level.Info("shed-roof").Bounds!.Value.Size.Z, 3);
        Assert.Equal("missing_parameter", level.Fail("""{"op": "create_gable_roof"}""").Code);
        Sound(level);
    }

    [Fact]
    public void ARailingFollowsAPathWithCornersAndSlopes()
    {
        using var level = new Level();
        level.Do("""{"op": "create_railing", "path": [[0,3,0],[4,3,0],[4,3,3],[7,4,3],[8,4,5]], "height": 1, "name": "r"}""");
        Assert.Equal(["r.posts", "r.rail"], level.Info("r").Members!.Order());
        Assert.Equal(5, level.Info("r").Bounds!.Value.Max.Y, 3);
        Assert.Equal(3, level.Info("r").Bounds!.Value.Min.Y, 3);
        Assert.Equal(SolidRelation.Touching, Compare(level, "r.posts", "r.rail"));
        Sound(level);
        Assert.Equal("invalid_path", level.Fail("""{"op": "create_railing", "path": [[0,0,0],[4,0,0],[0,0,0]]}""").Code);
        Assert.Equal("invalid_path", level.Fail("""{"op": "create_railing", "path": [[0,0,0]]}""").Code);
        Assert.Equal("missing_parameter", level.Fail("""{"op": "create_railing"}""").Code);
    }

    [Theory]
    [InlineData("north")]
    [InlineData("east")]
    [InlineData("south")]
    [InlineData("west")]
    public void ARailingGoesUpAStaircase(string direction)
    {
        using var level = new Level();
        level.Do($$"""{"op": "create_stairs", "name": "stairs", "min": [0,0,0], "max": [3,3,3], "steps": 12, "rises": "{{direction}}"}""");
        level.Do("""{"op": "create_railing", "stairs": "stairs", "name": "both"}""");
        level.Host.Editor.Undo(level.Session);
        level.Do("""{"op": "create_railing", "stairs": "stairs", "side": "left", "name": "left"}""");
        var box = level.Info("left").Bounds!.Value.Center;
        Assert.True(direction switch
        {
            "north" => box.X < 1,
            "south" => box.X > 2,
            "east" => box.Z < 1,
            _ => box.Z > 2
        }, $"{direction}: {box}");
        level.Do("""{"op": "create_railing", "stairs": "stairs", "side": "right", "name": "right"}""");
        Assert.Equal(SolidRelation.Touching, Compare(level, "left.posts", "stairs"));
        Assert.Equal(SolidRelation.Touching, Compare(level, "left.posts", "left.rail"));
        Sound(level);
    }

    [Theory]
    [InlineData("""{"op": "create_spiral_stairs", "name": "s", "center": [1,0,2], "height": 3}""")]
    [InlineData("""{"op": "create_spiral_stairs", "name": "s", "center": [1,0,2], "height": 6, "turns": 2.25, "radius": 1.5, "clockwise": true, "start": "east"}""")]
    [InlineData("""{"op": "create_spiral_stairs", "name": "s", "center": [0,0,0], "height": 2.4, "steps": 7, "turns": 0.4, "radius": 3, "post_radius": 0.5, "start": "north"}""")]
    [InlineData("""{"op": "create_spiral_stairs", "name": "s", "center": [0,0,0], "height": 1, "steps": 6, "turns": 1}""")]
    public void ASpiralStaircaseIsOneGroupOfFourSolids(string json)
    {
        using var level = new Level();
        level.Do(json);
        Assert.Equal(["s.post", "s.posts", "s.rail", "s.steps"], level.Info("s").Members!.Order());
        Assert.Equal(SolidRelation.Touching, Compare(level, "s.post", "s.steps"));
        Assert.Equal(SolidRelation.Touching, Compare(level, "s.posts", "s.steps"));
        Assert.Equal(SolidRelation.Touching, Compare(level, "s.posts", "s.rail"));
        Sound(level);
    }

    [Fact]
    public void TheHandrailOfASpiralClimbsEvenly()
    {
        using var level = new Level();
        level.Do("""{"op": "create_spiral_stairs", "name": "s", "center": [0,0,0], "height": 3, "steps": 15, "railing_height": 1}""");

        // The heights of the rail's corners, sorted: no two neighbours are further apart than a quarter of a step.
        var heights = level.Solid("s.rail").Vertices.Select(vertex => level.Document.PoseOf(level.Document.FindByName("s.rail")[0]).ToWorld(vertex.Position).Y)
            .Order().ToList();
        Assert.All(heights.Zip(heights.Skip(1)), pair => Assert.True(pair.Second - pair.First < 3 / 15.0 / 4 + 1e-3));
        Assert.Equal(3 + 1 + 0.1, heights[^1], 2);
    }

    [Fact]
    public void BlocksCanBeRenamedAndDuplicatedAsAWhole()
    {
        using var level = new Level();
        level.Do(House);
        level.Do("""{"op": "create_window", "wall": "house.east", "at": [6,0,2], "name": "w"}""");
        level.Do("""{"op": "arrange", "objects": ["w"], "name": "view"}""");
        Assert.Contains("view.pane", level.Info("view").Members!);
        level.Do("""{"op": "duplicate", "objects": ["view"], "offset": [20,0,0]}""");
        Assert.Contains("view-1.pane", level.Info("view-1").Members!);
    }

    private static SolidRelation Compare(Level level, string first, string second)
    {
        return level.Host.Queries.Compare(level.Document, level.Document.FindByName(first)[0], level.Document.FindByName(second)[0]).Relation;
    }

    /// <summary>No solid has a problem, and none shares space with another.</summary>
    private static void Sound(Level level)
    {
        var solids = level.Document.Objects().Where(entity => level.Document.TryGetSolid(entity, out _)).ToList();
        foreach (var (solid, i) in solids.Select((solid, i) => (solid, i)))
        {
            var info = level.Host.Queries.Describe(level.Document, solid);
            Assert.True(info.Problems == null, $"{info.Name}: {string.Join(", ", info.Problems?.Select(problem => problem.Message) ?? [])}");
            Assert.True(info.Volume > 0, info.Name);
            foreach (var other in solids.Skip(i + 1))
            {
                var relation = level.Host.Queries.Compare(level.Document, solid, other);
                Assert.True(relation.Relation != SolidRelation.Overlapping || relation.OverlapVolume < 1e-4,
                    $"{info.Name} and {level.Document.NameOf(other)} share {relation.OverlapVolume} at {relation.OverlapBounds}");
            }
        }
    }

    [Fact]
    public void ARoofCanSayHowHighItRises_InsteadOfHowSteepItIs()
    {
        using var level = new Level();
        level.Do("""{"op": "create_gable_roof", "name": "roof", "min": [0,3,0], "max": [6,3,4], "rise": 2, "overhang": 0, "thickness": 0.1}""");
        // The ridge is two metres above the walls on the underside, and as thick as it is there on top of that.
        Assert.Equal(3 + 2 + 0.1 * Math.Sqrt(2), level.Info("roof").Bounds!.Value.Max.Y, 3);
        Sound(level);
    }
}
