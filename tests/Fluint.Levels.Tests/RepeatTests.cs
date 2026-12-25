//
// RepeatTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>Repeats: several of something that all follow the first.</summary>
public class RepeatTests
{
    private const string Box = """{"op": "create_box", "name": "post", "min": [2, 0, 0], "max": [3, 2, 1], "material": "wood"}""";

    private static Level With(string repeat, string shape = Box)
    {
        var level = new Level();
        level.Do($"[{shape}, {repeat}]");
        return level;
    }

    private static void AssertNear(Vector3 expected, Vector3 found)
    {
        Assert.True(Vector3.Distance(expected, found) < 1e-3f, $"Expected {expected}, found {found}.");
    }

    private static void AssertBounds(LevelBounds? found, Vector3 min, Vector3 max)
    {
        var bounds = found!.Value;
        Assert.True((bounds.Min - min).Length() < 1e-4f && (bounds.Max - max).Length() < 1e-4f, $"{bounds.Min} to {bounds.Max}");
    }

    private static List<LevelPiece> Others(Level level, string name = "all")
    {
        return [.. level.Document.PiecesOf(Assert.Single(level.Document.FindByName(name)))];
    }

    /// <summary>All blocks as the triangles they are made of, in an order that does not depend on who is asked.</summary>
    private static List<string> Looks(Level level)
    {
        return [.. level.Document.Objects().SelectMany(entity => level.Document.PiecesOf(entity)).Where(piece => piece.Solid != null).SelectMany(piece => piece.Solid!.Faces.Select(face =>
        {
            var normal = piece.Pose.DirectionToWorld(piece.Solid.Normal(face));
            var corners = face.Vertices.Select(id =>
            {
                var (at, image) = (piece.Pose.ToWorld(piece.Solid.Position(id)), face.Mapping.Project(piece.Solid.Position(id), piece.Solid.Normal(face), piece.TexturePose));
                return $"{Number(at.X)} {Number(at.Y)} {Number(at.Z)} {Number(image.U)} {Number(image.V)}";
            }).Order(StringComparer.Ordinal);
            return $"{face.Material} {Number(normal.X)} {Number(normal.Y)} {Number(normal.Z)}: {string.Join(", ", corners)}";
        })).Order(StringComparer.Ordinal)];

        static string Number(double value)
        {
            return (Math.Round(value, 2) + 0.0).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    [Fact]
    public void ARowFollowsTheFirst()
    {
        using var level = With("""{"op": "repeat", "objects": ["post"], "count": 4, "step": [2, 0, 0], "name": "all"}""");
        Assert.Equal(LevelObjectKind.Repeat, level.Info("all").Kind);
        Assert.Equal(["all/2/post", "all/3/post", "all/4/post"], Others(level).Select(piece => piece.Name));
        AssertBounds(level.Info("all").Bounds, new Vector3(2, 0, 0), new Vector3(9, 2, 1));

        level.Do("""{"op": "scale", "objects": ["post"], "factor": [1, 2, 1], "pivot": [0, 0, 0]}""");
        AssertBounds(level.Info("all").Bounds, new Vector3(2, 0, 0), new Vector3(9, 4, 1));
        level.Do("""{"op": "set_material", "objects": ["post"], "material": "stone"}""");
        Assert.All(Others(level), piece => Assert.All(piece.Solid!.Faces, face => Assert.Equal("stone", face.Material)));
        level.Do("""{"op": "create_box", "name": "cap", "min": [2, 4, 0], "max": [3, 5, 1]}""");
        level.Do("""{"op": "arrange", "objects": ["cap"], "group": "all"}""");
        Assert.Equal(6, Others(level).Count);
        level.Do("""{"op": "arrange", "objects": ["cap"], "hidden": true}""");
        Assert.Equal(3, Others(level).Count);
    }

    [Fact]
    public void OnlyTheFirstAndTheNumbersAreInTheLevel()
    {
        using var level = With("""{"op": "repeat", "objects": ["post"], "count": 1000, "step": [2, 0, 0], "name": "all"}""");
        Assert.Equal(2, level.Document.Objects().Count);
        Assert.Equal(999, Others(level).Count);
        var state = level.State();
        level.Do("""{"op": "set_repeat", "object": "all", "count": 5}""");
        Assert.Equal(4, Others(level).Count);
        level.Host.Editor.Undo(level.Session);
        Assert.Equal(state, level.State());
        Assert.Equal(999, Others(level).Count);
        level.Host.Editor.Undo(level.Session);
        Assert.DoesNotContain(level.Document.Objects(), entity => level.Document.KindOf(entity) == LevelObjectKind.Repeat);
    }

    [Fact]
    public void TheSameContentIsTheSameObject()
    {
        using var level = With("""{"op": "repeat", "objects": ["post"], "count": 3, "step": [2, 0, 0], "name": "all"}""");
        var all = Assert.Single(level.Document.FindByName("all"));
        var before = level.Document.Repeats.Of(all);
        level.Do("""{"op": "create_box", "min": [20, 0, 0], "max": [21, 1, 1]}""");
        Assert.Same(before, level.Document.Repeats.Of(all));
        level.Do("""{"op": "translate", "objects": ["post"], "by": [0, 0, 1]}""");
        Assert.NotSame(before, level.Document.Repeats.Of(all));
    }

    [Fact]
    public void AGridHasRowsAndFloors()
    {
        using var level = With("""{"op": "repeat", "objects": ["post"], "kind": "grid", "count": 3, "count_y": 2, "count_z": 4, "step": [2, 3, 5], "name": "all"}""");
        Assert.Equal(23, Others(level).Count);
        AssertBounds(level.Info("all").Bounds, new Vector3(2, 0, 0), new Vector3(7, 5, 16));
        Assert.Equal(23, Others(level).Select(piece => piece.Pose.Position).Distinct().Count());
    }

    [Fact]
    public void AFullCircleHasNoTwoAtTheSamePlace()
    {
        using var level = With("""{"op": "repeat", "objects": ["post"], "kind": "around", "count": 4, "at": [0, 0, 0.5], "name": "all"}""");
        // Counter-clockwise seen from above: east goes to north, which is -Z.
        AssertBounds(Others(level)[0].Bounds(), new Vector3(-0.5f, 0, -2.5f), new Vector3(0.5f, 2, -1.5f));
        AssertBounds(Others(level)[1].Bounds(), new Vector3(-3, 0, 0), new Vector3(-2, 2, 1));
        AssertBounds(level.Info("all").Bounds, new Vector3(-3, 0, -2.5f), new Vector3(3, 2, 3.5f));
    }

    [Fact]
    public void APartOfACircleEndsAtItsAngleAndCanRise()
    {
        using var level = With("""{"op": "repeat", "objects": ["post"], "kind": "around", "count": 3, "angle": 180, "rise": 1, "at": [0, 0, 0.5], "name": "all"}""");
        AssertBounds(Others(level)[1].Bounds(), new Vector3(-3, 2, 0), new Vector3(-2, 4, 1));
    }

    [Fact]
    public void UprightOnesAreNotTurned()
    {
        using var level = With("""{"op": "repeat", "objects": ["post"], "kind": "around", "count": 4, "at": [0, 1, 0.5], "axis": [0, 0, 1], "upright": true, "name": "all"}""");
        AssertBounds(Others(level)[0].Bounds(), new Vector3(-0.5f, 2.5f, 0), new Vector3(0.5f, 4.5f, 1));
    }

    [Theory]
    [InlineData("[1, 0, 0]")]
    [InlineData("[0, 1, 0]")]
    [InlineData("[1, 2, -0.5]")]
    public void AMirrorShowsClosedBlocksThatFaceOutwards(string axis)
    {
        using var level = With($$"""{"op": "repeat", "objects": ["post"], "kind": "mirror", "at": [0, 0, 0], "axis": {{axis}}, "name": "all"}""",
            """{"op": "create_wedge", "name": "post", "min": [2, 0, 0], "max": [3, 2, 1]}""");
        var mirrored = Assert.Single(Others(level)).Solid!;
        Assert.Empty(level.Host.Queries.Validate(mirrored).Problems);
        Assert.Equal(1, mirrored.SignedVolume(), 4);
    }

    [Fact]
    public void AMirrorTouchesTheFirstWhenNobodySaysWhereItIs()
    {
        using var level = With("""{"op": "repeat", "objects": ["post"], "kind": "mirror", "name": "all"}""");
        AssertBounds(level.Info("all").Bounds, new Vector3(2, 0, 0), new Vector3(4, 2, 1));
    }

    [Fact]
    public void AnAnswerAboutItHasTheNumbersThatSetRepeatTakes()
    {
        using var level = With("""{"op": "repeat", "objects": ["post"], "count": 1000, "step": [1.5, 0, 0], "name": "all"}""");
        level.Do("""{"op": "rotate", "objects": ["all"], "degrees": 90, "axis": "y"}""");
        var info = level.Info("all");
        Assert.Equal((LevelObjectKind.Repeat, 1000), (info.Kind, info.Repeat!.Total));
        Assert.Equal(["post"], info.Members);
        Assert.Null(info.Parts);
        AssertNear(new Vector3(0, 0, -1.5f), info.Repeat.Step!.Value);
        level.Do(LevelJson.Serialize(new { op = "set_repeat", @object = "all", step = info.Repeat.Step }));
        AssertNear(new Vector3(0, 0, -1.5f), level.Info("all").Repeat!.Step!.Value);
    }

    public static TheoryData<string> Arrangements =>
    [
        """{"op": "repeat", "objects": ["post", "turned", "lamp"], "count": 4, "step": [2, 0.5, 0], "name": "all"}""",
        """{"op": "repeat", "objects": ["post", "turned", "lamp"], "kind": "grid", "count": 2, "count_y": 2, "count_z": 2, "step": [6, 5, 4], "name": "all"}""",
        """{"op": "repeat", "objects": ["post", "turned", "lamp"], "kind": "around", "count": 5, "at": [-3, 1, 0], "axis": [1, 3, 0], "name": "all"}""",
        """{"op": "repeat", "objects": ["post", "turned", "lamp"], "kind": "around", "count": 5, "angle": 200, "rise": 0.5, "upright": true, "at": [-3, 1, 0], "name": "all"}""",
        """{"op": "repeat", "objects": ["post", "turned", "lamp"], "kind": "mirror", "at": [0, 0, 0], "axis": [1, 0.5, 0.2], "name": "all"}"""
    ];

    private const string Several = """
        {"op": "create_wedge", "name": "post", "min": [2, 0, 0], "max": [3, 2, 1], "material": "wood"},
        {"op": "create_box", "name": "turned", "min": [4, 0, 0], "max": [6, 1, 1], "material": "stone"},
        {"op": "rotate", "objects": ["turned"], "degrees": 30},
        {"op": "create_entity", "class": "light", "name": "lamp", "position": [3, 3, 0]}
        """;

    [Theory]
    [MemberData(nameof(Arrangements))]
    public void MadePlainItLooksTheSame(string repeat)
    {
        using var level = With(repeat, Several);
        var before = Looks(level);
        var total = level.Info("all").Repeat!.Total;
        level.Do("""{"op": "make_plain", "objects": ["all"]}""");
        Assert.Equal(LevelObjectKind.Group, level.Info("all").Kind);
        Assert.Empty(level.Document.PiecesOf(level.Document.FindByName("all")[0]));
        Assert.Equal(before, Looks(level));
        Assert.Equal(total * 3, level.Info("all").Members!.Count);
    }

    [Theory]
    [MemberData(nameof(Arrangements))]
    public void ItCanBeMovedTurnedAndMirroredAsAWhole(string repeat)
    {
        // The same edit before and after it became normal objects has to lead to the same.
        const string edits = """
            [{"op": "translate", "objects": ["all"], "by": [1, 2, 3]}, {"op": "rotate", "objects": ["all"], "degrees": 40, "axis": "x", "pivot": [0, 0, 0]},
            {"op": "scale", "objects": ["all"], "factor": [-1, 1, 1], "pivot": [0, 0, 0]}, {"op": "scale", "objects": ["all"], "factor": [2, 2, 2], "pivot": [1, 0, 0]}]
            """;
        using var level = With(repeat, Several);
        level.Do(edits);
        level.Do("""{"op": "make_plain", "objects": ["all"]}""");
        using var plain = With(repeat, Several);
        plain.Do("""{"op": "make_plain", "objects": ["all"]}""");
        plain.Do(edits);
        Assert.Equal(Places(plain), Places(level));

        static IEnumerable<string> Places(Level level)
        {
            return Looks(level).Select(line => string.Join(", ", line[(line.IndexOf(':') + 2)..].Split(", ").Select(corner => string.Join(' ', corner.Split(' ')[..3])))).Order(StringComparer.Ordinal);
        }
    }

    [Fact]
    public void ARepeatCanBeRepeated()
    {
        using var level = With("""{"op": "repeat", "objects": ["post"], "count": 3, "step": [2, 0, 0], "name": "row"}""");
        level.Do("""{"op": "repeat", "objects": ["row"], "count": 4, "step": [0, 0, 3], "name": "all"}""");
        Assert.Equal(9, Others(level).Count);
        Assert.Contains("all/2/row/3/post", Others(level).Select(piece => piece.Name));
        level.Do("""{"op": "set_repeat", "object": "row", "count": 5}""");
        Assert.Equal(15, Others(level).Count);
        var before = Looks(level);
        level.Do("""{"op": "make_plain", "objects": ["all"]}""");
        Assert.Equal(before, Looks(level));
        Assert.Equal(4, level.Document.Objects().Count(entity => level.Document.KindOf(entity) == LevelObjectKind.Repeat));
    }

    [Fact]
    public void TwoRepeatsInEachOtherDoNotRunInCircles()
    {
        using var level = With("""{"op": "repeat", "objects": ["post"], "count": 3, "step": [2, 0, 0], "name": "row"}""");
        level.Do("""{"op": "repeat", "objects": ["row"], "count": 4, "step": [0, 0, 3], "name": "all"}""");
        // Two users can do this at the same moment. No operation does.
        var (row, all) = (level.Document.FindByName("row")[0], level.Document.FindByName("all")[0]);
        level.Document.Registry.Set(all, new GroupMember(level.Document.IdOf(row)));
        Assert.NotNull(level.Document.Repeats.Of(row));
        Assert.NotNull(level.Document.Repeats.Of(all));
        Assert.NotNull(level.Document.Bounds());
    }

    [Fact]
    public void ThereIsALimit()
    {
        using var level = With("""{"op": "repeat", "objects": ["post"], "kind": "grid", "count": 100, "count_z": 100, "step": [2, 0, 2], "name": "row"}""");
        Assert.Equal(9999, Others(level, "row").Count);
        Assert.Equal("out_of_range", level.Fail("""{"op": "set_repeat", "object": "row", "count": 101}""").Code);
        Assert.Equal("too_large", level.Fail("""{"op": "repeat", "objects": ["row"], "count": 1000, "step": [0, 3, 0]}""").Code);
    }

    [Theory]
    [InlineData("""{"op": "repeat", "objects": ["post"], "step": [0, 0, 0]}""", "out_of_range")]
    [InlineData("""{"op": "repeat", "objects": ["post"], "kind": "around", "angle": 400}""", "out_of_range")]
    [InlineData("""{"op": "repeat", "objects": ["post"], "kind": "around", "step": [1, 0, 0]}""", "unexpected_parameter")]
    [InlineData("""{"op": "repeat", "objects": ["post"], "kind": "mirror", "count": 3}""", "unexpected_parameter")]
    [InlineData("""{"op": "repeat", "objects": ["post"], "kind": "mirror", "axis": [0, 0, 0]}""", "no_direction")]
    [InlineData("""{"op": "set_repeat", "object": "post", "count": 3}""", "not_a_repeat")]
    public void WhatMakesNoSenseIsRefused(string json, string code)
    {
        using var level = new Level();
        level.Do(Box);
        Assert.Equal(code, level.Fail(json).Code);
    }

    [Fact]
    public void OneOfTheOthersIsNoObject()
    {
        using var level = With("""{"op": "repeat", "objects": ["post"], "count": 3, "step": [2, 0, 0], "name": "all"}""");
        Assert.Equal("inside_repeat", level.Fail("""{"op": "translate", "objects": ["all/2/post"], "by": [1, 0, 0]}""").Code);
    }

    [Fact]
    public void UngroupKeepsTheFirstAndDeleteTakesAll()
    {
        using var level = With("""{"op": "repeat", "objects": ["post"], "count": 3, "step": [2, 0, 0], "name": "all"}""");
        level.Do("""{"op": "ungroup", "groups": ["all"]}""");
        Assert.Equal("post", level.Document.NameOf(Assert.Single(level.Document.Objects())));
        level.Host.Editor.Undo(level.Session);
        level.Do("""{"op": "delete", "objects": ["all"]}""");
        Assert.Empty(level.Document.Objects());
    }

    [Fact]
    public void AnotherKindKeepsTheNumberAndGetsUsableDistances()
    {
        using var level = With("""{"op": "repeat", "objects": ["post"], "count": 5, "step": [2, 0, 0], "name": "all"}""");
        foreach (var kind in (string[])["around", "grid", "mirror", "row"])
        {
            level.Do($$"""{"op": "set_repeat", "object": "all", "kind": "{{kind}}"}""");
            Assert.NotEmpty(Others(level));
            AssertBounds(level.Info("post").Bounds, new Vector3(2, 0, 0), new Vector3(3, 2, 1));
        }
    }

    [Fact]
    public void ItIsReadBackFromTheFile()
    {
        using var level = With("""{"op": "repeat", "objects": ["post"], "kind": "around", "count": 7, "at": [0, 0, 0], "angle": 90, "rise": 0.25, "name": "all"}""");
        var path = $"levels/repeat-{Guid.NewGuid():N}.level";
        level.Host.Documents.Save(level.Document, path);
        using var again = new Level(document: level.Host.Documents.Open(path));
        Assert.Equal(level.State(), again.State());
        Assert.Equal(Looks(level), Looks(again));
    }

    [Fact]
    public void APrefabCanHaveARepeatInIt()
    {
        using var level = With("""{"op": "repeat", "objects": ["post"], "count": 4, "step": [2, 0, 0], "name": "all"}""");
        var file = $"prefabs/repeat-{Guid.NewGuid():N}.prefab";
        var before = Looks(level);
        level.Do($$"""{"op": "make_prefab", "objects": ["all"], "prefab": "{{file}}", "name": "copy"}""");
        Assert.Equal(before.Count, Looks(level).Count);
        AssertBounds(level.Info("copy").Bounds, new Vector3(2, 0, 0), new Vector3(9, 2, 1));
        level.Do("""{"op": "scale", "objects": ["copy"], "factor": [-2, 1, 1], "pivot": [0, 0, 0]}""");
        var bounds = level.Info("copy").Bounds;
        level.Do("""{"op": "detach_copy", "objects": ["copy"]}""");
        AssertBounds(level.Info("copy").Bounds, bounds!.Value.Min, bounds.Value.Max);
        Assert.Contains(level.Document.Objects(), entity => level.Document.KindOf(entity) == LevelObjectKind.Repeat);
    }

    [Fact]
    public void AnExportedFileHasAllOfThem()
    {
        using var level = With("""{"op": "repeat", "objects": ["post"], "count": 4, "step": [2, 0, 0], "name": "all"}""");
        var file = Assert.Single(level.Host.Export.Export(level.Document, "glb").Files);
        var meshes = SharpGLTF.Schema2.ModelRoot.ReadGLB(new System.IO.MemoryStream(file.Content)).LogicalNodes.Where(node => node.Mesh != null).ToList();
        Assert.Equal(4, meshes.Count);
        Assert.Equal([2.5f, 4.5f, 6.5f, 8.5f], meshes.Select(node => node.WorldMatrix.Translation.X).Order());
    }

    [Fact]
    public void AMirroredOneInAFileIsNotInsideOut()
    {
        using var level = With("""{"op": "repeat", "objects": ["post"], "kind": "mirror", "at": [5, 0, 0], "axis": [1, 0, 0], "name": "all"}""");
        var file = Assert.Single(level.Host.Export.Export(level.Document, "glb").Files);
        foreach (var node in SharpGLTF.Schema2.ModelRoot.ReadGLB(new System.IO.MemoryStream(file.Content)).LogicalNodes.Where(node => node.Mesh != null))
        {
            var (_, _, volume) = ExportTests.Measure(node);
            Assert.Equal(2, volume, 3);
        }
    }

    [Fact]
    public void ARepeatInAPrefabComesWithEveryCopy()
    {
        var folder = System.IO.Directory.CreateTempSubdirectory("fluint-repeat-").FullName;
        using var level = new Level(new TestHost(workspace: new LevelWorkspace(folder)));
        level.Do($$"""[{{Box}}, {"op": "repeat", "objects": ["post"], "count": 4, "step": [2, 0, 0], "name": "all"}]""");
        level.Do("""{"op": "make_prefab", "objects": ["all"], "prefab": "posts"}""");
        level.Do("""{"op": "place_copy", "prefab": "posts", "position": [0, 0, 20], "name": "more"}""");
        var box = level.Document.BoundsOf(level.Document.FindByName("more").Single())!.Value;
        Assert.Equal(7, box.Size.X, 3);
        Assert.Equal(4, level.Document.ContentOf(level.Document.FindByName("more").Single())!.Pieces.Count(piece => piece.Solid != null));
        System.IO.Directory.Delete(folder, true);
    }
}
