//
// RepeatHolesTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>One hole in a block becomes several. The block stays closed, and only what was cut out is missing.</summary>
public class RepeatHolesTests
{
    private const string Plate = """{"op": "create_box", "name": "plate", "min": [0, 0, 0], "max": [10, 1, 10], "material": "metal"}""";

    // A hexagon of 0.4 m, at x and z, all the way down or not.
    private static string Hex(float x, float z, float deep = 2)
    {
        var points = Enumerable.Range(0, 6).Select(i => new Vector3(x + 0.4f * System.MathF.Cos(i * System.MathF.PI / 3), 1, z + 0.4f * System.MathF.Sin(i * System.MathF.PI / 3)));
        return LevelJson.Serialize(new { op = "subtract", objects = new[] { "plate" }, points, by = new Vector3(0, -deep, 0), material = "cut" });
    }

    private static Level With(params string[] edits)
    {
        var level = new Level();
        foreach (var edit in edits)
        {
            level.Do(edit);
        }

        return level;
    }

    private static Solid SolidOf(Level level)
    {
        level.Document.TryGetSolid(level.Document.FindByName("plate").Single(), out var solid);
        return solid;
    }

    private static int Wall(Level level, string material = "cut")
    {
        return SolidOf(level).Faces.First(face => face.Material == material).Id;
    }

    private static string Again(Level level, object more)
    {
        var all = System.Text.Json.Nodes.JsonNode.Parse(LevelJson.Serialize(more))!.AsObject();
        (all["op"], all["object"], all["faces"]) = ("repeat_holes", "plate", new System.Text.Json.Nodes.JsonArray(Wall(level)));
        return all.ToJsonString();
    }

    private static double Missing(Level level)
    {
        Assert.Empty(level.Host.Queries.Validate(SolidOf(level)).Problems);
        return 100 - SolidOf(level).SignedVolume();
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(0.3f, 0.3)]
    public void AroundTheMiddleOfTheBlock(float deep, double depth)
    {
        using var level = With(Plate, Hex(8, 5, deep));
        var one = Missing(level);
        Assert.Equal(0.6 * System.Math.Sqrt(3) * 0.4 * depth, one, 3);
        level.Do(Again(level, new { kind = "around", count = 8 }));
        Assert.Equal(8 * one, Missing(level), 3);
        Assert.Equal(6 + 8 * (deep > 1 ? 6 : 7), SolidOf(level).Faces.Length);
        Assert.False(SolidOf(level).Contains(LocalOf(level, new Vector3(2, 0.9f, 5))));
        Assert.True(SolidOf(level).Contains(LocalOf(level, new Vector3(3, 0.9f, 5))));
    }

    [Fact]
    public void InARowInAGridAndMirrored()
    {
        using var level = With(Plate, Hex(1, 1));
        var one = Missing(level);
        level.Do(Again(level, new { kind = "row", count = 5, step = new Vector3(2, 0, 0) }));
        Assert.Equal(5 * one, Missing(level), 3);
        level.Host.Editor.Undo(level.Session);
        level.Do(Again(level, new { kind = "grid", count = 4, count_z = 3, step = new Vector3(2, 0, 2) }));
        Assert.Equal(12 * one, Missing(level), 3);
        level.Host.Editor.Undo(level.Session);
        level.Do(Again(level, new { kind = "mirror", at = new Vector3(5, 0, 0), axis = new Vector3(1, 0, 0) }));
        Assert.Equal(2 * one, Missing(level), 3);
        Assert.False(SolidOf(level).Contains(LocalOf(level, new Vector3(9, 0.5f, 1))));
    }

    [Fact]
    public void InATurnedBlockTheHolesTurnWithIt()
    {
        using var level = With(Plate, Hex(8, 5), """{"op": "rotate", "objects": ["plate"], "degrees": 35, "axis": "x"}""");
        var one = Missing(level);
        level.Do(Again(level, new { kind = "around", count = 6 }));
        Assert.Equal(6 * one, Missing(level), 3);
    }

    [Fact]
    public void HolesThatMeetBecomeOne()
    {
        using var level = With(Plate, """{"op": "subtract", "objects": ["plate"], "min": [1, -1, 1], "max": [2, 2, 2], "material": "cut"}""");
        level.Do(Again(level, new { kind = "row", count = 5, step = new Vector3(0.5f, 0, 0) }));
        Assert.Equal(3, Missing(level), 3);
    }

    [Fact]
    public void AroundABlockEachHoleStartsOnAnotherSide()
    {
        using var level = With(Plate, """{"op": "subtract", "objects": ["plate"], "min": [9, 0.3, 4.6], "max": [11, 0.7, 5.4], "material": "cut"}""");
        level.Do(Again(level, new { kind = "around", count = 4, axis = new Vector3(0, 1, 0) }));
        Assert.Equal(4 * 0.4 * 0.8, Missing(level), 3);
        Assert.False(SolidOf(level).Contains(LocalOf(level, new Vector3(5, 0.5f, 9.5f))));
    }

    [Fact]
    public void WhatIsBesideTheBlockIsSaid_AndNothingBreaks()
    {
        using var level = With(Plate, Hex(8, 5));
        var one = Missing(level);
        var result = level.Do(Again(level, new { kind = "row", count = 3, step = new Vector3(0, 0, 3) }));
        Assert.Contains(result.Warnings, warning => warning.StartsWith("1 of the 3 holes is beside plate", System.StringComparison.Ordinal));
        Assert.Equal(2 * one, Missing(level), 3);
        Assert.Equal("misses", level.Fail(Again(level, new { kind = "row", count = 3, step = new Vector3(0, 0, 30) })).Code);
        Assert.Equal("out_of_range", level.Fail(Again(level, new { kind = "row", count = 501, step = new Vector3(0, 0, 1) })).Code);
    }

    [Fact]
    public void ABlockThatWouldFallApartIsRefused()
    {
        // An L, and the same turned half around: together they go all the way around the middle.
        using var level = With(Plate, LevelJson.Serialize(new
        {
            op = "subtract", objects = new[] { "plate" }, by = new Vector3(0, -2, 0), material = "cut",
            points = new Vector3[] { new(2, 1, 2), new(8, 1, 2), new(8, 1, 3), new(3, 1, 3), new(3, 1, 8), new(2, 1, 8) }
        }));
        Assert.Equal("falls_apart", level.Fail(Again(level, new { kind = "around", count = 2, at = new Vector3(5, 0, 5) })).Code);
    }

    [Fact]
    public void ASideOfTheBlockIsNoHole_AndNeitherIsOneWithSteps()
    {
        using var level = With(Plate, Hex(8, 5));
        foreach (var side in SolidOf(level).Faces.Where(face => face.Material == "metal"))
        {
            Assert.Null(SolidHole.Of(SolidOf(level), side.Id, out var problem));
            Assert.NotNull(problem);
        }

        // A step cut out of an edge is open to the side.
        using var notch = With(Plate, """{"op": "subtract", "objects": ["plate"], "min": [4, -1, -1], "max": [6, 2, 2], "material": "cut"}""");
        Assert.All(SolidOf(notch).Faces, side => Assert.Null(SolidHole.Of(SolidOf(notch), side.Id, out _)));
        using var stepped = With(Plate, """{"op": "subtract", "objects": ["plate"], "min": [2, 0.5, 2], "max": [4, 2, 4], "material": "cut"}""",
            """{"op": "subtract", "objects": ["plate"], "min": [2.5, -1, 2.5], "max": [3.5, 2, 3.5], "material": "cut"}""");
        Assert.Equal("no_hole", stepped.Fail(Again(stepped, new { kind = "around" })).Code);
    }

    [Fact]
    public void EveryWallAndTheFloorFindTheSameHole()
    {
        using var level = With(Plate, Hex(8, 5, 0.3f));
        var holes = SolidOf(level).Faces.Where(face => face.Material == "cut").Select(face => SolidHole.Of(SolidOf(level), face.Id, out _)).ToList();
        Assert.Equal(7, holes.Count);
        Assert.All(holes, hole =>
        {
            Assert.False(hole!.IsThrough);
            Assert.Equal(0.3, hole.Depth, 4);
            Assert.Equal(7, hole.Faces.Length);
            Assert.Equal(6, hole.Outline.Length);
            Assert.Equal(1, hole.Looks.Y, 4);
        });
    }

    [Fact]
    public void AHundredHolesAreQuick()
    {
        using var level = With(Plate, Hex(0.5f, 0.5f));
        var one = Missing(level);
        level.Do(Again(level, new { kind = "grid", count = 10, count_z = 10, step = new Vector3(1, 0, 1) }));
        Assert.Equal(100 * one, Missing(level), 2);
    }

    private static Double3 LocalOf(Level level, Vector3 point)
    {
        return level.Document.PoseOf(level.Document.FindByName("plate").Single()).ToLocal(point);
    }
}
