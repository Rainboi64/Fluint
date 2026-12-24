//
// ElementTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>Turning, scaling, extruding and insetting parts of one block, and what is refused for all of them.</summary>
public class ElementTests
{
    /// <summary>A box "a" from (0, 0, 0) to (2, 2, 2).</summary>
    private static Level WithBox()
    {
        var level = new Level();
        level.Do("""{"op": "create_box", "name": "a", "min": [0,0,0], "max": [2,2,2], "material": "stone"}""");
        return level;
    }

    /// <summary>A "U": a block "u" of 6 x 2 x 2 with a slot from x = 2 to x = 4 that is open at the top.</summary>
    private static Level WithSlot()
    {
        var level = new Level();
        level.Do("""[{"op": "create_box", "name": "u", "min": [0,0,0], "max": [6,2,2]}, {"op": "subtract", "objects": ["u"], "min": [2,1,-1], "max": [4,3,3]}]""");
        return level;
    }

    private static void IsSound(Level level, string name, double volume)
    {
        var report = level.Check(name);
        Assert.Empty(report.Problems);
        Assert.True(report.IsClosed);
        Assert.Equal(volume, report.Volume!.Value, 3);
    }

    private static int FaceAt(Level level, string name, LevelDirection side, float x)
    {
        return level.Info(name).Faces!.Single(face => face.Side == side && Math.Abs(face.Center.X - x) < 1e-3).Id;
    }

    [Fact]
    public void ScalingTheTopMakesATaperedTower()
    {
        using var level = WithBox();
        level.Do("""{"op": "scale_elements", "object": "a", "faces": "up", "factor": [0.5, 1, 0.5]}""");
        IsSound(level, "a", 2 / 3.0 * (4 + 1 + 2)); // A pyramid without its tip.
        Assert.Equal(6, level.Solid("a").Faces.Length);
        Assert.Equal(1, level.Info("a").Faces!.Single(face => face.Side == LevelDirection.Up).Area, 3);

        // Around another point, and with edges and vertices instead.
        level.Do("""{"op": "scale_elements", "object": "a", "faces": "up", "factor": [2, 1, 2], "pivot": [1, 0, 1]}""");
        IsSound(level, "a", 8);
    }

    [Fact]
    public void ScalingToZeroPutsVerticesInOnePlane_AndScalingAllByMinusOneMirrors()
    {
        using var level = WithBox();
        var corner = level.Info("a").Vertices!.Single(pair => pair.Value == new Vector3(2, 2, 2)).Key;
        level.Do($$"""{"op": "move_elements", "object": "a", "vertices": [{{corner}}], "by": [0, 1, 0]}""");
        level.Do("""{"op": "scale_elements", "object": "a", "faces": "up", "factor": [1, 0, 1], "pivot": [0, 3, 0]}""");
        IsSound(level, "a", 12);
        level.Do($$"""{"op": "move_elements", "object": "a", "vertices": [{{corner}}], "by": [0, 1, 0]}""");
        var volume = level.Check("a").Volume!.Value;
        level.Do("""{"op": "scale_elements", "object": "a", "faces": "all", "factor": [-1, 1, 1]}""");
        IsSound(level, "a", volume);
        Assert.Equal(4, level.Info("a").Vertices!.Single(pair => pair.Value.Y > 3.5f).Value.Y, 3);
        Assert.Equal(0, level.Info("a").Vertices!.Single(pair => pair.Value.Y > 3.5f).Value.X, 3);
        Assert.Equal("collapsed", level.Fail("""{"op": "scale_elements", "object": "a", "faces": "up", "factor": [0, 1, 1]}""").Code);
    }

    [Fact]
    public void TurningWorksInTheWorld_AlsoForATurnedBlock()
    {
        using var level = WithBox();
        level.Do("""{"op": "rotate", "objects": ["a"], "axis": "y", "degrees": 30}""");
        level.Do("""{"op": "rotate_elements", "object": "a", "faces": "up", "axis": "y", "degrees": -30}""");
        var top = level.Info("a").Vertices!.Values.Where(at => at.Y > 1).ToList();
        Assert.All(top, at => Assert.True(Math.Abs(at.X * (at.X - 2)) < 1e-3 && Math.Abs(at.Z * (at.Z - 2)) < 1e-3, at.ToString()));
        Assert.Equal(6, level.Solid("a").Faces.Length);
        Assert.Equal("nothing_selected", level.Fail("""{"op": "rotate_elements", "object": "a", "degrees": 10}""").Code);
        Assert.Equal("unknown_vertex", level.Fail("""{"op": "scale_elements", "object": "a", "vertices": [99], "factor": [2, 2, 2]}""").Code);
        Assert.Equal("unknown_edge", level.Fail("""{"op": "rotate_elements", "object": "a", "edges": [[0, 99]], "degrees": 10}""").Code);
    }

    [Fact]
    public void NewSidesHaveTheMaterialOfTheFaceTheyGrewFrom_AndNothingIsBetweenNeighbours()
    {
        using var level = WithBox();
        level.Do("""[{"op": "set_material", "objects": ["a"], "faces": "up", "material": "grass"}, {"op": "set_material", "objects": ["a"], "faces": "east", "material": "brick"}]""");
        level.Do("""{"op": "extrude_faces", "object": "a", "faces": ["up", "east"], "distance": 1}""");
        var solid = level.Solid("a");
        Assert.Equal(12, solid.Faces.Length);
        Assert.Equal(4, solid.Faces.Count(face => face.Material == "grass"));
        Assert.Equal(4, solid.Faces.Count(face => face.Material == "brick"));
        Assert.Empty(level.Check("a").Problems);
        var way = MathF.Sqrt(0.5f);
        Assert.Contains(level.Info("a").Vertices!.Values, at => Vector3.Distance(at, new Vector3(2 + way, 2 + way, 2)) < 1e-3f);

        level.Do("""{"op": "inset_faces", "object": "a", "faces": "west", "distance": 0.5}""");
        Assert.Equal(8, level.Solid("a").Faces.Count(face => face.Material == "stone"));
    }

    [Fact]
    public void ABentFaceStaysOneFaceWhenItIsExtruded()
    {
        using var level = WithBox();
        var corner = level.Info("a").Vertices!.Single(pair => pair.Value == new Vector3(2, 2, 2)).Key;
        level.Do($$"""{"op": "move_elements", "object": "a", "vertices": [{{corner}}], "by": [0, 0.5, 0]}""");
        level.Do("""{"op": "extrude_faces", "object": "a", "faces": "up", "distance": 1}""");
        Assert.Equal(10, level.Solid("a").Faces.Length);
        Assert.All(level.Solid("a").Faces, face => Assert.Equal(4, face.Vertices.Length));
        Assert.Empty(level.Check("a").Problems);
        level.Do("""{"op": "inset_faces", "object": "a", "faces": "up", "distance": 0.25}""");
        Assert.Equal(14, level.Solid("a").Faces.Length);
        Assert.Empty(level.Check("a").Problems);
    }

    [Theory]
    [InlineData(-1.9, null)]
    [InlineData(-2, "crosses_itself")]
    [InlineData(-3, "crosses_itself")]
    public void APitCannotBeDeeperThanTheBlock(double depth, string? code)
    {
        using var level = WithBox();
        level.Do("""{"op": "inset_faces", "object": "a", "faces": "up", "distance": 0.5}""");
        var inner = level.Info("a").Faces!.Single(face => face.Side == LevelDirection.Up && Math.Abs(face.Area - 1) < 1e-3).Id;
        var pit = System.FormattableString.Invariant($$"""{"op": "extrude_faces", "object": "a", "faces": {{inner}}, "distance": {{depth}}}""");
        if (code == null)
        {
            level.Do(pit);
            IsSound(level, "a", 8 + depth);
        }
        else
        {
            Assert.Equal(code, level.Fail(pit).Code);
        }
    }

    [Theory]
    [InlineData(1.5, false, null)]
    [InlineData(2, false, "crosses_itself")]
    [InlineData(3, false, "crosses_itself")]
    [InlineData(5, false, "crosses_itself")] // Out again on the other side.
    [InlineData(1.5, true, null)]
    [InlineData(2, true, "crosses_itself")] // With the same outline on the other wall, no edge goes through the middle of a face.
    [InlineData(3, true, "crosses_itself")]
    [InlineData(5, true, "crosses_itself")]
    public void AWallCannotGrowIntoTheOneOppositeOfIt(double distance, bool sameOutline, string? code)
    {
        using var level = WithSlot();
        IsSound(level, "u", 20);
        // The side of the slot reaches down to its floor. Only a part of it can come out.
        var wall = FaceAt(level, "u", LevelDirection.East, 2);
        level.Do($$"""{"op": "inset_faces", "object": "u", "faces": {{wall}}, "distance": 0.25}""");
        if (sameOutline)
        {
            level.Do($$"""{"op": "inset_faces", "object": "u", "faces": {{FaceAt(level, "u", LevelDirection.West, 4)}}, "distance": 0.25}""");
        }

        var grow = System.FormattableString.Invariant($$"""{"op": "extrude_faces", "object": "u", "faces": {{wall}}, "distance": {{distance}}}""");
        if (code == null)
        {
            level.Do(grow);
            IsSound(level, "u", 20 + distance * 0.75);
        }
        else
        {
            Assert.Equal(code, level.Fail(grow).Code);
        }
    }

    [Theory]
    [InlineData("""{"op": "create_stairs", "name": "a", "rises": "north", "steps": 8, "min": [0,0,0], "max": [1,2,3]}""")]
    [InlineData("""{"op": "create_arch", "name": "a", "segments": 10, "thickness": 0.3, "min": [0,0,0], "max": [3,2,1]}""")]
    [InlineData("""{"op": "create_cylinder", "name": "a", "sides": 48, "min": [0,0,0], "max": [2,2,2]}""")]
    [InlineData("""{"op": "create_wedge", "name": "a", "rises": "east", "min": [0,0,0], "max": [2,2,2]}""")]
    [InlineData("""[{"op": "create_box", "name": "a", "min": [0,0,0], "max": [6,3,0.2]}, {"op": "subtract", "objects": ["a"], "min": [1,0,-1], "max": [2,2,1]}, {"op": "subtract", "objects": ["a"], "min": [3,1,-1], "max": [4,2,1]}]""")]
    public void ASmallChangeOfASoundBlockNeverCountsAsCrossing(string create)
    {
        using var level = new Level();
        level.Do(create);
        var start = level.State();
        foreach (var face in level.Info("a").Faces!)
        {
            foreach (var json in (string[])
                     [
                         LevelJson.Serialize(new { op = "move_elements", @object = "a", faces = face.Id, by = face.Normal * 0.01f }),
                         LevelJson.Serialize(new { op = "extrude_faces", @object = "a", faces = face.Id, distance = 0.01 }),
                         LevelJson.Serialize(new { op = "inset_faces", @object = "a", faces = face.Id, distance = 0.01 })
                     ])
            {
                var result = level.Host.Editor.ExecuteJson(level.Session, json);
                Assert.True(result.Ok || result.Error!.Code == "folds_over", $"{json}: {result.Error}");
                if (result.Ok)
                {
                    level.Host.Editor.Undo(level.Session);
                }

                Assert.Equal(start, level.State());
            }
        }
    }

    [Fact]
    public void ABlockThatGoesThroughItselfCanStillBeRepaired()
    {
        using var level = WithBox();
        level.Do("""{"op": "inset_faces", "object": "a", "faces": "up", "distance": 0.5}""");
        var inner = level.Info("a").Faces!.Single(face => face.Side == LevelDirection.Up && Math.Abs(face.Area - 1) < 1e-3).Id;
        level.Do($$"""{"op": "extrude_faces", "object": "a", "faces": {{inner}}, "distance": -1}""");
        var bottom = level.Info("a").Faces!.Single(face => face.Side == LevelDirection.Down).Id;
        Assert.Equal("crosses_itself", level.Fail($$"""{"op": "move_elements", "object": "a", "faces": {{bottom}}, "by": [0, 1.5, 0]}""").Code);

        // As an older version of Fluint, or another program, may have left it.
        var block = level.Document.FindByName("a").Single();
        var solid = level.Solid("a");
        var low = solid.Face(inner).Vertices.ToHashSet();
        level.Host.Editor.Edit(level.Session, "break", context => context.Set(block, new SolidShape(solid.WithPositions(vertex =>
            low.Contains(vertex.Id) ? vertex.Position - new Vector3(0, 2, 0) : vertex.Position))));
        level.Do($$"""{"op": "move_elements", "object": "a", "faces": {{inner}}, "by": [0, 0.25, 0]}""");
        level.Do($$"""{"op": "move_elements", "object": "a", "faces": {{inner}}, "by": [0, 1.25, 0]}""");
        IsSound(level, "a", 8 - 1.5);
    }
}
