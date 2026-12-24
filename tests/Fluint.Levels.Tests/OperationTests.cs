//
// OperationTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Globalization;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>Every operation that changes something.</summary>
public class OperationTests
{
    private static Level WithBox(string more = "")
    {
        var level = new Level();
        level.Do($$"""{"op": "create_box", "name": "box", "min": [0, 0, 0], "max": [4, 2, 2]{{more}}}""");
        return level;
    }

    private static void AssertBounds(Level level, string name, Vector3 min, Vector3 max)
    {
        var bounds = level.Info(name).Bounds!.Value;
        Assert.True((bounds.Min - min).Length() < 1e-4f && (bounds.Max - max).Length() < 1e-4f, $"{bounds.Min} to {bounds.Max}");
    }

    [Fact]
    public void TranslateMovesTheObjectAndKeepsItsVertices()
    {
        using var level = WithBox();
        var before = level.Solid("box");
        var result = level.Host.Editor.Execute(level.Session, new TranslateRequest { Objects = ["box"], By = new Vector3(1, 2, 3) });
        AssertBounds(level, "box", new Vector3(1, 2, 3), new Vector3(5, 4, 5));
        Assert.Equal(before, level.Solid("box"));
        Assert.Equal("box", Assert.Single(result.Changed).Name);
    }

    [Fact]
    public void RotateTurnsCounterClockwiseSeenFromAbove()
    {
        using var level = WithBox();
        level.Do("""{"op": "rotate", "objects": ["box"], "degrees": 90, "pivot": [0, 0, 0]}""");
        // East turns to north, which is -Z.
        AssertBounds(level, "box", new Vector3(0, 0, -4), new Vector3(2, 2, 0));
        for (var i = 0; i < 3; i++)
        {
            level.Do("""{"op": "rotate", "objects": ["box"], "degrees": 90, "pivot": [0, 0, 0]}""");
        }

        AssertBounds(level, "box", new Vector3(0, 0, 0), new Vector3(4, 2, 2));
    }

    [Fact]
    public void AGroupTurnsAsAWhole()
    {
        using var level = WithBox();
        level.Do("""[{"op": "create_box", "name": "other", "min": [4, 0, 0], "max": [5, 1, 1]}, {"op": "group", "objects": ["box", "other"], "name": "both"}]""");
        level.Do("""{"op": "rotate", "objects": ["both"], "degrees": 180, "pivot": [0, 0, 0]}""");
        AssertBounds(level, "other", new Vector3(-5, 0, -1), new Vector3(-4, 1, 0));
        AssertBounds(level, "both", new Vector3(-5, 0, -2), new Vector3(0, 2, 0));
    }

    [Theory]
    [InlineData("[2, 1, 1]", 32)]
    [InlineData("[-1, 1, 1]", 16)]
    [InlineData("[-0.5, -2, 3]", 48)]
    public void ScalingChangesTheVolumeAndKeepsTheOutsideOutside(string factor, double volume)
    {
        using var level = WithBox();
        level.Do($$"""{"op": "scale", "objects": ["box"], "factor": {{factor}}, "pivot": [0, 0, 0]}""");
        Assert.Empty(level.Check("box").Problems);
        Assert.Equal(volume, level.Check("box").Volume!.Value, 3);
        Assert.True(level.Solid("box").SignedVolume() > 0);
    }

    [Fact]
    public void ARotatedBoxCanBeStretchedAlongAWorldAxis()
    {
        using var level = WithBox();
        level.Do("""[{"op": "rotate", "objects": ["box"], "degrees": 45}, {"op": "scale", "objects": ["box"], "factor": [3, 1, 1]}]""");
        Assert.Empty(level.Check("box").Problems);
        Assert.Equal(48, level.Check("box").Volume!.Value, 3);
    }

    [Fact]
    public void ResizeFillsTheBoxThatIsGiven()
    {
        using var level = WithBox();
        level.Do("""{"op": "resize", "objects": ["box"], "min": [-1, 0, -1], "max": [1, 5, 1]}""");
        AssertBounds(level, "box", new Vector3(-1, 0, -1), new Vector3(1, 5, 1));
        Assert.Equal(20, level.Check("box").Volume!.Value, 3);
    }

    [Fact]
    public void DuplicateCopiesInARow()
    {
        using var level = WithBox();
        var result = level.Do("""{"op": "duplicate", "objects": ["box"], "offset": [5, 0, 0], "count": 3}""");
        Assert.Equal(3, result.Created.Count);
        Assert.Equal([5f, 10f, 15f], result.Created.Select(copy => copy.Bounds!.Value.Min.X));
        Assert.Equal(4, result.Created.Select(copy => copy.Name).Append("box").Distinct().Count());
        Assert.DoesNotContain(level.Info("box").Id, result.Created.Select(copy => copy.Id));
    }

    [Fact]
    public void DuplicatingAGroupCopiesItsMembersIntoANewGroup()
    {
        using var level = new Level();
        level.Do("""{"op": "create_room", "name": "room", "min": [0,0,0], "max": [4,3,4]}""");
        var result = level.Do("""{"op": "duplicate", "objects": ["room"], "offset": [10, 0, 0]}""");
        var copy = Assert.Single(result.Created, created => created.Kind == LevelObjectKind.Group);
        Assert.Equal(6, copy.Members!.Count);
        Assert.Equal(new LevelBounds(new Vector3(10, 0, 0), new Vector3(14, 3, 4)), copy.Bounds);
        Assert.Equal(6, level.Info("room").Members!.Count);
    }

    [Fact]
    public void DeletingAGroupDeletesWhatIsInIt()
    {
        using var level = WithBox();
        level.Do("""{"op": "create_room", "name": "room", "min": [0,0,0], "max": [4,3,4]}""");
        var result = level.Do("""{"op": "delete", "objects": ["room", "room.floor"]}""");
        Assert.Equal(7, result.Deleted.Count);
        Assert.Equal("box", level.Document.NameOf(Assert.Single(level.Document.Objects())));
    }

    [Fact]
    public void GroupsCanBeNestedAndTakenApart()
    {
        using var level = WithBox();
        level.Do("""[{"op": "group", "objects": ["box"], "name": "inner"}, {"op": "group", "objects": ["inner"], "name": "outer"}]""");
        Assert.Equal("inner", level.Info("box").Group);
        level.Do("""{"op": "ungroup", "groups": ["inner"]}""");
        Assert.Equal("outer", level.Info("box").Group);
        Assert.Equal("unknown_object", level.Fail("""{"op": "ungroup", "groups": ["inner"]}""").Code);
    }

    [Fact]
    public void AGroupCannotBePutIntoItself()
    {
        using var level = WithBox();
        level.Do("""[{"op": "group", "objects": ["box"], "name": "inner"}, {"op": "group", "objects": ["inner"], "name": "outer"}]""");
        level.Fail("""{"op": "arrange", "objects": ["outer"], "group": "inner"}""");
        level.Fail("""{"op": "arrange", "objects": ["outer"], "group": "outer"}""");
    }

    [Fact]
    public void LayersHideWhatIsOnThem()
    {
        using var level = WithBox();
        level.Do("""[{"op": "create_layer", "name": "clutter"}, {"op": "arrange", "objects": ["box"], "layer": "clutter"}, {"op": "arrange", "objects": ["clutter"], "hidden": true}]""");
        Assert.True(level.Info("box").Hidden);
        Assert.Empty(level.Host.Queries.Raycast(level.Document, new Vector3(1, 9, 1), new Vector3(0, -1, 0)));
        level.Do("""{"op": "arrange", "objects": ["clutter"], "hidden": false}""");
        Assert.Null(level.Info("box").Hidden);
    }

    [Fact]
    public void MaterialsAreSetPerFace()
    {
        using var level = WithBox(", \"material\": \"stone\"");
        level.Do("""{"op": "set_material", "objects": ["box"], "faces": ["up", "north"], "material": "grass"}""");
        var faces = level.Info("box").Faces!;
        Assert.Equal([LevelDirection.Up, LevelDirection.North], faces.Where(face => face.Material == "grass").Select(face => face.Side).Order());
        Assert.Equal(4, faces.Count(face => face.Material == "stone"));
    }

    [Fact]
    public void FlippingTurnsASolidIntoARoom()
    {
        using var level = WithBox();
        level.Do("""{"op": "flip", "objects": ["box"]}""");
        Assert.Empty(level.Check("box").Problems); // Inside out on purpose is not a mistake.
        Assert.Equal(SolidOrientation.Inward, level.Solid("box").Orientation);
        // From inside the wall is seen; from outside only the far side is.
        Assert.Equal(2, level.Host.Queries.Raycast(level.Document, new Vector3(2, 1, 1), new Vector3(1, 0, 0))[0].Distance, 4);
        Assert.Equal(14, level.Host.Queries.Raycast(level.Document, new Vector3(-10, 1, 1), new Vector3(1, 0, 0))[0].Distance, 4);
        level.Do("""{"op": "flip", "objects": ["box"]}""");
        Assert.Equal(SolidOrientation.Outward, level.Solid("box").Orientation);
    }

    [Fact]
    public void MovingAFaceStretchesTheSolid()
    {
        using var level = WithBox();
        var ids = level.Solid("box").Faces.Select(face => face.Id).ToList();
        level.Host.Editor.Execute(level.Session, new MoveElementsRequest { Object = "box", Faces = FaceSelector.Of(LevelDirection.East), By = new Vector3(2, 0, 0) });
        AssertBounds(level, "box", new Vector3(0, 0, 0), new Vector3(6, 2, 2));
        Assert.Equal(24, level.Check("box").Volume!.Value, 3);
        Assert.Equal(ids, level.Solid("box").Faces.Select(face => face.Id));
    }

    [Fact]
    public void MovingOneCornerBendsFacesAndThatIsNoProblem()
    {
        using var level = WithBox();
        var corner = level.Info("box").Vertices!.First(pair => pair.Value == new Vector3(4, 2, 2)).Key;
        var result = level.Do($$"""{"op": "move_elements", "object": "box", "vertices": [{{corner}}], "by": [0, 1, 0]}""");
        var report = level.Check("box");
        Assert.True(report.IsClosed);
        Assert.False(report.IsPlanar);
        Assert.True(report.IsSound);
        Assert.Equal(6, level.Solid("box").Faces.Length);
        Assert.Empty(result.Warnings);
        Assert.Null(Assert.Single(result.Changed).Problems);
    }

    [Fact]
    public void MovingAnEdgeMakesASlope()
    {
        using var level = WithBox();
        var info = level.Info("box");
        var ends = info.Vertices!.Where(pair => pair.Value is { X: 4, Y: 2 }).Select(pair => pair.Key).ToList();
        level.Do($$"""{"op": "move_elements", "object": "box", "edges": [[{{ends[0]}}, {{ends[1]}}]], "by": [0, -1, 0]}""");
        Assert.Empty(level.Check("box").Problems);
        Assert.Equal(12, level.Check("box").Volume!.Value, 3);
    }

    [Fact]
    public void ExtrudeAddsAColumnAndKeepsTheFaceId()
    {
        using var level = WithBox();
        level.Do("""{"op": "inset_faces", "object": "box", "faces": "up", "distance": 0.5}""");
        var solid = level.Solid("box");
        Assert.Equal(10, solid.Faces.Length);
        Assert.Empty(level.Check("box").Problems);
        Assert.Equal(16, level.Check("box").Volume!.Value, 3);

        var inner = level.Info("box").Faces!.Single(face => face.Side == LevelDirection.Up && Math.Abs(face.Area - 3) < 1e-3);
        level.Do($$"""{"op": "extrude_faces", "object": "box", "faces": {{inner.Id}}, "distance": 1}""");
        Assert.Empty(level.Check("box").Problems);
        Assert.Equal(19, level.Check("box").Volume!.Value, 3);
        Assert.Equal(14, level.Solid("box").Faces.Length);
        Assert.Equal(3, level.Info("box").Faces!.Single(face => face.Id == inner.Id).Center.Y, 4);

        // Straight back would leave walls without thickness. A pit needs a rim.
        Assert.Equal("folds_over", level.Fail($$"""{"op": "extrude_faces", "object": "box", "faces": {{inner.Id}}, "distance": -2}""").Code);
        level.Do($$"""[{"op": "inset_faces", "object": "box", "faces": {{inner.Id}}, "distance": 0.25}, {"op": "extrude_faces", "object": "box", "faces": {{inner.Id}}, "distance": -2}]""");
        Assert.Empty(level.Check("box").Problems);
        Assert.Equal(19 - 2 * 2.5 * 0.5, level.Check("box").Volume!.Value, 3);
    }

    [Fact]
    public void TouchingFacesAreExtrudedTogether()
    {
        using var level = WithBox();
        level.Do("""{"op": "extrude_faces", "object": "box", "faces": ["up", "east"], "distance": 1}""");
        var report = level.Check("box");
        Assert.True(report.IsClosed);
        Assert.Empty(report.Problems);
        Assert.True(report.Volume > 16);
    }

    [Fact]
    public void TriangulatingKeepsIdsMaterialsMappingAndTheTrianglesThatAreDrawn()
    {
        using var level = WithBox();
        var corner = level.Info("box").Vertices!.First(pair => pair.Value == new Vector3(4, 2, 2)).Key;
        level.Do($$"""
                   [{"op": "move_elements", "object": "box", "vertices": [{{corner}}], "by": [0, 1, 0]},
                    {"op": "set_material", "objects": ["box"], "faces": "up", "material": "grass"},
                    {"op": "set_uv", "objects": ["box"], "faces": "up", "scale": [2, 3], "rotation": 30}]
                   """);
        var before = level.Solid("box");
        var state = level.State();
        var up = before.Faces.Single(face => face.Material == "grass");
        var drawn = Drawn(level, before);

        var steps = level.Session.History.Undo.Count;
        level.Do("""{"op": "triangulate_faces", "object": "box", "faces": "up"}""");
        var one = level.Solid("box");
        Assert.Equal(7, one.Faces.Length);
        Assert.Equal(2, one.Faces.Count(face => face.Material == "grass" && face.Mapping == up.Mapping && face.Vertices.Length == 3));
        Assert.Equal(3, one.Face(up.Id).Vertices.Length);
        Assert.Equal(before.NextFaceId, one.Faces[^1].Id);
        Assert.Equal(before.Faces.Remove(up).AsEnumerable(), one.Faces.Where(face => face.Material != "grass"));

        level.Do("""{"op": "triangulate_faces", "object": "box"}""");
        var all = level.Solid("box");
        Assert.Equal(12, all.Faces.Length);
        Assert.Equal(before.Vertices.AsEnumerable(), all.Vertices);
        Assert.Superset(before.Faces.Select(face => face.Id).ToHashSet(), all.Faces.Select(face => face.Id).ToHashSet());
        Assert.Equal(drawn, Drawn(level, all));
        Assert.True(level.Check("box") is { IsSound: true, IsClosed: true, IsPlanar: true });

        // Nothing is left to do, and that makes no step to undo.
        Assert.Contains("already", Assert.Single(level.Do("""{"op": "triangulate_faces", "object": "box"}""").Warnings));
        Assert.Equal(steps + 2, level.Session.History.Undo.Count);
        level.Host.Editor.Undo(level.Session);
        level.Host.Editor.Undo(level.Session);
        Assert.Equal(state, level.State());
    }

    [Fact]
    public void TheVolumeOfABentSolidIsThatOfTheShapeThatIsDrawn()
    {
        for (var corner = 0; corner < 8; corner++)
        {
            using var level = WithBox();
            level.Do($$"""{"op": "move_elements", "object": "box", "vertices": [{{level.Solid("box").Vertices[corner].Id}}], "by": [0, 1, 1]}""");
            Assert.False(level.Check("box").IsPlanar);
            var volume = level.Check("box").Volume!.Value;
            level.Do("""{"op": "triangulate_faces", "object": "box"}""");
            Assert.Equal(volume, level.Check("box").Volume!.Value, 4);
        }
    }

    [Fact]
    public void FacesWithManyCornersOrAHoleAreTriangulatedToo()
    {
        using var level = new Level();
        level.Do("""
                 [{"op": "create_cylinder", "name": "pillar", "sides": 12, "min": [0,0,0], "max": [2,3,2]},
                  {"op": "create_arch", "name": "arch", "min": [4,0,0], "max": [8,3,1], "thickness": 0.5},
                  {"op": "create_box", "name": "wall", "min": [10,0,0], "max": [16,3,0.2]},
                  {"op": "subtract", "objects": ["wall"], "min": [11,1,-1], "max": [12,2,1]},
                  {"op": "subtract", "objects": ["wall"], "min": [13,1,-1], "max": [14,2,1]},
                  {"op": "rotate", "objects": ["wall"], "degrees": 45, "axis": "x"}]
                 """);
        foreach (var name in new[] { "pillar", "arch", "wall" })
        {
            var before = level.Solid(name);
            var volume = level.Check(name).Volume!.Value;
            var drawn = Drawn(level, before);
            var textured = Textured();
            level.Do($$"""{"op": "triangulate_faces", "object": "{{name}}"}""");
            var after = level.Solid(name);
            Assert.All(after.Faces, face => Assert.Equal(3, face.Vertices.Length));
            Assert.Equal(drawn, Drawn(level, after));
            Assert.True(level.Check(name) is { IsSound: true, IsClosed: true });
            Assert.Equal(volume, level.Check(name).Volume!.Value, 4);
            Assert.Equal(textured, Textured());

            // Where the corners are and what part of the texture lies there.
            HashSet<string> Textured()
            {
                var mesh = level.Host.Export.BuildScene(level.Document).Nodes.Single(node => node.Name == name).Mesh!;
                return mesh.Polygons.SelectMany(polygon => polygon.Corners.Select(corner => string.Create(CultureInfo.InvariantCulture,
                    $"{polygon.Material} {corner.Position} {Math.Round(corner.Uv.X, 3) + 0.0} {Math.Round(corner.Uv.Y, 3) + 0.0}"))).ToHashSet();
            }
        }
    }

    [Fact]
    public void TriangulatingRefusesAnEdgeWithFourFaces()
    {
        // The corner below another one is merged into it, so the sides already meet in one diagonal of the top.
        var codes = new List<string?>();
        for (var i = 0; i < 4; i++)
        {
            using var level = WithBox();
            var top = level.Solid("box").Faces.Single(face => level.Solid("box").Normal(face).Y > 0.9).Vertices;
            var solid = level.Solid("box");
            var from = solid.Position(top[(i + 2) % 4]);
            var below = solid.Vertices.Single(vertex => vertex.Position.X == from.X && vertex.Position.Z == from.Z && vertex.Position.Y != from.Y).Id;
            var at = level.Info("box").Vertices![top[i]];
            level.Do(string.Create(CultureInfo.InvariantCulture, $$"""{"op": "merge_vertices", "object": "box", "vertices": [{{top[i]}}, {{below}}], "at": [{{at.X}}, {{at.Y}}, {{at.Z}}]}"""));
            var before = level.State();
            var result = level.Host.Editor.ExecuteJson(level.Session, $$"""{"op": "triangulate_faces", "object": "box", "faces": "up"}""");
            codes.Add(result.Error?.Code);
            Assert.True(result.Ok ? level.Check("box").IsManifold : level.State() == before);
        }

        Assert.Contains("cannot_triangulate", codes);
    }

    // The corners of all triangles that are shown, whichever faces they belong to.
    private static HashSet<string> Drawn(Level level, Solid solid)
    {
        var triangulator = level.Host.Packet.GetSingleton<ISolidTriangulator>();
        return solid.Faces.SelectMany(face => triangulator.Triangulate(solid, face).Chunk(3).Select(triangle =>
        {
            var ids = triangle.Select(corner => face.Vertices[corner]).ToArray();
            var start = Array.IndexOf(ids, ids.Min()); // The same triangle can start at any corner.
            return $"{ids[start]} {ids[(start + 1) % 3]} {ids[(start + 2) % 3]}";
        })).ToHashSet();
    }

    [Fact]
    public void DeletingAFaceLeavesAHoleThatIsReported()
    {
        using var level = WithBox();
        level.Do("""{"op": "delete_faces", "object": "box", "faces": "up"}""");
        var report = level.Check("box");
        Assert.False(report.IsClosed);
        Assert.Null(report.Volume);
        var problem = Assert.Single(report.Problems);
        Assert.Equal(SolidProblemKind.Open, problem.Kind);
        Assert.Equal(4, problem.Edges!.Value.Length);
        Assert.Contains("box", level.Host.Queries.Describe(level.Document).ObjectsWithProblems);
    }

    [Fact]
    public void MergingTheTopOfABoxMakesAPyramid()
    {
        using var level = WithBox();
        var top = level.Info("box").Vertices!.Where(pair => pair.Value.Y == 2).Select(pair => pair.Key);
        level.Do($$"""{"op": "merge_vertices", "object": "box", "vertices": [{{string.Join(",", top)}}]}""");
        var solid = level.Solid("box");
        Assert.Equal((5, 5), (solid.Vertices.Length, solid.Faces.Length));
        Assert.Empty(level.Check("box").Problems);
        Assert.Equal(16.0 / 3, level.Check("box").Volume!.Value, 3);
    }

    [Theory]
    [InlineData("both", 2, 16)]
    [InlineData("front", 1, 4)]
    [InlineData("back", 1, 12)]
    public void ClippingCutsAndClosesTheCut(string keep, int parts, double volume)
    {
        using var level = WithBox();
        level.Do($$"""{"op": "clip", "objects": ["box"], "point": [3, 0, 0], "normal": [1, 0, 0], "keep": "{{keep}}", "material": "cut"}""");
        var infos = level.Host.Queries.Describe(level.Document).Objects;
        Assert.Equal(parts, infos.Count);
        Assert.All(infos, info => Assert.Null(info.Problems));
        Assert.All(infos, info => Assert.Contains("cut", info.Materials!));
        Assert.Equal(volume, infos.Sum(info => info.Volume!.Value), 3);
    }

    [Fact]
    public void ADiagonalCutThroughAConcaveSolidIsSound()
    {
        using var level = new Level();
        level.Do("""[{"op": "create_arch", "name": "a", "min": [0,0,0], "max": [4,3,1], "thickness": 0.5}, {"op": "create_stairs", "name": "s", "min": [6,0,0], "max": [9,2,3], "steps": 5}]""");
        var before = level.Check("a").Volume!.Value + level.Check("s").Volume!.Value;
        level.Do("""{"op": "clip", "objects": ["a", "s"], "point": [4, 1, 1], "normal": [0.2, 1, 0.1]}""");
        var infos = level.Host.Queries.Describe(level.Document).Objects;
        Assert.All(infos, info => Assert.Null(info.Problems));
        Assert.Equal(before, infos.Sum(info => info.Volume!.Value), 3);
    }

    [Fact]
    public void AGroupThatDoesNotExistIsCreatedAndTheAnswerSaysSo()
    {
        using var level = new Level();
        var result = level.Do("""[{"op": "create_box", "name": "a", "min": [0,0,0], "max": [1,1,1], "group": "crates"}, {"op": "create_box", "name": "b", "min": [2,0,0], "max": [3,1,1], "group": "crates"}]""");
        Assert.Contains("crates", Assert.Single(result.Warnings));
        Assert.Equal(["a", "b"], level.Info("crates").Members!);
        level.Do("""{"op": "arrange", "objects": ["b"], "group": "others"}""");
        Assert.Equal(["b"], level.Info("others").Members!);
        Assert.Equal("not_a_group", level.Fail("""{"op": "arrange", "objects": ["b"], "group": "a"}""").Code);
    }

    [Fact]
    public void MembersFollowTheNameOfTheirGroup()
    {
        using var level = new Level();
        level.Do("""
                 [{"op": "create_box", "name": "hall.floor", "min": [0,0,0], "max": [1,1,1], "group": "hall"},
                  {"op": "create_box", "name": "hall.stairs.step-1", "min": [2,0,0], "max": [3,1,1], "group": "hall.stairs"},
                  {"op": "create_box", "name": "hallway", "min": [4,0,0], "max": [5,1,1], "group": "hall"},
                  {"op": "create_box", "name": "lobby.floor", "min": [6,0,0], "max": [7,1,1]},
                  {"op": "arrange", "objects": ["hall.stairs"], "group": "hall"}]
                 """);
        var result = level.Do("""{"op": "arrange", "objects": ["hall"], "name": "lobby"}""");
        Assert.Contains("lobby.floor-1", Assert.Single(result.Warnings));
        Assert.Equal(["hallway", "lobby", "lobby.floor", "lobby.floor-1", "lobby.stairs", "lobby.stairs.step-1"],
            level.Document.Objects().Select(level.Document.NameOf).Order(StringComparer.Ordinal));

        level.Do("""{"op": "duplicate", "objects": ["lobby"], "offset": [0, 0, 5]}""");
        Assert.Contains("lobby-1.stairs.step-1", level.Document.Objects().Select(level.Document.NameOf));
        level.Host.Editor.Undo(level.Session);
        level.Host.Editor.Undo(level.Session);
        Assert.NotNull(level.Info("hall.stairs.step-1"));
    }

    [Fact]
    public void SubtractCutsADoorway()
    {
        using var level = new Level();
        level.Do("""{"op": "create_box", "name": "wall", "min": [0, 0, 0], "max": [6, 3, 0.2]}""");
        level.Do("""{"op": "subtract", "min": [2, 0, -1], "max": [3, 2, 1]}""");
        var infos = level.Host.Queries.Describe(level.Document).Objects;
        var info = Assert.Single(infos);
        Assert.Equal("wall", info.Name);
        Assert.Null(info.Problems);
        Assert.Equal((18 - 2) * 0.2, info.Volume!.Value, 3);
        Assert.Empty(level.Host.Queries.Raycast(level.Document, new Vector3(2.5f, 1, -5), new Vector3(0, 0, 1)));
        Assert.NotEmpty(level.Host.Queries.Raycast(level.Document, new Vector3(2.5f, 2.5f, -5), new Vector3(0, 0, 1)));
    }

    [Fact]
    public void SubtractSaysWhenItMisses()
    {
        using var level = WithBox();
        Assert.Equal("misses", level.Fail("""{"op": "subtract", "min": [20, 0, 0], "max": [21, 1, 1]}""").Code);
        Assert.Equal("misses", level.Fail("""{"op": "subtract", "min": [4, 0, 0], "max": [5, 2, 2]}""").Code); // Only touches.
    }

    [Fact]
    public void APersonsPointsSnapToTheirGridAndTheResultSaysSo()
    {
        using var level = new Level(kind: LevelUserKind.Person);
        level.Session.Grid = new LevelGrid(0.5f, true);
        var result = level.Do("""{"op": "create_box", "name": "box", "min": [0.1, 0, 0.2], "max": [2.3, 1, 1.9]}""");
        AssertBounds(level, "box", new Vector3(0, 0, 0), new Vector3(2.5f, 1, 2));
        Assert.NotEmpty(result.Warnings);

        var exact = level.Document.OpenSession("other", LevelUserKind.Agent); // The grid belongs to the user.
        level.Do("""{"op": "create_box", "name": "exact", "min": [0.1, 0, 0.2], "max": [2.3, 1, 1.9]}""", exact);
        AssertBounds(level, "exact", new Vector3(0.1f, 0, 0.2f), new Vector3(2.3f, 1, 1.9f));
    }

    [Fact]
    public void SnapToGridRepairsAShape()
    {
        using var level = new Level();
        level.Do("""[{"op": "create_box", "name": "box", "min": [0.01, 0.02, 0], "max": [1.98, 1, 1.03]}, {"op": "snap_to_grid", "objects": ["box"], "size": 0.25}]""");
        AssertBounds(level, "box", new Vector3(0, 0, 0), new Vector3(2, 1, 1));
        Assert.Empty(level.Check("box").Problems);
    }

    [Fact]
    public void ObjectsAreFoundByNameOrIdAndNamesMayLookLikeIds()
    {
        using var level = WithBox();
        level.Do("""[{"op": "create_box", "name": "bed", "min": [9,0,0], "max": [10,1,1]}, {"op": "duplicate", "objects": ["bed"], "offset": [0,0,2]}]""");
        level.Do("""{"op": "translate", "objects": ["bed-1"], "by": [0, 1, 0]}""");
        AssertBounds(level, "bed-1", new Vector3(9, 1, 2), new Vector3(10, 2, 3));
        level.Do($$"""{"op": "translate", "objects": ["{{level.Info("box").Id}}"], "by": [1, 0, 0]}""");
        AssertBounds(level, "box", new Vector3(1, 0, 0), new Vector3(5, 2, 2));
        Assert.Equal("invalid_name", level.Fail($$"""{"op": "arrange", "objects": ["bed"], "name": "{{level.Info("box").Id}}"}""").Code);
    }

    [Fact]
    public void TheSelectionCanBeUsedAsAName()
    {
        using var level = WithBox();
        Assert.Equal("nothing_selected", level.Fail("""{"op": "delete", "objects": ["@selection"]}""").Code);
        level.Session.Selection = LevelSelection.Of(level.Info("box").Id);
        level.Do("""{"op": "translate", "objects": ["@selection"], "by": [1, 0, 0]}""");
        AssertBounds(level, "box", new Vector3(1, 0, 0), new Vector3(5, 2, 2));
    }

    // -------------------------------------------------------------------------------------------------- textures

    [Fact]
    public void AWorldAlignedTextureStaysPutAndAnObjectAlignedOneMovesAlong()
    {
        using var level = WithBox();
        var worldBefore = Uv(level, new Vector3(4, 2, 2));
        level.Do("""{"op": "translate", "objects": ["box"], "by": [0.3, 0, 0]}""");
        Assert.Equal(worldBefore.U + 0.3, Uv(level, new Vector3(4.3f, 2, 2)).U, 4); // The point now shows another spot.
        Assert.Equal(worldBefore.U, Uv(level, new Vector3(4, 2, 2)).U, 4); // This spot of the world looks the same.

        level.Do("""{"op": "set_uv", "objects": ["box"], "space": "object"}""");
        var objectBefore = Uv(level, new Vector3(4.3f, 2, 2));
        level.Do("""{"op": "translate", "objects": ["box"], "by": [0.3, 0, 0]}""");
        Assert.Equal(objectBefore.U, Uv(level, new Vector3(4.6f, 2, 2)).U, 4);
    }

    [Fact]
    public void CuttingAndExtrudingDoNotMoveTheTexture()
    {
        using var level = WithBox();
        level.Do("""{"op": "set_uv", "objects": ["box"], "scale": [2, 3], "offset": [0.25, 0.5], "rotation": 30}""");
        var before = Uv(level, new Vector3(1, 2, 1));
        level.Do("""{"op": "clip", "objects": ["box"], "point": [2, 0, 0], "normal": [1, 0, 0], "keep": "back"}""");
        var after = Uv(level, new Vector3(1, 2, 1));
        Assert.Equal((before.U, before.V), (after.U, after.V));
        level.Do("""{"op": "move_elements", "object": "box", "faces": "west", "by": [-3, 0, 0]}""");
        after = Uv(level, new Vector3(1, 2, 1));
        Assert.Equal((before.U, before.V), (after.U, after.V));
    }

    [Fact]
    public void ScaleIsInMetresPerRepeat()
    {
        using var level = WithBox();
        level.Do("""{"op": "set_uv", "objects": ["box"], "scale": [2, 2]}""");
        Assert.Equal(1.5, Uv(level, new Vector3(3, 2, 1)).U - Uv(level, new Vector3(0, 2, 1)).U, 5);
    }

    private static (double U, double V) Uv(Level level, Vector3 world)
    {
        var entity = level.Document.FindByName("box")[0];
        var solid = level.Solid("box");
        var pose = level.Document.PoseOf(entity);
        var top = solid.Face(level.Info("box").Faces!.First(face => face.Side == LevelDirection.Up).Id);
        return top.Mapping.Project(pose.ToLocal(world), solid.Normal(top), pose);
    }

    // ---------------------------------------------------------------------------------------------------- errors

    [Theory]
    [InlineData("""{"op": "create_bx"}""", "unknown_operation", "create_box")]
    [InlineData("""{"op": "create_box", "min": [0,0,0]}""", "missing_parameter", "max")]
    [InlineData("""{"op": "create_box", "min": [0,0], "max": [1,1,1]}""", "invalid_parameter", "vector3")]
    [InlineData("""{"op": "create_box", "min": [0,0,0], "max": [1,1,1], "colour": "red"}""", "invalid_parameter", "material")]
    [InlineData("""{"op": "create_box", "min": [0,0,0], "max": [1,0,1]}""", null, "")]
    [InlineData("""{"op": "create_box", "min": [0,0,0], "max": [1e39,1,1]}""", null, "")]
    [InlineData("""{"op": "create_box", "min": [0,0,0], "max": [1,1,1], "name": "box"}""", "name_taken", "box-1")]
    [InlineData("""{"op": "delete", "objects": ["bax"]}""", "unknown_object", "box")]
    [InlineData("""{"op": "set_material", "objects": ["box"], "faces": 99, "material": "x"}""", "unknown_face", "up")]
    [InlineData("""{"op": "create_wedge", "min": [0,0,0], "max": [1,1,1], "rises": "left"}""", "invalid_parameter", "")]
    [InlineData("""{"op": "create_stairs", "min": [0,0,0], "max": [1,1,1], "steps": 0}""", "out_of_range", "")]
    [InlineData("""{"op": "delete", "objects": []}""", "unknown_object", "")]
    [InlineData("""not json""", "invalid_json", "op")]
    [InlineData("""[]""", "invalid_json", "")]
    [InlineData("""{"op": "scale", "objects": ["box"], "factor": [0, 1, 1]}""", "out_of_range", "")]
    public void MistakesChangeNothingAndSayWhatIsValid(string json, string? code, string hint)
    {
        using var level = WithBox();
        var error = level.Fail(json);
        if (code != null)
        {
            Assert.Equal(code, error.Code);
        }

        Assert.NotEqual("operation_failed", error.Code);
        Assert.Contains(hint, $"{error.Message} {error.Hint}");
    }

    [Fact]
    public void EveryOperationAndParameterIsDescribed()
    {
        using var host = new TestHost();
        var operations = host.Editor.GetOperations();
        Assert.True(operations.Count >= 25);
        Assert.Equal(operations.Count, operations.Select(operation => operation.Name).Distinct().Count());
        Assert.All(operations, operation => Assert.True(operation.Description.Length > 10, operation.Name));
        Assert.All(operations.SelectMany(operation => operation.Parameters.Select(p => (operation.Name, p))),
            pair => Assert.True(pair.p.Description.Length > 5 && pair.p.Type != "object", $"{pair.Name}.{pair.p.Name}"));
    }

    [Theory]
    [InlineData("faces", "\"top\"", "[0, -1, 0]", "collapsed")] // Flat.
    [InlineData("vertices", "[{0}]", "[-1, 0, 0]", "collapsed")] // Onto the corner beside it.
    [InlineData("vertices", "[{0}]", "[-1.2, 0, -0.7]", "crosses_itself")] // Past the corner beside it, in the plane of the top.
    public void MovingElementsCannotCollapseABlock(string kind, string which, string by, string code)
    {
        using var level = new Level();
        level.Do("""{"op": "create_box", "name": "box", "min": [0,0,0], "max": [1,1,1]}""");
        var corner = level.Info("box").Vertices!.Single(pair => pair.Value == new Vector3(1, 1, 1)).Key;
        var error = level.Fail($$"""{"op": "move_elements", "object": "box", "{{kind}}": {{which.Replace("{0}", corner.ToString())}}, "by": {{by}}}""");
        Assert.Equal(code, error.Code);
        Assert.Contains("box", error.Message);
    }

    [Theory]
    [InlineData("""{"op": "move_elements", "object": "box", "faces": "top", "by": [0, -1.5, 0]}""")]
    [InlineData("""{"op": "merge_vertices", "object": "box", "vertices": [2, 3, 6, 7], "at": [0.5, -3, 0.5]}""")]
    public void ASideCannotComeOutThroughTheOppositeOne(string json)
    {
        using var level = new Level();
        level.Do("""{"op": "create_box", "name": "box", "min": [0,0,0], "max": [1,1,1]}""");
        var top = level.Solid("box").Vertices.Where(vertex => vertex.Position.Y > 0).Select(vertex => vertex.Id);
        var before = level.State();
        Assert.Equal("inside_out", level.Fail(json.Replace("[2, 3, 6, 7]", $"[{string.Join(",", top)}]")).Code);
        Assert.Equal(before, level.State());
    }
}
