//
// SubtractTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Globalization;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using SharpGLTF.Schema2;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>Holes in solids: the solid stays one object, and everything else can deal with faces that have holes.</summary>
public class SubtractTests
{
    private const double WallVolume = 6 * 3 * 0.2;

    private static Level Wall(params string[] cuts)
    {
        var level = new Level();
        level.Do("""{"op": "create_box", "name": "wall", "min": [0, 0, 0], "max": [6, 3, 0.2], "material": "plaster"}""");
        foreach (var cut in cuts)
        {
            level.Do(cut);
        }

        return level;
    }

    private static string Hole(double x0, double y0, double x1, double y1)
    {
        return string.Create(CultureInfo.InvariantCulture,
            $$"""{"op": "subtract", "objects": ["wall"], "min": [{{x0}}, {{y0}}, -1], "max": [{{x1}}, {{y1}}, 1], "material": "jamb"}""");
    }

    private static readonly string[] DoorAndTwoWindows = [Hole(1, 0, 2, 2.1), Hole(2.5, 1, 3.5, 2), Hole(4, 1, 5.5, 2)];

    [Fact]
    public void ABentFaceIsCutAlongItsCrease()
    {
        using var level = new Level();
        level.Do("""{"op": "create_box", "name": "box", "min": [0,0,0], "max": [4,2,2]}""");
        var corner = level.Info("box").Vertices!.Single(pair => pair.Value is { X: 4, Y: 2, Z: 2 }).Key;
        level.Do($$"""{"op": "move_elements", "object": "box", "vertices": [{{corner}}], "by": [0, 1, 0]}""");
        var before = level.Check("box").Volume!.Value;
        level.Do("""{"op": "subtract", "objects": ["box"], "min": [1,1,0.5], "max": [2,9,1.5]}""");
        Assert.Empty(level.Check("box").Problems);

        // A cube of 1 m, and a corner of it is higher where the top goes up: a pyramid over a triangle of 0.25 m2, 0.25 m high.
        Assert.Equal(before - 1 - 0.25 * 0.25 / 3, level.Check("box").Volume!.Value, 4);
        Assert.Equal(6 + 5, level.Solid("box").Faces.Length);
        level.Do("""{"op": "triangulate_faces", "object": "box"}""");
        Assert.Empty(level.Check("box").Problems);
    }

    [Fact]
    public void AWallWithADoorAndTwoWindowsStaysOneObject()
    {
        using var level = Wall(DoorAndTwoWindows);
        Assert.Single(level.Document.Objects());
        var report = level.Check("wall");
        Assert.True(report.IsClosed);
        Assert.Empty(report.Problems);
        Assert.Equal(WallVolume - 0.2 * (2.1 + 1 + 1.5), report.Volume!.Value, 4);

        // 4 sides, top, the floor on both sides of the door, 3 around the door, 4 around each window.
        var solid = level.Solid("wall");
        Assert.Equal(6 + 1 + 3 + 8, solid.Faces.Length);
        Assert.Equal(8 + 8 + 16, solid.Vertices.Length); // No leftovers on the edges the saw went through.
        Assert.Equal(11, solid.Faces.Count(face => face.Material == "jamb"));
        Assert.Equal(2, solid.Faces.Count(face => solid.Loops(face).Length == 3));
    }

    [Fact]
    public void FacesTheHoleDoesNotTouchAreLeftAsTheyWere()
    {
        using var level = Wall();
        var before = level.Solid("wall");
        level.Do(Hole(2.5, 1, 3.5, 2));
        var after = level.Solid("wall");
        Assert.Equal(before.Vertices, after.Vertices.Take(before.Vertices.Length));
        Assert.Equal(4, before.Faces.Count(face => after.Faces.Contains(face)));
        Assert.All(before.Faces, face => Assert.Equal(face.Material, after.Face(face.Id).Material));
    }

    [Fact]
    public void AHoleThatDoesNotGoThroughIsANiche()
    {
        using var level = Wall("""{"op": "subtract", "min": [2, 1, 0.1], "max": [3, 2, 1]}""");
        Assert.Empty(level.Check("wall").Problems);
        Assert.Equal(WallVolume - 0.1, level.Check("wall").Volume!.Value, 4);
        Assert.Equal(11, level.Solid("wall").Faces.Length);
    }

    [Fact]
    public void AHoleInTheMiddleIsAHollowSpace()
    {
        using var level = Wall("""{"op": "subtract", "min": [2, 1, 0.05], "max": [3, 2, 0.15]}""");
        Assert.Empty(level.Check("wall").Problems);
        Assert.Equal(WallVolume - 0.1, level.Check("wall").Volume!.Value, 4);
        Assert.Equal(2, level.Solid("wall").Topology.Shells.Length);

        // Cutting the wall in two leaves the hollow space where it was, in the larger part.
        var result = level.Do(Hole(4, -1, 4.5, 4));
        Assert.Equal(2, level.Document.Objects().Count());
        Assert.Equal(2, level.Solid("wall").Topology.Shells.Length);
        Assert.Contains("wall.part-2", Assert.Single(result.Warnings));
        Assert.Equal(1.5 * 3 * 0.2, level.Check("wall.part-2").Volume!.Value, 4);
    }

    [Fact]
    public void OverlappingAndAdjoiningHolesBecomeOneOpening()
    {
        using var level = Wall(Hole(1, 0, 2, 2), Hole(1.5, 1, 3, 2.5), Hole(3, 1, 4, 2.5));
        Assert.Single(level.Document.Objects());
        Assert.Empty(level.Check("wall").Problems);
        Assert.Equal(WallVolume - 0.2 * (2 + 1.5 * 1.5 - 0.5 + 1.5), level.Check("wall").Volume!.Value, 4);
        level.Do(Hole(0.5, 0, 4.5, 2.75)); // Takes all of it.
        Assert.Equal(8 + 4 + 4, level.Solid("wall").Vertices.Length);
        Assert.Equal(WallVolume - 0.2 * 4 * 2.75, level.Check("wall").Volume!.Value, 4);
    }

    [Fact]
    public void ACutThatSeparatesSaysSoAndKeepsTheNameOnTheLargestPart()
    {
        using var level = new Level();
        level.Do("""[{"op": "create_box", "name": "house.wall", "min": [0, 0, 0], "max": [6, 3, 0.2]}, {"op": "group", "name": "house", "objects": ["house.wall"]}]""");
        var result = level.Do("""{"op": "subtract", "min": [1, -1, -1], "max": [2, 4, 1]}""");
        Assert.Contains("2 separate parts", Assert.Single(result.Warnings));
        Assert.Equal(4 * 3 * 0.2, level.Check("house.wall").Volume!.Value, 4);
        Assert.Equal(1 * 3 * 0.2, level.Check("house.wall.part-2").Volume!.Value, 4);
        Assert.Equal(2, level.Document.AllMembersOf(Assert.Single(level.Document.FindByName("house"))).Count());
    }

    [Fact]
    public void HolesThatTouchInALineAreRefusedAndNothingChanges()
    {
        using var level = Wall(Hole(1, 1, 2, 2));
        var error = level.Fail(Hole(2, 2, 3, 2.5));
        Assert.Equal("cannot_cut", error.Code);
        Assert.Contains("wall", error.Message);
        level.Do(Hole(2.1, 2, 3, 2.5));
    }

    [Theory]
    [InlineData("""{"op": "subtract", "min": [-1, -1, -1], "max": [1, 4, 1]}""")]
    [InlineData("""{"op": "clip", "objects": ["wall"], "point": [1, 0, 0], "normal": [1, 0, 0], "keep": "front"}""")]
    [InlineData("""{"op": "clip", "objects": ["wall"], "point": [1, 0, 0], "normal": [1, 0, 0]}""")]
    public void PositionAndBoundsAgreeAfterACut(string cut)
    {
        using var level = Wall("""{"op": "set_uv", "objects": ["wall"], "space": "object", "scale": [2, 3], "rotation": 30, "offset": [0.2, 0.1]}""");
        var (uBefore, vBefore) = TextureAt(level, new Double3(4, 1, 0));
        level.Do(cut);
        var info = level.Info("wall");
        Assert.Equal(info.Bounds!.Value.Center, info.Position);
        Assert.Equal(3.5f, info.Position!.Value.X, 4);

        // The texture has not slipped, although it is fixed to the object and the object's origin moved.
        var (u, v) = TextureAt(level, new Double3(4, 1, 0));
        Assert.Equal((uBefore, vBefore), (Math.Round(u, 4), Math.Round(v, 4)));
        return;

        static (double, double) TextureAt(Level level, Double3 point)
        {
            var entity = Assert.Single(level.Document.FindByName("wall"));
            var solid = level.Solid("wall");
            var pose = level.Document.PoseOf(entity);
            var face = solid.Faces.First(face => solid.Normal(face).Z < -0.9);
            var (u, v) = face.Mapping.Project(pose.ToLocal(point), solid.Normal(face), pose);
            return (Math.Round(u, 4), Math.Round(v, 4));
        }
    }

    [Fact]
    public void EditingFacesWithHolesWorks()
    {
        using var level = Wall(DoorAndTwoWindows);
        var solid = level.Solid("wall");
        var south = solid.Faces.First(face => solid.Normal(face).Z > 0.9);
        var opening = 0.2 * (2.1 + 1 + 1.5);

        level.Do($$"""{"op": "extrude_faces", "object": "wall", "faces": {{south.Id}}, "distance": 0.1}""");
        Assert.Empty(level.Check("wall").Problems);
        Assert.Equal((WallVolume - opening) * 1.5, level.Check("wall").Volume!.Value, 4);

        level.Do($$"""{"op": "inset_faces", "object": "wall", "faces": {{south.Id}}, "distance": 0.1}""");
        Assert.Empty(level.Check("wall").Problems);
        Assert.Equal((WallVolume - opening) * 1.5, level.Check("wall").Volume!.Value, 4);
        Assert.Equal(3, level.Solid("wall").Loops(level.Solid("wall").Face(south.Id)).Length);
        Assert.Equal("too_wide", level.Fail($$"""{"op": "inset_faces", "object": "wall", "faces": {{south.Id}}, "distance": 0.3}""").Code);

        level.Do("""{"op": "clip", "objects": ["wall"], "point": [3, 1.5, 0], "normal": [0.3, 1, 0.2]}""");
        Assert.All(level.Document.Objects(), entity => Assert.Empty(level.Check(level.Document.NameOf(entity)).Problems));
        Assert.Equal((WallVolume - opening) * 1.5,
            level.Document.Objects().Sum(entity => level.Check(level.Document.NameOf(entity)).Volume!.Value), 4);
    }

    [Fact]
    public void AWindowCanBeMovedAcrossItsFaceButNotOutOfIt()
    {
        using var level = Wall(Hole(2, 1, 3, 2));
        var window = Around(level, new Vector3(2, 1, 0), new Vector3(3, 2, 0.2f));
        level.Do($$"""{"op": "move_elements", "object": "wall", "vertices": [{{window}}], "by": [2.5, 0.5, 0]}""");
        Assert.Empty(level.Check("wall").Problems);
        Assert.Equal(WallVolume - 0.2, level.Check("wall").Volume!.Value, 4);
        AssertDrawnRight(level.Host, level.Solid("wall"));

        Assert.Equal("crosses_itself", level.Fail($$"""{"op": "move_elements", "object": "wall", "vertices": [{{window}}], "by": [5, 0, 0]}""").Code);
    }

    [Fact]
    public void MergingAWindowsCornersClosesOrReshapesIt()
    {
        using var level = Wall(Hole(1, 1, 2, 2), Hole(3, 1, 4, 2));
        var solid = level.Solid("wall");
        var info = level.Info("wall");
        foreach (var z in (float[])[0, 0.2f])
        {
            var top = info.Vertices!.Where(pair => Math.Abs(pair.Value.Z - z) < 1e-4 && Math.Abs(pair.Value.Y - 2) < 1e-4 && pair.Value.X > 2.9).Select(pair => pair.Key).ToList();
            level.Do($$"""{"op": "merge_vertices", "object": "wall", "vertices": [{{string.Join(",", top)}}]}""");
        }

        Assert.Empty(level.Check("wall").Problems);
        Assert.Equal(WallVolume - 0.2 - 0.1, level.Check("wall").Volume!.Value, 4); // One square and one triangle.
        Assert.Equal(2, level.Solid("wall").Faces.Count(face => level.Solid("wall").Loops(face).Length == 3));
        Assert.NotEqual(solid, level.Solid("wall"));
    }

    [Fact]
    public void ExportedWallsHaveTheirHoles()
    {
        using var level = Wall(DoorAndTwoWindows);
        var model = ModelRoot.ReadGLB(new MemoryStream(Assert.Single(level.Host.Export.Export(level.Document, "glb").Files).Content));
        var area = model.LogicalMeshes.SelectMany(mesh => mesh.Primitives).SelectMany(primitive =>
        {
            var points = primitive.GetVertexAccessor("POSITION").AsVector3Array();
            return primitive.GetTriangleIndices().Select(triangle => System.Numerics.Vector3.Cross(
                points[triangle.B] - points[triangle.A], points[triangle.C] - points[triangle.A]).Length() / 2);
        }).Sum();
        var open = 2.1 + 1 + 1.5;
        Assert.Equal(2 * (18 - open) + 0.2 * (6 + 5 + 2 * 3 + 2 * 2.1 + 1 + 4 + 5), area, 3);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RepeatedAndOverlappingCutsLeaveExactlyWhatIsOutsideOfAllOfThem(int seed)
    {
        using var level = Wall();
        var random = new Random(seed);
        var size = new Vector3(6, 3, 0.2f);
        var turned = seed % 3 == 0;
        if (turned)
        {
            level.Do("""{"op": "rotate", "objects": ["wall"], "axis": "y", "degrees": 33}""");
        }

        var pose = level.Document.PoseOf(Assert.Single(level.Document.Objects()));
        var holes = new List<(Double3 Min, Double3 Max)>();
        var refused = 0;
        for (var i = 0; i < 14; i++)
        {
            // Half on a coarse grid, where many corners and sides coincide, half anywhere.
            var (x, y) = (Pick(0, 5.5), Pick(0, 2.5));
            Double3 min = new(x, y, random.Next(4) == 0 ? 0.1 : -5);
            Double3 max = new(x + Pick(0.5, 2), y + Pick(0.5, 1.5), 5);
            var json = string.Create(CultureInfo.InvariantCulture,
                $$"""{"op": "subtract", "min": [{{min.X}}, {{min.Y}}, {{min.Z}}], "max": [{{max.X}}, {{max.Y}}, {{max.Z}}]}""");
            var result = level.Host.Editor.ExecuteJson(level.Session, json);
            if (!result.Ok)
            {
                Assert.True(result.Error!.Code is "cannot_cut" or "misses", $"{json}: {result.Error}");
                refused += result.Error.Code == "cannot_cut" ? 1 : 0;
                continue;
            }

            holes.Add((min, max));
            var solids = level.Document.Objects().Select(entity =>
            {
                Assert.True(level.Document.TryGetSolid(entity, out var solid));
                return (Solid: solid, Pose: level.Document.PoseOf(entity));
            }).ToList();
            foreach (var (solid, _) in solids)
            {
                Assert.Empty(level.Host.Queries.Validate(solid).Problems);
                AssertDrawnRight(level.Host, solid);
            }

            for (var sample = 0; sample < 60; sample++)
            {
                var local = new Double3((random.NextDouble() - 0.5) * size.X * 1.1, (random.NextDouble() - 0.5) * size.Y * 1.1,
                    (random.NextDouble() - 0.5) * size.Z * 1.1);
                var point = pose.ToWorld(local);
                var expected = Math.Abs(local.X) < size.X / 2 && Math.Abs(local.Y) < size.Y / 2 && Math.Abs(local.Z) < size.Z / 2
                               && !holes.Exists(hole => point.X > hole.Min.X && point.X < hole.Max.X && point.Y > hole.Min.Y
                                                        && point.Y < hole.Max.Y && point.Z > hole.Min.Z && point.Z < hole.Max.Z);
                Assert.True(expected == solids.Exists(part => part.Solid.Contains(part.Pose.ToLocal(point))),
                    $"seed {seed}, cut {i}, {point.X} {point.Y} {point.Z}");
            }
        }

        Assert.True(holes.Count >= 6 && refused <= 4, $"{holes.Count} cuts, {refused} refused");

        double Pick(double from, double to)
        {
            var value = from + random.NextDouble() * (to - from);
            return random.Next(2) == 0 ? value : Math.Round(value * 2) / 2;
        }
    }

    public static TheoryData<int> Seeds()
    {
        return RandomEditTests.Seeds();
    }

    /// <summary>The triangles cover the face once: their areas add up to the face's, and none is the wrong way round.</summary>
    private static void AssertDrawnRight(TestHost host, Solid solid)
    {
        var triangulator = host.Packet.GetSingleton<ISolidTriangulator>();
        foreach (var face in solid.Faces)
        {
            var corners = solid.Corners(face);
            var normal = solid.Normal(face);
            var triangles = triangulator.Triangulate(solid, face);
            var sum = 0.0;
            for (var i = 0; i < triangles.Length; i += 3)
            {
                var area = Double3.Dot(normal, Double3.Cross(corners[triangles[i + 1]] - corners[triangles[i]],
                    corners[triangles[i + 2]] - corners[triangles[i]])) / 2;
                Assert.True(area > -1e-7);
                sum += area;
            }

            Assert.Equal(PolygonMath.AreaVector(corners).Length, sum, 4);
        }
    }

    private static string Around(Level level, Vector3 min, Vector3 max)
    {
        return string.Join(",", level.Info("wall").Vertices!.Where(pair =>
            Math.Abs(pair.Value.X - (min.X + max.X) / 2) < (max.X - min.X) / 2 + 0.01
            && Math.Abs(pair.Value.Y - (min.Y + max.Y) / 2) < (max.Y - min.Y) / 2 + 0.01).Select(pair => pair.Key));
    }
}
