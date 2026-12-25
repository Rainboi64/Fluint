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

    [Theory]
    [InlineData("""{"op": "create_cylinder", "name": "a", "min": [1,0,0], "max": [3,3,2], "sides": 32}""")]
    [InlineData("""{"op": "create_box", "name": "a", "min": [1,0,0], "max": [3,2,2]}, {"op": "round_edges", "object": "a", "size": 0.3, "steps": 6}""")]
    [InlineData("""{"op": "create_arch", "name": "a", "min": [1,0,0], "max": [4,2,1], "thickness": 0.3, "segments": 24}""")]
    public void BehindAMirrorTheSameIsRound(string make)
    {
        using var level = new Level();
        level.Do($$"""[{{make}}, {"op": "repeat", "objects": ["a"], "kind": "mirror", "at": [0,0,0], "axis": [1,0.5,0.2], "name": "all"}]""");
        var solid = level.Solid("a");
        var mirrored = Assert.Single(level.Document.Repeats.Of(level.Document.FindByName("all").Single())!.Shape).Solid!;
        Assert.NotSame(solid, mirrored);
        var (shading, other) = (SolidShading.Of(solid)!, SolidShading.Of(mirrored)!);
        Assert.Equal(shading.Edges.Select(edge => Math.Round(edge.Room, 3)).Order(), other.Edges.Select(edge => Math.Round(edge.Room, 3)).Order());
        foreach (var face in mirrored.Faces)
        {
            var normals = other.NormalsOf(face);
            Assert.Equal(shading.NormalsOf(solid.Face(face.Id)) == null, normals == null);
            Assert.All(normals ?? [], normal => Assert.True(Double3.Dot(normal, mirrored.Normal(face)) > 0.7)); // Outwards.
        }
    }

    // ClearHoles writes the walls of the first ones down, and the last one is cut out of the side by the combiner.
    [Fact]
    public void TheWallsOfRepeatedHolesAreRound()
    {
        const int sides = 24;
        using var level = new Level();
        var points = Enumerable.Range(0, sides).Select(i => new Vector3(1 + 0.4f * MathF.Cos(i * MathF.Tau / sides), 1, 1 + 0.4f * MathF.Sin(i * MathF.Tau / sides)));
        level.Do("""{"op": "create_box", "name": "a", "min": [0,0,0], "max": [7,1,2]}""");
        level.Do(LevelJson.Serialize(new { op = "subtract", objects = new[] { "a" }, points, by = new Vector3(0, -2, 0), material = "cut" }));
        var wall = level.Solid("a").Faces.First(face => face.Material == "cut").Id;
        level.Do(LevelJson.Serialize(new { op = "repeat_holes", @object = "a", faces = new[] { wall }, kind = "row", count = 4, step = new Vector3(2, 0, 0) }));
        var solid = level.Solid("a");
        var shading = SolidShading.Of(solid)!;
        Assert.All(shading.Edges, edge => Assert.False(edge.IsSeam));
        Assert.All(solid.Faces, face => Assert.Equal(face.Material == "cut", shading.NormalsOf(face) != null));
        var stripes = solid.Topology.Edges.Where(edge => Math.Abs(solid.Position(edge.A).Y - solid.Position(edge.B).Y) > 0.9 && Math.Abs(solid.Position(edge.A).Z) < 0.9
            && Math.Abs(solid.Position(edge.A).X) < 3.49).ToList();
        Assert.InRange(stripes.Count, 3 * sides + 10, 4 * sides);
        Assert.All(stripes, edge => Assert.True(shading.IsSoft(edge)));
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
