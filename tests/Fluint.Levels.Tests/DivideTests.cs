//
// DivideTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>Dividing the surface of a solid by a grid.</summary>
public class DivideTests
{
    private static SolidReport Sound(Level level, string name)
    {
        var report = level.Check(name);
        Assert.True(report.IsClosed, string.Join("; ", report.Problems));
        Assert.Empty(report.Problems);
        return report;
    }

    // In a closed solid without a hole through it: corners - edges + faces = 2.
    private static int Euler(Solid solid)
    {
        return solid.Vertices.Length - solid.Topology.Edges.Length + solid.Faces.Length;
    }

    [Theory]
    [InlineData(1, 8, 6)]
    [InlineData(2, 26, 24)]
    [InlineData(4, 98, 96)]
    [InlineData(32, 6146, 6144)]
    public void ABoxGetsAGridOfRealCorners(int parts, int corners, int faces)
    {
        using var level = new Level();
        level.Do("""{"op":"create_box","name":"a","min":[0,0,0],"max":[4,2,1],"material":"stone"}""");
        level.Do($$"""{"op":"divide","objects":["a"],"parts":[{{parts}}]}""");
        var solid = level.Solid("a");
        Assert.Equal((corners, faces), (solid.Vertices.Length, solid.Faces.Length));
        Assert.Equal(8, Sound(level, "a").Volume!.Value, 3);
        Assert.Equal(2, Euler(solid));
        Assert.All(solid.Faces, face => Assert.Equal((4, "stone"), (face.Vertices.Length, face.Material)));
    }

    [Fact]
    public void EachDirectionHasItsOwnNumber_AndIdsStay()
    {
        using var level = new Level();
        level.Do("""{"op":"create_box","name":"a","min":[0,0,0],"max":[4,2,1]}""");
        var before = level.Solid("a");
        level.Do("""{"op":"divide","objects":["a"],"parts":[4,1,2]}""");
        var solid = level.Solid("a");
        Assert.Equal(2 * (4 * 1 + 4 * 2 + 1 * 2), solid.Faces.Length);
        Assert.Equal([-2, -1, 0, 1, 2], solid.Vertices.Select(vertex => vertex.Position.X).Distinct().Order());
        Assert.Equal([-0.5f, 0, 0.5f], solid.Vertices.Select(vertex => vertex.Position.Z).Distinct().Order());
        Assert.All(before.Vertices, vertex => Assert.Equal(vertex.Position, solid.Position(vertex.Id)));
        Assert.All(before.Faces, face => Assert.Equal(before.Normal(face).ToVector3(), solid.Normal(solid.Face(face.Id)).ToVector3()));
        level.Host.Editor.Undo(level.Session);
        Assert.Equal(before, level.Solid("a"));
    }

    public static TheoryData<string, string> Shapes => new()
    {
        { "round", """{"op":"create_cylinder","name":"a","min":[0,0,0],"max":[2,3,2],"sides":128}""" },
        { "oval", """{"op":"create_prism","name":"a","points":[[0,0,0],[0,0,2],[3,0,2],[3,0,0]],"by":[0,1.3,0],"corners":1}""" },
        { "lens", """{"op":"create_prism","name":"a","points":[[0,0,0],[0,0,2],[3,0,2],[3,0,0]],"by":[0,1.3,0],"corners":2}""" },
        { "triangle", """{"op":"create_prism","name":"a","points":[[0,0,0],[0,0,2],[3,0,2],[3,0,0]],"by":[0,1.3,0],"corners":3}""" },
        { "five", """{"op":"create_prism","name":"a","points":[[0,0,0],[0,0,2],[3,0,2],[3,0,0]],"by":[0,1.3,0],"corners":5}""" },
        { "seven", """{"op":"create_prism","name":"a","points":[[0,0,0],[0,0,2],[3,0,2],[3,0,0]],"by":[0,1.3,0],"corners":7}""" },
        { "wedge", """{"op":"create_wedge","name":"a","min":[0,0,0],"max":[2,1,3]}""" },
        { "arch", """{"op":"create_arch","name":"a","min":[0,0,0],"max":[4,2,1],"thickness":0.5}""" },
        { "concave", """{"op":"create_prism","name":"a","points":[[0,0,0],[4,0,0],[4,0,3],[3,0,3],[3,0,1],[2,0,1],[2,0,3],[1,0,3],[1,0,1],[0,0,1]],"by":[0,1,0]}""" },
        { "hole", """[{"op":"create_box","name":"a","min":[0,0,0],"max":[4,2,1]},{"op":"subtract","objects":["a"],"points":[[1.1,0.6,1],[2.7,0.6,1],[2.7,1.5,1],[1.1,1.5,1]],"by":[0,0,-1]}]""" },
        { "round pit", """[{"op":"create_box","name":"a","min":[0,0,0],"max":[4,2,1]},{"op":"subtract","objects":["a"],"points":[[1.1,0.6,1],[2.7,0.6,1],[2.7,1.5,1],[1.1,1.5,1]],"by":[0,0,-0.4],"corners":1}]""" },
    };

    [Theory]
    [MemberData(nameof(Shapes))]
    public void AnyShapeStaysClosedAndTheSame(string what, string made)
    {
        foreach (var parts in new[] { "[2]", "[3]", "[7]", "[8,1,1]", "[1,5,1]", "[32]" })
        {
            using var level = new Level();
            level.Do(made);
            var before = level.Solid("a");
            var volume = level.Check("a").Volume!.Value;
            level.Do($$"""{"op":"divide","objects":["a"],"parts":{{parts}}}""");
            var solid = level.Solid("a");
            var report = level.Check("a");
            Assert.True(report.IsClosed && report.Problems.Length == 0, $"{what} in {parts}: {string.Join("; ", report.Problems.Take(4))}");
            Assert.Equal(volume, report.Volume!.Value, 3);
            if (what is not ("hole" or "round pit")) // A face with a hole in it does not count there.
            {
                Assert.Equal(2, Euler(solid));
            }

            Assert.True(solid.Faces.Length > before.Faces.Length);
            Assert.All(solid.Faces.Select(face => face.Id).Intersect(before.Faces.Select(face => face.Id)),
                id => Assert.True(Double3.Dot(before.Normal(before.Face(id)), solid.Normal(solid.Face(id))) > 0.999));
        }
    }

    [Fact]
    public void ATurnedBlockIsDividedAlongItsOwnSides()
    {
        using var level = new Level();
        level.Do("""
                 [{"op":"create_box","name":"a","min":[0,0,0],"max":[4,2,1]},
                  {"op":"rotate","objects":["a"],"degrees":35,"axis":"x"},
                  {"op":"divide","objects":["a"],"parts":[3]}]
                 """);
        Assert.Equal(56, level.Solid("a").Vertices.Length);
        Assert.Equal(8, Sound(level, "a").Volume!.Value, 3);
    }

    [Fact]
    public void OnASlopeItCountsAlongTheGivenDirections()
    {
        using var level = new Level();
        level.Do("""{"op":"create_prism","name":"a","points":[[0,0,0],[3,0,0],[3,4,3],[0,4,3]],"by":[0,-0.6,0.8]}""");
        level.Do("""{"op":"divide","objects":["a"],"parts":[2,4,1],"along":[[1,0,0],[0,4,3],[0,-3,4]]}""");
        var solid = level.Solid("a");
        Assert.Equal(2 * (2 * 4 + 2 * 1 + 4 * 1), solid.Faces.Length);
        Sound(level, "a");
    }

    [Fact]
    public void CreatedStandsForWhatTheStepsBeforeHaveMade()
    {
        using var level = new Level();
        level.Do("""{"op":"create_box","name":"other","min":[9,0,0],"max":[10,1,1]}""");
        level.Do("""[{"op":"create_box","min":[0,0,0],"max":[1,1,1]},{"op":"divide","objects":["@created"],"parts":[2]}]""");
        Assert.Equal(26, level.Solid("box-1").Vertices.Length);
        Assert.Equal(8, level.Solid("other").Vertices.Length);
        var refused = level.Host.Editor.ExecuteJson(level.Session, """{"op":"divide","objects":["@created"],"parts":[2]}""");
        Assert.Equal("nothing_created", refused.Error?.Code);
    }

    [Theory]
    [InlineData("""{"op":"divide","objects":["a"],"parts":[33]}""", "out_of_range")]
    [InlineData("""{"op":"divide","objects":["a"],"parts":[0]}""", "out_of_range")]
    [InlineData("""{"op":"divide","objects":["a"],"parts":[2,2]}""", "invalid_parts")]
    [InlineData("""{"op":"divide","objects":["a"],"parts":[2],"along":[[1,0,0]]}""", "no_direction")]
    [InlineData("""{"op":"divide","objects":["thin"],"parts":[32]}""", "too_small")]
    public void WhatCannotBeIsRefused(string request, string code)
    {
        using var level = new Level();
        level.Do("""[{"op":"create_box","name":"a","min":[0,0,0],"max":[1,1,1]},{"op":"create_box","name":"thin","min":[0,2,0],"max":[1,2.01,1]}]""");
        var before = level.State();
        var result = level.Host.Editor.ExecuteJson(level.Session, request);
        Assert.Equal(code, result.Error?.Code);
        Assert.Equal(before, level.State());
    }
}
