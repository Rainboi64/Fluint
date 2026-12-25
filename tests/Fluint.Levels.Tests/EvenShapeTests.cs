//
// EvenShapeTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using SharpGLTF.Schema2;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>Blocks and holes with any number of corners that fill a rectangle: on the ground, on a wall, on a slope.</summary>
public class EvenShapeTests
{
    public static TheoryData<int> Counts => [.. Enumerable.Range(1, 12), 128];

    private static Vector3 V(float x, float y, float z)
    {
        return new Vector3(x, y, z);
    }

    // The slope goes up 3 on 4.
    private static (Vector3[] Rectangle, Vector3 Normal) Place(string where)
    {
        return where switch
        {
            "ground" => ([V(1, 0, 5), V(5, 0, 5), V(5, 0, 2), V(1, 0, 2)], Vector3.UnitY),
            "wall" => ([V(1, 1, 0), V(5, 1, 0), V(5, 4, 0), V(1, 4, 0)], Vector3.UnitZ),
            _ => ([V(0, 0, 3), V(0, 0, 0), V(3.2f, 2.4f, 0), V(3.2f, 2.4f, 3)], V(-0.6f, 0.8f, 0))
        };
    }

    // How much of its rectangle the shape covers, worked out without the code under test.
    private static double Covers(int corners)
    {
        var points = corners == 1 ? 64 : corners;
        if (corners == 2)
        {
            // Under a parabola there are two thirds, and each of the 24 lines leaves a little out.
            return 2.0 / 3 * (1 - 1.0 / (24 * 24));
        }

        if (corners == 3)
        {
            return 0.5;
        }

        var area = points / 2.0 * Math.Sin(2 * Math.PI / points);
        var turn = corners == 1 ? 0 : -Math.PI / 2 - Math.PI / points;
        var all = Enumerable.Range(0, points).Select(i => Math.SinCos(turn + 2 * Math.PI * i / points)).ToList();
        return area / ((all.Max(at => at.Cos) - all.Min(at => at.Cos)) * (all.Max(at => at.Sin) - all.Min(at => at.Sin)));
    }

    private static string Block(string where, int corners, float height)
    {
        var (points, normal) = Place(where);
        return LevelJson.Serialize(new { op = "create_prism", name = "block", points, by = normal * height, corners, material = "stone" });
    }

    private static double Sound(Level level, string name)
    {
        var report = level.Check(name);
        Assert.True(report.IsClosed);
        Assert.Empty(report.Problems);
        var solid = level.Solid(name);
        Assert.True(solid.SignedVolume() > 0);
        return report.Volume!.Value;
    }

    [Theory]
    [MemberData(nameof(Counts))]
    public void EveryCountIsAClosedBlockThatFillsTheRectangle(int corners)
    {
        foreach (var where in (string[])["ground", "wall", "slope"])
        {
            foreach (var height in (float[])[2, -2])
            {
                using var level = new Level();
                level.Do(Block(where, corners, height));
                Assert.Equal(4 * 3 * 2 * Covers(corners), Sound(level, "block"), 3);
                var solid = level.Solid("block");
                Assert.Equal(2 * corners switch { 1 => 64, 2 => 48, _ => corners }, solid.Vertices.Length);

                // Every side faces away from the middle, because all of these are convex.
                Assert.All(solid.Faces, face => Assert.True(Double3.Dot(solid.Normal(face), PolygonMath.Center(solid.Corners(face))) > 0));

                // It touches all four sides of the rectangle, and one of its own lies on the first.
                var (rectangle, _) = Place(where);
                var pose = level.Document.PoseOf(level.Document.FindByName("block")[0]);
                var (across, up) = (rectangle[1] - rectangle[0], rectangle[3] - rectangle[0]);
                var places = solid.Vertices.Select(vertex => pose.ToWorld(vertex.Position).ToVector3() - rectangle[0])
                    .Select(at => (X: Vector3.Dot(at, across) / across.LengthSquared(), Y: Vector3.Dot(at, up) / up.LengthSquared())).ToList();
                Assert.Equal((0, 1, 0, 1), (MathF.Round(places.Min(at => at.X), 4), MathF.Round(places.Max(at => at.X), 4), MathF.Round(places.Min(at => at.Y), 4), MathF.Round(places.Max(at => at.Y), 4)));
                Assert.Equal(corners < 3 ? 2 : 4, places.Count(at => at.Y < 1e-4f));
            }
        }
    }

    [Fact]
    public void FourCornersAreTheRectangle_AndThreeHaveTheirPointOpposite()
    {
        Assert.Equal([new Double2(0, 0), new Double2(1, 0), new Double2(1, 1), new Double2(0, 1)], EvenOutline.Of(4));
        Assert.Equal([new Double2(0, 0), new Double2(1, 0), new Double2(0.5, 1)], EvenOutline.Of(3));
        Assert.Equal(new Double2(0, 0.5), EvenOutline.Of(2)[0]);
        Assert.Contains(new Double2(1, 0.5), EvenOutline.Of(2));
    }

    [Theory]
    [MemberData(nameof(Counts))]
    public void TheSameShapeCanBeCutOut(int corners)
    {
        foreach (var depth in (float[])[0.5f, 1.5f])
        {
            using var level = new Level();
            level.Do("""[{"op": "create_box", "name": "floor", "min": [0,-1,0], "max": [6,0,6]}, {"op": "create_box", "name": "wall", "min": [0,0,-1], "max": [6,5,0]}]""");
            // A block that leans the way the slope does.
            level.Do("""{"op": "create_prism", "name": "ramp", "points": [[-0.8,-0.6,-1],[-0.8,-0.6,4],[4,3,4],[4,3,-1]], "by": [0.6,-0.8,0]}""");
            foreach (var (where, name, volume) in new[] { ("ground", "floor", 36.0), ("wall", "wall", 30.0), ("slope", "ramp", 30.0) })
            {
                var (points, normal) = Place(where);
                level.Do(LevelJson.Serialize(new { op = "subtract", objects = new[] { name }, points, by = normal * -depth, corners }));
                Assert.Equal(volume - 12 * Covers(corners) * Math.Min(depth, 1), Sound(level, name), 3);
            }
        }
    }

    [Theory]
    [InlineData("out_of_range", 0, "[0,0,0],[2,0,0],[2,0,2],[0,0,2]")]
    [InlineData("out_of_range", 129, "[0,0,0],[2,0,0],[2,0,2],[0,0,2]")]
    [InlineData("not_a_rectangle", 6, "[0,0,0],[2,0,0],[2,0,2]")]
    [InlineData("not_a_rectangle", 6, "[0,0,0],[2,0,0],[3,0,2],[0,0,2]")]
    public void WhatIsNoRectangleIsRefused(string code, int corners, string points)
    {
        using var level = new Level();
        Assert.Equal(code, level.Fail($$"""{"op": "create_prism", "points": [{{points}}], "by": [0, 1, 0], "corners": {{corners}}}""").Code);
        Assert.Equal("missing_parameter", level.Fail("""{"op": "subtract", "min": [0,0,0], "max": [1,1,1], "corners": 6}""").Code);
        level.Do("""{"op": "create_box", "name": "other", "min": [0,0,0], "max": [1,1,1]}""");
        Assert.Equal("missing_parameter", level.Fail("""{"op": "subtract", "with": ["other"], "corners": 6}""").Code);
    }

    [Theory]
    [MemberData(nameof(Counts))]
    public void ItCanBeExportedAndRead(int corners)
    {
        using var level = new Level();
        level.Do(Block("slope", corners, 2));
        var file = Assert.Single(level.Host.Export.Export(level.Document, "glb").Files);
        var model = ModelRoot.ReadGLB(new MemoryStream(file.Content));
        var triangles = model.LogicalMeshes.SelectMany(mesh => mesh.Primitives).Sum(part => part.GetTriangleIndices().Count());
        var points = corners switch { 1 => 64, 2 => 48, _ => corners };
        Assert.Equal(2 * (points - 2) + 2 * points, triangles);
    }

    [Fact]
    public void ShapesSayWhichParameterIsTheirCount()
    {
        using var level = new Level();
        var counts = level.Host.Editor.GetOperations().SelectMany(operation => operation.Parameters.Where(parameter => parameter.Count != null)
            .Select(parameter => $"{operation.Name}.{parameter.Name} {parameter.Count}")).ToList();
        Assert.Contains("create_cylinder.sides (3, 128)", counts);
        Assert.Contains("create_arch.segments (2, 128)", counts);
        Assert.Contains("create_stairs.steps (1, 256)", counts);
        Assert.DoesNotContain(counts, count => count.StartsWith("create_box", StringComparison.Ordinal));
    }
}
