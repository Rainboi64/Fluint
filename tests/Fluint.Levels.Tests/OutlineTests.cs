//
// OutlineTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using SharpGLTF.Schema2;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>Blocks and holes from an outline that somebody drew, also ones that go in and out.</summary>
public class OutlineTests
{
    // An L that covers 12 square metres of a square with sides of 4 m.
    private static readonly Vector3[] L = [V(0, 0, 0), V(4, 0, 0), V(4, 0, 2), V(2, 0, 2), V(2, 0, 4), V(0, 0, 4)];

    private static Vector3 V(float x, float y, float z)
    {
        return new Vector3(x, y, z);
    }

    private static string Prism(IEnumerable<Vector3> points, Vector3 by, string name = "block")
    {
        return LevelJson.Serialize(new { op = "create_prism", name, points, by, material = "stone" });
    }

    private static string Hole(IEnumerable<Vector3> points, Vector3 by, string from = "block")
    {
        return LevelJson.Serialize(new { op = "subtract", objects = new[] { from }, points, by, material = "cut" });
    }

    private static Level Box(float x, float y, float z)
    {
        var level = new Level();
        level.Do(LevelJson.Serialize(new { op = "create_box", name = "block", min = V(0, 0, 0), max = V(x, y, z), material = "stone" }));
        return level;
    }

    private static double Sound(Level level, string name = "block")
    {
        var report = level.Check(name);
        Assert.True(report.IsClosed);
        Assert.Empty(report.Problems);
        return report.Volume!.Value;
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, -2)]
    [InlineData(true, -2)]
    public void AConcaveOutlineBecomesABlock_WhicheverWayItWasDrawnAndPulled(bool reversed, float height)
    {
        using var level = new Level();
        level.Do(Prism(reversed ? L.Reverse() : L, V(0, height, 0)));
        Assert.Equal(24, Sound(level), 4);
        var solid = level.Solid("block");
        Assert.Equal(8, solid.Faces.Length);
        Assert.Equal(12, solid.Vertices.Length);
        Assert.True(solid.SignedVolume() > 0);
        Assert.Equal(height > 0 ? 0 : -2, level.Document.BoundsOf(level.Document.FindByName("block")[0])!.Value.Min.Y, 4);
    }

    [Fact]
    public void AnOutlineOnASlopeAndOnAWall()
    {
        using var level = new Level();
        level.Do(Prism([V(0, 0, 0), V(0, 3, 0), V(2, 3, 0), V(1, 2, 0)], V(0, 0, 0.5f), "sign"));
        Assert.Equal(2.5 * 0.5, Sound(level, "sign"), 4);
        level.Do(Prism([V(0, 0, 0), V(2, 2, 0), V(2, 2, 3), V(0, 0, 3)], V(-1, 1, 0), "ramp"));
        Assert.Equal(12, Sound(level, "ramp"), 4);
    }

    [Fact]
    public void PointsThatSayNothingAreLeftOut()
    {
        using var level = new Level();
        level.Do(Prism([V(0, 0, 0), V(1, 0, 0), V(1, 0, 0), V(2, 0, 0), V(4, 0, 0), V(4, 0, 4), V(0, 0, 4), V(0, 0, 2), V(0, 0, 0)], V(0, 1, 0)));
        Assert.Equal(16, Sound(level), 4);
        Assert.Equal(8, level.Solid("block").Vertices.Length);
    }

    [Theory]
    [InlineData("no_area", "[0,0,0],[2,0,0],[5,0,0]")]
    [InlineData("no_area", "[0,0,0],[2,0,0]")]
    [InlineData("no_area", "")]
    [InlineData("crosses_itself", "[0,0,0],[2,0,2],[2,0,0],[0,0,2]")]
    [InlineData("crosses_itself", "[0,0,0],[4,0,0],[4,0,3],[1,0,3],[1,0,-1],[0,0,-1]")]
    [InlineData("crosses_itself", "[0,0,0],[4,0,0],[4,0,2],[2,0,0],[0,0,2]")]
    [InlineData("crosses_itself", "[0,0,0],[4,0,0],[4,0,2],[6,0,2],[4,0,2],[0,0,2]")]
    [InlineData("not_flat", "[0,0,0],[2,0,0],[2,1,2],[0,0,2]")]
    public void WhatEnclosesNothingIsRefused(string code, string points)
    {
        using var level = new Level();
        Assert.Equal(code, level.Fail($$"""{"op": "create_prism", "points": [{{points}}], "by": [0, 1, 0]}""").Code);
        Assert.Equal(code, level.Fail($$"""{"op": "subtract", "points": [{{points}}], "by": [0, 1, 0]}""").Code);
    }

    [Fact]
    public void PullingWithinThePlaneIsRefused_AndSoIsHalfAHole()
    {
        using var level = Box(4, 1, 4);
        Assert.Equal("invalid_size", level.Fail(Prism(L, V(1, 0, 0), "other")).Code);
        Assert.Equal("missing_parameter", level.Fail("""{"op": "subtract", "min": [0, 0, 0]}""").Code);
        Assert.Equal("missing_parameter", level.Fail("""{"op": "subtract", "points": [[0,1,0],[1,1,0],[1,1,1]]}""").Code);
        Assert.Equal("missing_parameter", level.Fail("""{"op": "subtract", "min": [0,0,0], "max": [1,1,1], "points": [[0,1,0],[1,1,0],[1,1,1]], "by": [0,-1,0]}""").Code);
        Assert.Equal("misses", level.Fail(Hole(L.Select(point => point + V(9, 1, 0)), V(0, -1, 0))).Code);
    }

    [Theory]
    [InlineData(0.5f, false)]
    [InlineData(0.5f, true)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(3, false)]
    public void AConcavePocket_OrRightThrough(float depth, bool reversed)
    {
        using var level = Box(6, 1, 6);
        var outline = L.Select(point => point + V(1, 1, 1));
        level.Do(Hole(reversed ? outline.Reverse() : outline, V(0, -depth, 0)));
        Assert.Single(level.Document.Objects());
        Assert.Equal(36 - 12 * Math.Min(depth, 1), Sound(level), 4);

        // One wall for each line, and one floor, whatever parts it was cut in.
        var solid = level.Solid("block");
        Assert.Equal(6 + 6 + (depth < 1 ? 1 : 0), solid.Faces.Length);
        Assert.Equal(8 + 12, solid.Vertices.Length);
        Assert.Equal(depth < 1 ? 7 : 6, solid.Faces.Count(face => face.Material == "cut"));
    }

    [Theory]
    [InlineData(0.5f)]
    [InlineData(1)]
    public void ANotchAtTheEdge_WhereSingleCornersTouchTheSides(float depth)
    {
        // Cut triangle by triangle, there would be a moment when only a line holds two parts together.
        using var level = Box(4, 1, 4);
        level.Do(Hole(L.Select(point => point + V(0, 1, 0)), V(0, -depth, 0)));
        Assert.Equal(16 - 12 * depth, Sound(level), 4);
        Assert.Equal(depth < 1 ? 9 : 6, level.Solid("block").Faces.Length);
    }

    [Fact]
    public void AZWithWallsInOnePlaneThatFaceOppositeWays()
    {
        using var level = Box(6, 1, 4);
        Vector3[] z = [V(1, 1, 1), V(3, 1, 1), V(3, 1, 2), V(5, 1, 2), V(5, 1, 3), V(2, 1, 3), V(2, 1, 2), V(1, 1, 2)];
        level.Do(Hole(z, V(0, -0.5f, 0)));
        Assert.Equal(24 - 2.5, Sound(level), 4);
        Assert.Equal(6 + 8 + 1, level.Solid("block").Faces.Length);
    }

    [Fact]
    public void ACurvedHole_AndSeveralInTheSameBlock()
    {
        using var level = Box(10, 2, 10);
        // A crescent: a half circle with a flatter one taken out.
        var outer = Enumerable.Range(0, 13).Select(i => V(5 + 3 * MathF.Cos(i * MathF.PI / 12), 2, 5 + 3 * MathF.Sin(i * MathF.PI / 12)));
        var inner = Enumerable.Range(1, 11).Select(i => V(5 - 3 * MathF.Cos(i * MathF.PI / 12), 2, 5 + 1.5f * MathF.Sin(i * MathF.PI / 12)));
        Vector3[] crescent = [.. outer, .. inner];
        level.Do(Hole(crescent, V(0, -1, 0)));
        var first = Sound(level);
        Assert.InRange(200 - first, 6, 8);
        Assert.Equal(6 + crescent.Length + 1, level.Solid("block").Faces.Length);
        level.Do(Hole(L.Select(point => point * 0.5f + V(0.5f, 2, 0.5f)), V(0, -2, 0)));
        Assert.Equal(first - 6, Sound(level), 3);
        // And across the first one, floor and all.
        level.Do(Hole([V(4, 2, 4), V(6, 2, 4), V(6, 2, 9), V(5, 2, 8.5f), V(4, 2, 9)], V(0, -1.5f, 0)));
        Assert.True(Sound(level) < first - 6 - 4);
    }

    [Fact]
    public void AHoleInAWallThatIsTurnedAndASlope()
    {
        using var level = Box(6, 3, 0.5f);
        level.Do("""{"op": "rotate", "objects": ["block"], "axis": "y", "degrees": 30}""");
        var solid = level.Solid("block");
        var pose = level.Document.PoseOf(level.Document.FindByName("block")[0]);
        var face = solid.Faces.Single(face => solid.Normal(face).Z > 0.9);
        var middle = PolygonMath.Center(solid.Corners(face));
        Vector3 At(double x, double y) => pose.ToWorld(middle + new Double3(x, y, 0)).ToVector3();
        var into = pose.DirectionToWorld(new Double3(0, 0, -0.5)).ToVector3();
        level.Do(Hole([At(-1, -1), At(1, -1), At(1, 1), At(0, 0), At(-1, 1)], into));
        Assert.Equal(9 - 3 * 0.5, Sound(level), 4);

        level.Do("""{"op": "create_wedge", "name": "wedge", "min": [20,0,0], "max": [24,3,4], "rises": "east"}""");
        // The slope goes up 3 on 4, so its normal is (-3, 4, 0) / 5.
        Vector3 On(float along, float z) => V(20 + along * 0.8f, along * 0.6f, z);
        level.Do(Hole([On(1, 1), On(4, 1), On(4, 2), On(2, 2), On(2, 3), On(1, 3)], V(0.6f, -0.8f, 0) * 0.5f, "wedge"));
        Assert.Equal(24 - 4 * 0.5, Sound(level, "wedge"), 3);
    }

    [Fact]
    public void EverythingElseCanDealWithIt()
    {
        using var level = new Level();
        level.Do(Prism(L, V(0, 1, 0)));
        level.Do(Hole([V(0.5f, 1, 0.5f), V(3, 1, 0.5f), V(3, 1, 1), V(1, 1, 1), V(1, 1, 3), V(0.5f, 1, 3)], V(0, -1, 0)));
        const double area = 12 - 1.25 - 1;
        Assert.Equal(area, Sound(level), 4);
        Assert.Empty(level.Host.Packet.GetSingleton<ILevelChecker>().Check(level.Document).Findings);

        // What is seen from above has the area that is left.
        var solid = level.Solid("block");
        var top = solid.Faces.Single(face => solid.Normal(face).Y > 0.9);
        var corners = PolygonMath.Flatten(solid.Corners(top), solid.Normal(top));
        var triangles = level.Host.Packet.GetSingleton<ISolidTriangulator>().Triangulate(solid, top).Chunk(3)
            .Select(three => Double2.Turn(corners[three[0]], corners[three[1]], corners[three[2]]) / 2).ToList();
        Assert.All(triangles, one => Assert.True(one > 0));
        Assert.Equal(area, triangles.Sum(), 4);

        // A file for other programs, with every triangle there once and facing outwards.
        var model = ModelRoot.ReadGLB(new MemoryStream(Assert.Single(level.Host.Export.Export(level.Document, "glb").Files).Content));
        var volume = 0.0;
        foreach (var primitive in Assert.Single(model.LogicalMeshes).Primitives)
        {
            var places = primitive.GetVertexAccessor("POSITION").AsVector3Array();
            foreach (var (a, b, c) in primitive.GetTriangleIndices())
            {
                volume += System.Numerics.Vector3.Dot(places[a], System.Numerics.Vector3.Cross(places[b], places[c])) / 6.0;
            }
        }

        Assert.Equal(area, volume, 3);

        // A picture from above: the ground is seen through the hole and beside the block.
        var camera = new LevelViewOptions { View = LevelView.Perspective, Width = 400, Height = 400, CameraPosition = V(2, 12, 2.1f), CameraTarget = V(2, 0, 2), Labels = LevelLabels.None };
        var picture = level.Host.Renderer.Render(level.Document, camera);
        var whole = new Level(level.Host, level.Host.Documents.Create());
        whole.Do(Prism(L, V(0, 1, 0)));
        var other = whole.Host.Renderer.Render(whole.Document, camera);
        var different = Enumerable.Range(0, picture.Pixels.Length / 4).Count(i => !picture.Pixels.AsSpan(i * 4, 4).SequenceEqual(other.Pixels.AsSpan(i * 4, 4)));
        Assert.InRange(different, 1000, 40000);

        // And it comes back from its file.
        var path = $"outline-{Guid.NewGuid():N}.level";
        level.Host.Documents.Save(level.Document, path);
        Assert.Equal(level.State(), Level.State(level.Host.Documents.Open(path)));
    }

    [Fact]
    public void UndoAndRedoGiveExactlyTheSame()
    {
        using var level = Box(6, 1, 6);
        var before = level.State();
        level.Do(Hole(L.Select(point => point + V(1, 1, 1)), V(0, -0.5f, 0)));
        var after = level.State();
        level.Host.Editor.Undo(level.Session);
        Assert.Equal(before, level.State());
        level.Host.Editor.Redo(level.Session);
        Assert.Equal(after, level.State());
    }

    [Fact]
    public void RandomOutlinesInARandomBlock()
    {
        var random = new Random(7);
        var cut = 0;
        for (var round = 0; round < 150; round++)
        {
            using var level = Box(8, 2, 8);
            for (var hole = 0; hole < 2; hole++)
            {
                // Corners on the grid around a middle, which is what a person draws. Some reach the side of the block.
                var count = random.Next(3, 12);
                var (x, z) = (hole == 0 ? 2 : 6, random.Next(2, 7));
                var points = Enumerable.Range(0, count).Select(i =>
                {
                    var (sin, cos) = Math.SinCos(i * Math.Tau / count);
                    var reach = 0.5 + random.NextDouble() * 1.5;
                    return V((float)Math.Round((x + cos * reach) * 4) / 4, 2, (float)Math.Round((z + sin * reach) * 4) / 4);
                }).ToArray();
                var depth = random.Next(1, 9) * 0.25f;
                var before = level.Check("block").Volume!.Value;
                var result = level.Host.Editor.ExecuteJson(level.Session, Hole(points, V(0, -depth, 0)));
                if (!result.Ok)
                {
                    // Rounded to the grid, some touch themselves or the neighbour in a corner.
                    Assert.True(result.Error!.Code is "crosses_itself" or "no_area" || result.Error.Message.Contains("nothing but a line"), $"{round}: {result.Error.Code} {result.Error.Message}");
                    continue;
                }

                cut++;
                Assert.Equal(before - Math.Abs(PolygonMath.SignedArea([.. points.Select(point => new Double2(point.X, point.Z))])) * depth, Sound(level), 1e-3);
            }
        }

        Assert.True(cut > 200, $"Only {cut} of 300 could be cut.");
    }
}
