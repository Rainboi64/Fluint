//
// ShapeTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>Every operation that creates something: topology, volume, winding and place.</summary>
public class ShapeTests
{
    private const string Box = "\"min\": [1, 0, 2], \"max\": [5, 3, 8]"; // 4 x 3 x 6 = 72 cubic metres

    // A convex or star-shaped closed surface without holes has V - E + F = 2 (Euler's formula).
    [Theory]
    [InlineData("""{"op": "create_box", BOX}""", 8, 12, 6, 72.0)]
    [InlineData("""{"op": "create_wedge", BOX}""", 6, 9, 5, 36.0)]
    [InlineData("""{"op": "create_wedge", "rises": "west", BOX}""", 6, 9, 5, 36.0)]
    [InlineData("""{"op": "create_stairs", "steps": 1, BOX}""", 8, 12, 6, 72.0)]
    [InlineData("""{"op": "create_stairs", "steps": 3, BOX}""", 16, 24, 10, 48.0)]
    [InlineData("""{"op": "create_stairs", "steps": 3, "rises": "east", BOX}""", 16, 24, 10, 48.0)]
    [InlineData("""{"op": "create_cylinder", "sides": 4, BOX}""", 8, 12, 6, 36.0)]
    [InlineData("""{"op": "create_cylinder", "sides": 7, BOX}""", 14, 21, 9, null)]
    [InlineData("""{"op": "create_cylinder", "sides": 8, "axis": "x", BOX}""", 16, 24, 10, null)]
    [InlineData("""{"op": "create_cylinder", "sides": 8, "axis": "z", BOX}""", 16, 24, 10, null)]
    [InlineData("""{"op": "create_arch", "segments": 6, "thickness": 0.5, BOX}""", 28, 42, 16, null)]
    [InlineData("""{"op": "create_arch", "segments": 6, "thickness": 0.5, "axis": "x", BOX}""", 28, 42, 16, null)]
    public void ShapesAreSoundAndFillTheirBox(string json, int vertices, int edges, int faces, double? volume)
    {
        using var level = new Level();
        var created = Assert.Single(level.Do(json.Replace("BOX", Box)).Created);
        var solid = level.Solid(created.Name);
        var report = level.Check(created.Name);

        Assert.Empty(report.Problems);
        Assert.True(report is { IsClosed: true, IsManifold: true, IsPlanar: true });
        Assert.Equal((vertices, edges, faces), (solid.Vertices.Length, solid.Topology.Edges.Length, solid.Faces.Length));
        Assert.Equal(2, vertices - edges + faces);
        Assert.InRange(created.Bounds!.Value.Min.X, 0.999f, 1.001f);
        Assert.InRange((created.Bounds.Value.Min - new Vector3(1, 0, 2)).Length(), 0, 1e-3f);
        Assert.InRange((created.Bounds.Value.Max - new Vector3(5, 3, 8)).Length(), 0, 1e-3f);
        if (volume is { } expected)
        {
            Assert.Equal(expected, report.Volume!.Value, 3);
        }

        // Positive only when the faces look outwards.
        Assert.True(solid.SignedVolume() > 0);
    }

    [Fact]
    public void ACylinderHasTheVolumeOfItsPolygon()
    {
        using var level = new Level();
        level.Do("""{"op": "create_cylinder", "name": "c", "min": [0, 0, 0], "max": [2, 5, 2], "sides": 64}""");
        // Slightly less than pi r^2 h, because the sides are flat and touch the circle from inside.
        Assert.InRange(level.Check("c").Volume!.Value, Math.PI * 5 * 0.99, Math.PI * 5 * 1.001);
        Assert.True(level.Check("c").IsConvex);
    }

    [Theory]
    [InlineData("north", 0, -1)]
    [InlineData("south", 0, 1)]
    [InlineData("east", 1, 0)]
    [InlineData("west", -1, 0)]
    public void StairsAndWedgesRiseTheWayTheySay(string direction, int x, int z)
    {
        using var level = new Level();
        level.Do($$"""[{"op": "create_stairs", "name": "s", "min": [-2, 0, -2], "max": [2, 2, 2], "steps": 4, "rises": "{{direction}}"}]""");
        Assert.Equal(1.75, Height(1.9f * x, 1.9f * z) - 0.25, 2); // The last step is level with the top.
        Assert.Equal(0.5, Height(-1.9f * x, -1.9f * z), 2);

        level.Do($$"""[{"op": "delete", "objects": ["s"]}, {"op": "create_wedge", "min": [-2, 0, -2], "max": [2, 2, 2], "rises": "{{direction}}"}]""");
        Assert.Equal(1.75, Height(1.5f * x, 1.5f * z), 2);
        Assert.Equal(0.25, Height(-1.5f * x, -1.5f * z), 2);

        double Height(float px, float pz)
        {
            return level.Host.Queries.Raycast(level.Document, new Vector3(px + 0.01f, 10, pz + 0.01f), new Vector3(0, -1, 0))[0].Point.Y;
        }
    }

    [Fact]
    public void ARoomIsAGroupOfConvexSlabsAroundAnEmptySpace()
    {
        using var level = new Level();
        var result = level.Do("""{"op": "create_room", "name": "room", "min": [0, 0, 0], "max": [6, 3, 4], "wall_thickness": 0.25, "material": "brick", "floor_material": "wood"}""");
        Assert.Equal(7, result.Created.Count);
        var group = level.Info("room");
        Assert.Equal(LevelObjectKind.Group, group.Kind);
        Assert.Equal(["room.floor", "room.ceiling", "room.north", "room.south", "room.west", "room.east"], group.Members!.ToHashSet());
        Assert.Equal(new LevelBounds(new Vector3(0, 0, 0), new Vector3(6, 3, 4)), group.Bounds);

        var slabs = group.Members!.Select(name => level.Info(name)).ToList();
        Assert.All(slabs, slab => Assert.True(slab.Convex));
        Assert.Equal(6 * 3 * 4 - 5.5 * 2.5 * 3.5, slabs.Sum(slab => slab.Volume!.Value), 3); // No overlaps, no gaps.
        Assert.Equal(["wood"], level.Info("room.floor").Materials);
        Assert.Equal(["brick"], level.Info("room.north").Materials);

        var hits = level.Host.Queries.Raycast(level.Document, new Vector3(3, 1.5f, 2), new Vector3(0, 0, -1));
        Assert.Equal("room.north", hits[0].Name);
        Assert.Equal(1.75, hits[0].Distance, 4);
    }

    [Fact]
    public void OpenSidesOfARoomAreLeftOut()
    {
        using var level = new Level();
        level.Do("""{"op": "create_room", "name": "hallway", "min": [0, 0, 0], "max": [6, 3, 4], "open": ["east", "west"]}""");
        Assert.Equal(4, level.Info("hallway").Members!.Count);
        Assert.Empty(level.Host.Queries.Raycast(level.Document, new Vector3(-1, 1.5f, 2), new Vector3(1, 0, 0)));
    }

    [Fact]
    public void ObjectsGetNumberedNamesAndTheirOriginInTheMiddle()
    {
        using var level = new Level();
        level.Do("""[{"op": "create_box", "min": [0,0,0], "max": [2,2,2]}, {"op": "create_box", "min": [4,0,0], "max": [6,2,2]}]""");
        Assert.Equal(["box-1", "box-2"], level.Document.Objects().Select(level.Document.NameOf));
        Assert.Equal(new Vector3(5, 1, 1), level.Info("box-2").Position);
    }

    [Fact]
    public void EntitiesHaveAClassAndProperties()
    {
        using var level = new Level();
        level.Do("""{"op": "create_entity", "name": "lamp", "class": "light", "position": [1, 2, 3], "rotation": [0, 90, 0], "properties": {"intensity": 5, "color": [1, 0.5, 0]}}""");
        level.Do("""{"op": "set_entity", "objects": ["lamp"], "set": {"intensity": 7, "on": true}, "unset": ["color"]}""");
        var lamp = level.Info("lamp");
        Assert.Equal("light", lamp.Class);
        Assert.Equal("7", lamp.Properties!["intensity"]);
        Assert.Equal("true", lamp.Properties["on"]);
        Assert.Null(lamp.Properties["color"]);
        Assert.InRange(lamp.Rotation!.Value.Y, 89.99f, 90.01f);

        // The documented convention: at rest it looks north, and [0, 90, 0] looks west.
        var pose = level.Document.PoseOf(level.Document.FindByName("lamp")[0]);
        Assert.InRange((pose.DirectionToWorld(new Double3(0, 0, -1)) - new Double3(-1, 0, 0)).Length, 0, 1e-6);
    }
}
