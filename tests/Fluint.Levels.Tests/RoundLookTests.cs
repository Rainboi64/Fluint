//
// RoundLookTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>What <see cref="SolidShading" /> takes for round, and where it says that a drawing has a thin line.</summary>
public class RoundLookTests
{
    private static Solid Make(string json)
    {
        using var level = new Level();
        level.Do(json);
        return level.Solid("a");
    }

    private static string Cylinder(int sides, string more = "")
    {
        return $$"""[{"op": "create_cylinder", "name": "a", "min": [-1,-1,-1], "max": [1,1,1], "sides": {{sides}}}{{more}}]""";
    }

    [Theory]
    [InlineData(16)]
    [InlineData(24)]
    [InlineData(128)]
    public void TheSidesOfACylinderAreOneSurface(int sides)
    {
        var solid = Make(Cylinder(sides));
        var shading = SolidShading.Of(solid)!;
        Assert.Same(shading, SolidShading.Of(solid));
        Assert.Equal(sides, shading.Edges.Length); // And not the two circles.
        Assert.All(shading.Edges, edge => Assert.False(edge.IsSeam));
        Assert.Equal(2, solid.Faces.Count(face => shading.NormalsOf(face) == null));
        foreach (var face in solid.Faces)
        {
            foreach (var (corner, normal) in solid.Corners(face).Zip(shading.NormalsOf(face) ?? []))
            {
                Assert.True(Double3.Dot(new Double3(corner.X, 0, corner.Z).Normalized(), normal) > 0.999);
            }
        }
    }

    [Theory]
    [InlineData(3)]
    [InlineData(6)]
    [InlineData(12)]
    [InlineData(15)]
    public void FewSidesAreEdges(int sides)
    {
        Assert.Null(SolidShading.Of(Make(Cylinder(sides))));
    }

    [Theory]
    [InlineData("""{"op": "create_box", "name": "a", "min": [0,0,0], "max": [1,1,1]}""")]
    [InlineData("""{"op": "create_prism", "name": "a", "points": [[0,0,0], [4,0,0], [4,2,0], [2,2.2,0], [0,2,0]], "by": [0,0,3]}""")] // The ridge of a low roof.
    [InlineData("""{"op": "spin", "name": "a", "points": [[0,0,0], [4,0,0], [0,0.5,0]], "from": [0,0,0], "to": [0,1,0], "steps": 4}""")] // A low pyramid.
    [InlineData("""{"op": "spin", "name": "a", "points": [[0,0,0], [4,0,0], [0,0.5,0]], "from": [0,0,0], "to": [0,1,0], "steps": 6}""")]
    public void ABendIsNotRound(string json)
    {
        Assert.Null(SolidShading.Of(Make(json)));
    }

    [Theory]
    [InlineData("""{"op": "create_arch", "name": "a", "min": [0,0,0], "max": [2,1,1], "thickness": 0.3, "segments": 24}""", 46)]
    [InlineData("""{"op": "create_prism", "name": "a", "points": [[0,0,0], [2,0,0], [2,0,-1], [0,0,-1]], "by": [0,1,0], "corners": 1}""", 64)]
    [InlineData("""{"op": "create_prism", "name": "a", "points": [[0,0,0], [2,0,0], [2,0,-1], [0,0,-1]], "by": [0,1,0], "corners": 2}""", 46)] // The two edges of a lens stay.
    [InlineData("""{"op": "spin", "name": "a", "points": [[0,0,0], [1,0,0], [0,2,0]], "from": [0,0,0], "to": [0,1,0], "steps": 32}""", 32)]
    public void EverythingWithManySidesIsRound(string json, int soft)
    {
        var shading = SolidShading.Of(Make(json))!;
        Assert.Equal(soft, shading.Edges.Length);
        Assert.All(shading.Edges, edge => Assert.False(edge.IsSeam));
    }

    [Fact]
    public void AHoleInACylinderLeavesItRound()
    {
        var solid = Make(Cylinder(32, """, {"op": "subtract", "objects": ["a"], "min": [-0.4,-0.4,-2], "max": [0.4,0.4,2]}"""));
        var shading = SolidShading.Of(solid)!;
        foreach (var edge in solid.Topology.Edges)
        {
            var (from, to) = (solid.Position(edge.A), solid.Position(edge.B));
            var isStripe = Math.Abs(from.Y - to.Y) > 0.1 && Math.Abs(from.X) > 0.41;
            if (isStripe)
            {
                Assert.True(shading.IsSoft(edge));
            }
        }
    }

    // A plate with round ends: 1 metre straight, then half a circle with a radius of 0.5.
    [Fact]
    public void WhereACurveEndsAtAFlatSideThereIsASeam()
    {
        var points = Enumerable.Range(0, 13).Select(i => (1 + 0.5 * Math.Sin(Math.PI * i / 12), 0.5 - 0.5 * Math.Cos(Math.PI * i / 12)))
            .Concat(Enumerable.Range(0, 13).Select(i => (-0.5 * Math.Sin(Math.PI * i / 12), 0.5 + 0.5 * Math.Cos(Math.PI * i / 12))));
        var solid = Make($$"""{"op": "create_prism", "name": "a", "points": {{LevelJson.Serialize(points.Select(point => new Vector3((float)point.Item1, (float)point.Item2, 0)))}}, "by": [0,0,3]}""");
        var shading = SolidShading.Of(solid)!;
        Assert.Equal(26, shading.Edges.Length);
        Assert.Equal(4, shading.Edges.Count(edge => edge.IsSeam));
        Assert.All(shading.Edges.Where(edge => edge.IsSeam), edge => Assert.InRange(edge.Room, 0.95, 1.05)); // From one end of the half circle to the other.
        foreach (var face in solid.Faces)
        {
            foreach (var (corner, normal) in solid.Corners(face).Zip(shading.NormalsOf(face) ?? []))
            {
                if (Math.Abs(Math.Abs(corner.X) - 0.5) < 1e-4) // The middle of the solid is at 0.
                {
                    Assert.True(Math.Abs(normal.Y) > 0.9999); // It looks where the flat side does.
                }
            }
        }
    }

    [Fact]
    public void ARoundedBlockHasSeams_AndAPillAndABallHaveNone()
    {
        const int steps = 6;
        using var level = new Level();
        level.Do($$"""[{"op": "create_box", "name": "a", "min": [0,0,0], "max": [2,2,2]}, {"op": "round_edges", "object": "a", "size": 0.3, "steps": {{steps}}}]""");
        var shading = SolidShading.Of(level.Solid("a"))!;

        // Four around each of six flat faces, and three curves around each of eight corners.
        Assert.Equal(6 * 4 + 8 * 3 * steps, shading.Edges.Count(edge => edge.IsSeam));
        Assert.All(shading.Edges.Where(edge => edge.IsSeam), edge => Assert.InRange(edge.Room, 0.1, 0.5));
        Assert.Equal(level.Solid("a").Topology.Edges.Length, shading.Edges.Length);
        foreach (var edge in level.Solid("a").Topology.Edges)
        {
            Assert.True(shading.IsSoft(edge));
        }

        level.Do("""[{"op": "create_box", "name": "pill", "min": [0,0,0], "max": [3,1,1]}, {"op": "round_edges", "object": "pill", "size": 0.5, "steps": 8}, {"op": "create_box", "name": "ball", "min": [0,0,0], "max": [1,1,1]}, {"op": "round_edges", "object": "ball", "size": 0.5, "steps": 8}]""");
        Assert.All(SolidShading.Of(level.Solid("pill"))!.Edges, edge => Assert.False(edge.IsSeam));
        Assert.All(SolidShading.Of(level.Solid("ball"))!.Edges, edge => Assert.False(edge.IsSeam));
    }

    [Fact]
    public void TheRoundRimOfACylinderHasOneCircle()
    {
        var solid = Make(Cylinder(32, """, {"op": "round_edges", "object": "a", "faces": "up", "size": 0.2, "steps": 5}"""));
        var seams = SolidShading.Of(solid)!.Edges.Where(edge => edge.IsSeam).Select(edge => solid.Topology.Edges[edge.Number]).ToList();
        Assert.Equal(32, seams.Count); // Around the flat top. The rim goes on into the sides.
        Assert.All(seams, edge => Assert.Equal(1, solid.Position(edge.A).Y, 3));
    }

    [Fact]
    public void RoundingAllOfACylinderMeansItsRims()
    {
        var solid = Make(Cylinder(32));
        Assert.Equal(64, RoundEdgesRequest.EdgesOf(solid, [], []).Count);
    }

    // Flat views of level-picture have no light. In the middle of the front of a block there is only the grid, and with round edges a seam on the left and one on the right.
    [Fact]
    public void AFlatPictureShowsSeams()
    {
        var (sharp, round) = (LinesIn(""), LinesIn(""", {"op": "round_edges", "object": "a", "size": 0.35, "steps": 6}"""));
        Assert.Equal(2, round.Except(sharp).Count(x => !round.Contains(x - 1)));
        Assert.Empty(sharp.Except(round));

        static List<int> LinesIn(string more)
        {
            using var level = new Level();
            level.Do($$"""[{"op": "create_box", "name": "a", "min": [0,0,0], "max": [2,2,2], "material": "red"}{{more}}]""");
            var image = level.Host.Renderer.Render(level.Document, new LevelViewOptions { View = LevelView.Front, Width = 240, Height = 240, Labels = LevelLabels.None });
            var row = Enumerable.Range(40, 160).Select(x => image.Pixels[(115 * image.Width + x) * 4]).ToList();
            return [.. Enumerable.Range(0, row.Count).Where(x => row[x] < row.Max() - 4)];
        }
    }
}
