//
// CombineTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Globalization;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>Solids made out of others: joined, only what they share, or one without another.</summary>
public class CombineTests
{
    private const string Join = """{"op": "join", "objects": ["a", "b"]}""";
    private const string Overlap = """{"op": "overlap", "objects": ["a", "b"]}""";
    private const string Subtract = """{"op": "subtract", "objects": ["a"], "with": ["b"]}""";

    private static Level Of(params string[] steps)
    {
        var level = new Level();
        foreach (var step in steps)
        {
            level.Do(step);
        }

        return level;
    }

    private static string Box(string name, string min, string max, string material = "stone")
    {
        return $$"""{"op": "create_box", "name": "{{name}}", "min": {{min}}, "max": {{max}}, "material": "{{material}}"}""";
    }

    private static string Cylinder(string name, string min, string max, string axis = "y", int sides = 128)
    {
        return $$"""{"op": "create_cylinder", "name": "{{name}}", "min": {{min}}, "max": {{max}}, "axis": "{{axis}}", "sides": {{sides}}, "material": "stone"}""";
    }

    private static void AssertSolid(Level level, string name, double volume, int digits = 4)
    {
        var report = level.Check(name);
        Assert.Empty(report.Problems);
        Assert.True(report.IsClosed);
        Assert.Equal(volume, report.Volume!.Value, digits);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Join
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void TwoBoxesThatOverlapBecomeOneWithoutWallsInside()
    {
        using var level = Of(Box("a", "[0,0,0]", "[2,2,2]"), Box("b", "[1,1,1]", "[3,3,3]", "wood"));
        var before = level.Solid("a");
        level.Do(Join);
        Assert.Single(level.Document.Objects());
        AssertSolid(level, "a", 8 + 8 - 1);
        var solid = level.Solid("a");
        Assert.Equal(12, solid.Faces.Length);
        Assert.Equal(7 + 7 + 6, solid.Vertices.Length);
        Assert.Equal(6, solid.Faces.Count(face => face.Material == "wood"));
        Assert.All(before.Faces, face => Assert.Equal(face.Material, solid.Face(face.Id).Material));
    }

    [Fact]
    public void BoxesEndToEndBecomeOneBox()
    {
        using var level = Of(Box("a", "[0,0,0]", "[2,1,1]"), Box("b", "[2,0,0]", "[5,1,1]"), Join);
        AssertSolid(level, "a", 5);
        Assert.NotNull(level.Solid("a").AsBox());
        Assert.Equal(6, level.Solid("a").Faces.Length);
        Assert.Equal(new Vector3(2.5f, 0.5f, 0.5f), level.Info("a").Position);
    }

    [Fact]
    public void FacesThatLookDifferentStayTwo()
    {
        using var level = Of(Box("a", "[0,0,0]", "[2,1,1]"), Box("b", "[2,0,0]", "[5,1,1]", "wood"), Join);
        AssertSolid(level, "a", 5);
        Assert.Equal(10, level.Solid("a").Faces.Length);
        Assert.Equal(5, level.Solid("a").Faces.Count(face => face.Material == "wood"));
    }

    [Fact]
    public void ACutThatSomebodyMadeInAFaceStays()
    {
        using var level = Of(Box("a", "[0,0,0]", "[2,1,1]"), """{"op": "triangulate_faces", "object": "a", "faces": "up"}""", Box("b", "[0.5,1,0.25]", "[1,2,0.75]"), Join);
        AssertSolid(level, "a", 2.25);
        Assert.Equal(2, level.Solid("a").Faces.Count(face => level.Solid("a").Normal(face).Y > 0.9 && level.Solid("a").Corners(face)[0].Y < 0.5));
    }

    [Fact]
    public void OneInsideTheOtherDisappears()
    {
        using var level = Of(Box("a", "[0,0,0]", "[3,3,3]"), Box("b", "[1,1,1]", "[2,2,2]"));
        var before = level.Solid("a");
        level.Do(Join);
        Assert.Equal(before, level.Solid("a"));
        level.Do(Box("c", "[-1,-1,-1]", "[4,4,4]"));
        level.Do("""{"op": "join", "objects": ["a", "c"]}""");
        AssertSolid(level, "a", 125);
        Assert.Equal(6, level.Solid("a").Faces.Length);
    }

    [Fact]
    public void TheSameBoxTwiceIsThatBox()
    {
        foreach (var operation in (string[])[Join, Overlap])
        {
            using var level = Of(Box("a", "[0,0,0]", "[2,1,1]"), Box("b", "[0,0,0]", "[2,1,1]"));
            var before = level.Solid("a");
            level.Do(operation);
            Assert.Equal(before, level.Solid("a"));
        }

        using var gone = Of(Box("a", "[0,0,0]", "[2,1,1]"), Box("b", "[0,0,0]", "[2,1,1]"));
        Assert.Contains("deleted", Assert.Single(gone.Do(Subtract).Warnings));
        Assert.Empty(gone.Document.Objects());
    }

    [Fact]
    public void WhatFillsAHoleExactlyClosesIt()
    {
        using var level = Of(Box("a", "[0,0,0]", "[6,3,0.2]"), """{"op": "subtract", "min": [2,1,-1], "max": [3,2,1], "material": "stone"}""", Box("b", "[2,1,0]", "[3,2,0.2]"), Join);
        AssertSolid(level, "a", 3.6);
        Assert.NotNull(level.Solid("a").AsBox());
    }

    [Theory]
    [InlineData("[2,0,0]", "[3,1,1]", "[0,1,0]", "[2,2,1]", "cannot_join")] // Share an edge.
    [InlineData("[0,0,0]", "[1,1,1]", "[1,1,1]", "[2,2,2]", "apart")] // Share a corner.
    [InlineData("[0,0,0]", "[1,1,1]", "[2,0,0]", "[3,1,1]", "apart")]
    [InlineData("[0,0,0]", "[1,1,1]", "[1,1,0.25]", "[2,2,0.75]", "cannot_join")] // The edge of one is a part of the other's.
    public void WhatOnlyTouchesInALineOrAPointIsRefusedWithTheReason(string min, string max, string otherMin, string otherMax, string code)
    {
        using var level = Of(Box("a", min, max), Box("b", otherMin, otherMax));
        var error = level.Fail(Join);
        Assert.Equal(code, error.Code);
        Assert.Contains("b", error.Message);
        Assert.Equal("misses", level.Fail(Overlap).Code);
        Assert.Equal("misses", level.Fail(Subtract).Code);
    }

    [Fact]
    public void TheOrderDoesNotMatterWhenAThirdOneConnectsThem()
    {
        // a and b share only an edge until c is there.
        using var level = Of(Box("a", "[0,0,0]", "[1,1,1]"), Box("b", "[1,1,0]", "[2,2,1]"), Box("c", "[1,0,0]", "[2,1,1]"));
        level.Do("""{"op": "join", "objects": ["a", "b", "c"]}""");
        AssertSolid(level, "a", 3);
        Assert.Equal(8, level.Solid("a").Faces.Length); // An L.
    }

    [Fact]
    public void AFrameEnclosesNothingButAHoleAndABoxASpace()
    {
        using var level = new Level();
        level.Do("""{"op": "create_room", "name": "room", "min": [0,0,0], "max": [4,3,4], "wall_thickness": 0.2}""");
        level.Do("""{"op": "join", "objects": ["room"]}""");
        var solid = Assert.Single(level.Document.Objects().Where(entity => level.Document.KindOf(entity) == LevelObjectKind.Solid));
        AssertSolid(level, level.Document.NameOf(solid), 48 - 3.6 * 2.6 * 3.6, 3);
        Assert.Equal(12, level.Solid(level.Document.NameOf(solid)).Faces.Length);
        Assert.Equal(2, level.Solid(level.Document.NameOf(solid)).Topology.Shells.Length);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Overlap and subtract
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void OnlyWhatBothShareIsLeft()
    {
        using var level = Of(Box("a", "[0,0,0]", "[2,2,2]"), Box("b", "[1,1,1]", "[3,3,3]", "wood"), Overlap);
        AssertSolid(level, "a", 1);
        Assert.Single(level.Document.Objects());
        Assert.NotNull(level.Solid("a").AsBox());
        Assert.Equal(3, level.Solid("a").Faces.Count(face => face.Material == "wood"));
    }

    [Fact]
    public void WhatIsSharedInSeveralPlacesIsSeveralSolids()
    {
        using var level = Of(Box("a", "[0,0,0]", "[5,3,1]"), """{"op": "subtract", "min": [1,1,-1], "max": [3,4,2]}""", Box("b", "[-1,2,-1]", "[6,2.5,2]"));
        var result = level.Do(Overlap);
        Assert.Contains("2 separate places", Assert.Single(result.Warnings));
        AssertSolid(level, "a", 1);
        AssertSolid(level, "a.part-2", 0.5);
    }

    [Fact]
    public void KeepLeavesTheOthers()
    {
        using var level = Of(Box("a", "[0,0,0]", "[2,2,2]"), Box("b", "[1,1,1]", "[3,3,3]"));
        level.Do("""{"op": "overlap", "objects": ["a", "b"], "keep": true}""");
        AssertSolid(level, "a.overlap", 1);
        AssertSolid(level, "a", 8);
        level.Do("""{"op": "delete", "objects": ["a.overlap"]}""");
        level.Do("""{"op": "subtract", "objects": ["a"], "with": ["b"], "keep": true}""");
        AssertSolid(level, "a", 7);
        AssertSolid(level, "b", 8);
        level.Do("""{"op": "delete", "objects": ["a"]}""");
        Assert.Equal("misses", level.Fail("""{"op": "subtract", "with": ["b"]}""").Code);
    }

    [Fact]
    public void OneSolidCutsEverythingItTouches()
    {
        using var level = Of(Box("a", "[0,0,0]", "[2,2,2]"), Box("c", "[2,0,0]", "[4,2,2]"), Cylinder("b", "[1,0.5,-1]", "[3,1.5,3]", "z", 32));
        level.Do("""{"op": "subtract", "with": ["b"], "material": "cut"}""");
        Assert.Equal(2, level.Document.Objects().Count());
        Assert.Equal(level.Check("a").Volume!.Value, level.Check("c").Volume!.Value, 4);
        Assert.Equal(16, level.Solid("a").Faces.Count(face => face.Material == "cut"));
        Assert.Equal("same_object", level.Fail("""{"op": "subtract", "objects": ["a"], "with": ["a"]}""").Code);
        Assert.Equal("missing_parameter", level.Fail("""{"op": "subtract", "with": ["a"], "min": [0,0,0], "max": [1,1,1]}""").Code);
        Assert.Equal("too_few", level.Fail("""{"op": "join", "objects": ["a"]}""").Code);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Hard cases
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void RoundBodiesOf128SidesGoThroughEachOther()
    {
        string[] pair = [Cylinder("a", "[0,0,0]", "[2,4,2]"), Cylinder("b", "[-1,1,0.1]", "[3,2.8,1.9]", "x")];
        using var level = Of(pair);
        var (a, b) = (level.Check("a").Volume!.Value, level.Check("b").Volume!.Value);
        level.Do(Overlap);
        var shared = level.Check("a").Volume!.Value;
        AssertSolid(level, "a", shared);
        using var joined = Of([.. pair, Join]);
        AssertSolid(joined, "a", a + b - shared, 3);
        using var cut = Of([.. pair, Subtract]);
        AssertSolid(cut, "a", a - shared, 3);
    }

    [Fact]
    public void TheSameRoundBodiesCrossed()
    {
        // The hardest one: both have the same size, so that they touch along their sides, and the corners of one lie on the other.
        foreach (var operation in (string[])[Join, Overlap, Subtract])
        {
            using var level = Of(Cylinder("a", "[0,0,0]", "[2,4,2]"), Cylinder("b", "[-1,1,0]", "[3,3,2]", "x"));
            var result = level.Host.Editor.ExecuteJson(level.Session, operation);
            Assert.True(result.Ok, $"{operation}: {result.Error}");
            Assert.All(level.Document.Objects(), entity => Assert.Empty(level.Check(level.Document.NameOf(entity)).Problems));
        }
    }

    [Fact]
    public void ARoundPegInItsHoleIsAWholeAgain()
    {
        using var level = Of(Box("a", "[-2,0,-2]", "[2,1,2]"), Cylinder("b", "[-1,0,-1]", "[1,1,1]"));
        level.Do("""{"op": "rotate", "objects": ["a", "b"], "axis": "x", "degrees": 17}""");
        level.Do("""{"op": "rotate", "objects": ["a", "b"], "axis": "y", "degrees": 41}""");
        level.Do("""{"op": "subtract", "objects": ["a"], "with": ["b"], "keep": true}""");
        Assert.Equal(6 + 128, level.Solid("a").Faces.Length);
        level.Do(Join);
        AssertSolid(level, "a", 16);
        Assert.Equal(8, level.Solid("a").Vertices.Length);
    }

    [Fact]
    public void AFaceThatIsCutKeepsItsImageWhereItWas()
    {
        using var level = Of(Box("a", "[0,0,0]", "[2,2,2]"), Box("b", "[1,1,1]", "[3,3,3]"),
            """{"op": "set_uv", "objects": ["b"], "space": "object", "scale": [2, 3], "rotation": 30, "offset": [0.2, 0.1]}""",
            """{"op": "rotate", "objects": ["b"], "axis": "y", "degrees": 25}""");
        var point = new Double3(2, 3, 2);
        var before = TextureAt("b");
        level.Do(Join);
        var after = TextureAt("a");
        Assert.Equal(before.U, after.U, 3);
        Assert.Equal(before.V, after.V, 3);
        return;

        (double U, double V) TextureAt(string name)
        {
            var solid = level.Solid(name);
            var pose = level.Document.PoseOf(Assert.Single(level.Document.FindByName(name)));
            var face = solid.Faces.Single(face => solid.Normal(face).Y > 0.9 && solid.Corners(face).All(corner => Math.Abs(pose.ToWorld(corner).Y - 3) < 1e-3));
            return face.Mapping.Project(pose.ToLocal(point), solid.Normal(face), pose);
        }
    }
}
