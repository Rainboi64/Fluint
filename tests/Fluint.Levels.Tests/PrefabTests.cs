//
// PrefabTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.VirtualFileSystem;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Levels.Tests;

/// <summary>Prefabs and their linked copies: making, placing, changing, detaching, and everything that can go wrong with the files.</summary>
public sealed class PrefabTests : IDisposable
{
    private const string DoorPath = "prefabs/door.prefab";
    private readonly string _folder = Directory.CreateTempSubdirectory("fluint-prefabs-").FullName;
    private readonly TestHost _host;
    private readonly ITestOutputHelper _output;

    public PrefabTests(ITestOutputHelper output)
    {
        _output = output;
        _host = new TestHost(workspace: new LevelWorkspace(_folder));
    }

    private IPrefabs Prefabs => _host.Packet.GetSingleton<IPrefabs>();

    public void Dispose()
    {
        _host.Dispose();
        Directory.Delete(_folder, true);
    }

    /// <summary>A level with a door in a group: a frame, a leaf with a class, and a lamp. Its middle is at x 5, z 3.</summary>
    private Level WithDoor()
    {
        var level = new Level(_host);
        level.Do("""
                 [{"op": "create_box", "name": "ground", "min": [-20,-1,-20], "max": [20,0,20], "material": "grass"},
                  {"op": "create_box", "name": "door.frame", "min": [4,0,2.9], "max": [6,2.2,3.1], "material": "oak"},
                  {"op": "subtract", "objects": ["door.frame"], "min": [4.1,-1,2], "max": [5.9,2.1,4]},
                  {"op": "create_box", "name": "door.leaf", "min": [4.1,0,2.95], "max": [5.9,2.1,2.98], "material": "paint"},
                  {"op": "set_entity", "objects": ["door.leaf"], "class": "door", "set": {"locked": true}},
                  {"op": "create_entity", "name": "door.lamp", "class": "light", "position": [5,2.1,3.05], "properties": {"power": 5}},
                  {"op": "set_material_color", "material": "oak", "color": "#aa4422"},
                  {"op": "group", "name": "door", "objects": ["door.frame", "door.leaf", "door.lamp"]}]
                 """);
        return level;
    }

    private Level WithPrefab()
    {
        var level = WithDoor();
        level.Do("""{"op": "make_prefab", "objects": ["door"], "prefab": "door"}""");
        return level;
    }

    /// <summary>The project, and which files were opened in it.</summary>
    public class Listening : DispatchProxy
    {
        private IVirtualFileSystem _project = null!;

        public List<string> Opened { get; } = [];

        public static IVirtualFileSystem To(IVirtualFileSystem project)
        {
            var made = Create<IVirtualFileSystem, Listening>();
            ((Listening)(object)made)._project = project;
            return made;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? arguments)
        {
            if (method!.Name == nameof(IVirtualFileSystem.Read))
            {
                Opened.Add((string)arguments![0]!);
            }

            return method.Invoke(_project, arguments);
        }
    }

    [Fact]
    public void AnotherFileChanges_AndPrefabsAreNotOpenedAgain_ButOneThatChangedIs()
    {
        var level = WithPrefab();
        var project = Listening.To(_host.Project);
        var opened = ((Listening)(object)project).Opened;
        var prefabs = (IPrefabs)Activator.CreateInstance(AppDomain.CurrentDomain.GetAssemblies().First(assembly => assembly.GetName().Name == "Fluint.Levels.Editor").GetType("Fluint.Levels.Editor.Prefabs", true)!, project)!;
        File.SetLastWriteTimeUtc(Full(DoorPath), DateTime.UtcNow.AddMinutes(-5));
        _host.Project.Write("notes.txt", [1]);
        prefabs.Update(level.Document);
        Assert.Equal([DoorPath], opened);

        _host.Project.Write("notes.txt", [2]);
        prefabs.Update(level.Document);
        Assert.Equal([DoorPath], opened);

        // Just as large as before, and only the time says that it is another one.
        var before = level.Document.Prefabs.Contents[DoorPath].Fingerprint;
        File.WriteAllText(Full(DoorPath), File.ReadAllText(Full(DoorPath)).Replace("oak", "elm"));
        _host.Project.Write("notes.txt", [3]);
        Assert.True(prefabs.Update(level.Document));
        Assert.Equal([DoorPath, DoorPath], opened);
        Assert.NotEqual(before, level.Document.Prefabs.Contents[DoorPath].Fingerprint);

        // It changed only a moment before it was read, so its time cannot be trusted yet.
        _host.Project.Write("notes.txt", [4]);
        prefabs.Update(level.Document);
        Assert.Equal(3, opened.Count);
    }

    private string Full(string path)
    {
        return Path.Combine(_folder, path);
    }

    /// <summary>What another program does: the file changes and nobody tells Fluint.</summary>
    private void Outside(LevelDocument document, Action change)
    {
        Prefabs.Update(document);
        change();
        Patient.Until(() => Prefabs.Update(document), what: "the change from outside is noticed");
    }

    private Level OpenLevel(string path)
    {
        return new Level(_host, _host.Documents.Open(path));
    }

    /// <summary>Makes a prefab of a box, and of copies of others.</summary>
    private void Make(string name, params string[] inside)
    {
        var level = new Level(_host);
        level.Do("""{"op": "create_box", "name": "block", "min": [0,0,0], "max": [1,1,1]}""");
        foreach (var other in inside)
        {
            level.Do($$"""{"op": "place_copy", "prefab": "{{other}}", "position": [0,1,0]}""");
        }

        _host.Documents.Save(level.Document, $"prefabs/{name}.prefab");
    }

    // A file as Git or a person with a text editor would leave it.
    private void Write(string name, params string[] links)
    {
        Directory.CreateDirectory(Full("prefabs"));
        var lines = links.Select((link, i) => $$$"""{"id":"9-{{{i + 1}}}","fluint.name":{"value":"part-{{{i + 1}}}"},"fluint.pose":{"position":[0,0,0],"rotation":[0,0,0,1]},"fluint.prefab":{"path":"prefabs/{{{link}}}.prefab"}}""");
        File.WriteAllText(Full($"prefabs/{name}.prefab"), string.Join('\n', ["""{"fluint_prefab":1,"unit":"metre","axes":"right-handed, x east, y up, z south"}""", .. lines, ""]));
    }

    private static string Look(LevelDocument document)
    {
        return string.Join('\n', document.Objects().Where(entity => !document.IsHidden(entity)).SelectMany(entity => document.PiecesOf(entity)).SelectMany(piece => piece.Solid?.Faces.Select(face =>
            string.Join(' ', piece.Solid.Corners(face).Select(corner =>
            {
                var at = piece.Pose.ToWorld(corner);
                var (u, v) = face.Mapping.Project(corner, piece.Solid.Normal(face), piece.TexturePose);
                return FormattableString.Invariant($"{at.X + 1e-9:0.0000},{at.Y + 1e-9:0.0000},{at.Z + 1e-9:0.0000},{u + 1e-9:0.000},{v + 1e-9:0.000}").Replace("-0.0000", "0.0000").Replace("-0.000", "0.000");
            }).Order(StringComparer.Ordinal)) + " " + face.Material) ?? [FormattableString.Invariant($"{piece.Role?.ClassName} {piece.Pose.Position.X:0.000} {piece.Pose.Position.Y:0.000} {piece.Pose.Position.Z:0.000}")])
            .Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ObjectsBecomeAPrefabAndACopyThatLooksTheSame()
    {
        var level = WithDoor();
        level.Do("""{"op": "set_uv", "objects": ["door.frame"], "faces": "all", "scale": [0.7, 0.4], "rotation": 30, "offset": [0.1, 0.2]}""");
        var (state, look) = (level.State(), Look(level.Document));

        var result = level.Do("""{"op": "make_prefab", "objects": ["door"], "prefab": "door"}""");

        Assert.Equal("door", Assert.Single(result.Created).Name);
        var info = level.Info("door");
        Assert.Equal((LevelObjectKind.Copy, DoorPath), (info.Kind, info.Prefab));
        Assert.Equal(new Vector3(5, 0, 3), info.Position);
        Assert.Equal(["frame", "leaf", "lamp"], info.Parts);
        Assert.Equal(["ground", "door"], level.Document.Objects().Select(level.Document.NameOf));
        Assert.Equal(look, Look(level.Document));

        // One step, also when the file is there already when it is done again.
        _host.Editor.Undo(level.Session);
        Assert.Equal(state, level.State());
        Assert.True(File.Exists(Full(DoorPath)));
        _host.Editor.Redo(level.Session);
        Assert.Equal(look, Look(level.Document));
        _host.Editor.Undo(level.Session);
        level.Do("""{"op": "make_prefab", "objects": ["door"], "prefab": "door"}""");
        Assert.Equal(look, Look(level.Document));
    }

    [Fact]
    public void ACopyIsOneShortLineAndAPrefabIsTextLikeALevel()
    {
        var level = WithPrefab();
        level.Do("""{"op": "place_copy", "prefab": "door", "position": [1,0,0], "rotation": [0,90,0], "size": [1,2,1], "name": "tall"}""");
        _host.Documents.Save(level.Document, "levels/house.level");

        var lines = File.ReadAllLines(Full("levels/house.level"));
        Assert.Equal(5, lines.Length); // The header, the ground, a colour and two copies.
        var plain = Assert.Single(lines, line => line.Contains("\"door\""));
        Assert.Contains($$"""{"path":"{{DoorPath}}"}""", plain);
        Assert.True(plain.Length < 250, plain);
        Assert.Contains("\"size\":[1,2,1]", Assert.Single(lines, line => line.Contains("tall")));

        var prefab = File.ReadAllLines(Full(DoorPath));
        Assert.StartsWith("""{"fluint_prefab":1,""", prefab[0]);
        Assert.Equal(5, prefab.Length); // The header, three parts and the colour of the oak.

        var before = level.State();
        var again = OpenLevel("levels/house.level");
        Assert.Equal(before, again.State());
        Assert.Equal(Look(level.Document), Look(again.Document));
        Assert.False(again.Document.IsModified);
        _host.Documents.Save(again.Document);
        Assert.Equal(lines, File.ReadAllLines(Full("levels/house.level")));
    }

    [Fact]
    public void SavingAPrefabChangesAllCopiesInEveryOpenLevel()
    {
        var first = WithPrefab();
        first.Do("""{"op": "place_copy", "prefab": "door", "position": [1,0,0]}""");
        _host.Documents.Save(first.Document, "levels/first.level");
        var second = new Level(_host);
        second.Do("""{"op": "place_copy", "prefab": "door", "position": [0,0,0], "size": [2,2,2]}""");
        _host.Documents.Save(second.Document, "levels/second.level");
        var (states, undo) = ((first.State(), second.State()), first.Session.History.Undo.Count);

        var prefab = OpenLevel(DoorPath);
        prefab.Do("""{"op": "create_box", "name": "handle", "min": [0.7,1,0], "max": [0.8,1.1,0.5], "material": "brass"}""");
        Prefabs.Update(first.Document);
        Assert.DoesNotContain("handle", first.Info("door").Parts!); // Not before it is saved.
        _host.Documents.Save(prefab.Document);

        foreach (var level in new[] { first, second })
        {
            Assert.True(Prefabs.Update(level.Document));
            Assert.False(Prefabs.Update(level.Document));
            Assert.False(level.Document.IsModified);
            foreach (var copy in level.Document.Objects().Where(entity => level.Document.KindOf(entity) == LevelObjectKind.Copy))
            {
                Assert.Contains($"{level.Document.NameOf(copy)}/handle", level.Document.PiecesOf(copy).Select(piece => piece.Name));
            }
        }

        Assert.Equal(states, (first.State(), second.State()));
        Assert.Equal(undo, first.Session.History.Undo.Count);
        Assert.Equal(new Vector3(2, 0, 0), second.Document.PoseOf(second.Document.Objects()[0]).Position + new Vector3(2, 0, 0));
        Assert.Equal(1.0, second.Document.BoundsOf(second.Document.Objects()[0])!.Value.Max.Z, 3); // The handle, twice as large.
    }

    [Fact]
    public void WhatGitChangesShowsUpWithoutAStepAndWithoutUnsavedChanges()
    {
        var level = WithPrefab();
        _host.Documents.Save(level.Document, "levels/house.level");
        var undo = level.Session.History.Undo.Count;
        var (revision, content) = (level.Document.Revision, level.Document.ContentRevision);

        Outside(level.Document, () => File.WriteAllText(Full(DoorPath), File.ReadAllText(Full(DoorPath)).Replace("\"leaf\"", "\"wing\"")));

        Assert.Equal(["frame", "wing", "lamp"], level.Info("door").Parts);
        Assert.Equal((false, undo, revision), (level.Document.IsModified, level.Session.History.Undo.Count, level.Document.Revision));
        Assert.NotEqual(content, level.Document.ContentRevision);
    }

    [Fact]
    public void OnlyWhatChangedIsMadeAgain()
    {
        Make("a");
        Make("b");
        Make("c", "a");
        var level = new Level(_host);
        level.Do("""[{"op": "place_copy", "prefab": "b", "position": [0,0,0]}, {"op": "place_copy", "prefab": "c", "position": [3,0,0]}]""");
        var before = level.Document.Prefabs.Contents;
        var prefab = OpenLevel("prefabs/a.prefab");
        prefab.Do("""{"op": "translate", "objects": ["block"], "by": [0,0,1]}""");
        _host.Documents.Save(prefab.Document);
        Prefabs.Update(level.Document);

        var after = level.Document.Prefabs.Contents;
        Assert.Same(before["prefabs/b.prefab"], after["prefabs/b.prefab"]);
        Assert.NotSame(before["prefabs/c.prefab"], after["prefabs/c.prefab"]); // It contains the one that changed.
    }

    [Fact]
    public void CopiesAreMovedTurnedDuplicatedNamedGroupedAndDeletedLikeOtherObjects()
    {
        var level = WithPrefab();
        var state = level.State();
        string[] steps =
        [
            """{"op": "translate", "objects": ["door"], "by": [1,0,0]}""",
            """{"op": "rotate", "objects": ["door"], "degrees": 90}""",
            """{"op": "scale", "objects": ["door"], "factor": [2,2,2], "pivot": [6,0,3]}""",
            """{"op": "duplicate", "objects": ["door"], "offset": [0,0,5], "count": 3}""",
            """{"op": "arrange", "objects": ["door-1"], "name": "back"}""",
            """{"op": "group", "name": "doors", "objects": ["door", "back"]}""",
            """{"op": "rotate", "objects": ["doors"], "degrees": 45, "axis": "x"}""",
            """{"op": "arrange", "objects": ["door-2"], "hidden": true}""",
            """{"op": "delete", "objects": ["door-3"]}"""
        ];
        foreach (var step in steps)
        {
            level.Do(step);
        }

        Assert.Equal(["ground", "door", "back", "door-2", "doors"], level.Document.Objects().Select(level.Document.NameOf));
        Assert.All(["door", "back", "door-2"], name => Assert.Equal((LevelObjectKind.Copy, new Vector3(2, 2, 2)), (level.Info(name).Kind, level.Info(name).Size!.Value)));
        foreach (var _ in steps)
        {
            _host.Editor.Undo(level.Session);
        }

        Assert.Equal(state, level.State());
    }

    [Theory]
    [InlineData("""{"op": "scale", "objects": ["door"], "factor": [2,3,0.5], "pivot": [1,2,3]}""")]
    [InlineData("""{"op": "scale", "objects": ["door"], "factor": [-1,1,1], "pivot": [0,0,0]}""")]
    [InlineData("""{"op": "scale", "objects": ["door"], "factor": [-2,-1,-3], "pivot": [0,1,0]}""")]
    [InlineData("""[{"op": "rotate", "objects": ["door"], "degrees": 90}, {"op": "scale", "objects": ["door"], "factor": [2,3,0.5], "pivot": [0,0,0]}]""")]
    [InlineData("""[{"op": "rotate", "objects": ["door"], "degrees": 33}, {"op": "scale", "objects": ["door"], "factor": [2,2,2], "pivot": [0,0,0]}]""")]
    [InlineData("""[{"op": "rotate", "objects": ["door"], "degrees": 33}, {"op": "scale", "objects": ["door"], "factor": [1,1,-1], "pivot": [0,0,0]}]""")]
    [InlineData("""[{"op": "rotate", "objects": ["door"], "degrees": 33, "axis": "x"}, {"op": "scale", "objects": ["door"], "factor": [-1,1,-1], "pivot": [0,0,0]}, {"op": "scale", "objects": ["door"], "factor": [2,-2,2], "pivot": [0,0,0]}]""")]
    [InlineData("""{"op": "resize", "objects": ["door"], "min": [0,0,0], "max": [4,4,1]}""")]
    public void SizingACopyGivesTheSameShapeAsSizingTheObjects(string operation)
    {
        // Points instead of faces: a mirrored solid lists its corners the other way round.
        var (copy, objects) = (WithPrefab(), WithDoor());
        copy.Do(operation);
        objects.Do(operation);
        Assert.Equal(Points(objects), Points(copy));
        Assert.Equal(0, copy.Host.Queries.Raycast(copy.Document, new Vector3(0, 50, 0), new Vector3(0, -1, 0)).Count(hit => hit.Name.Contains("nothing")));
        Assert.All(copy.Document.PiecesOf(copy.Document.FindByName("door")[0]).Where(piece => piece.Solid != null), piece => Assert.True(_host.Queries.Validate(piece.Solid!).IsSound));

        static string[] Points(Level level)
        {
            return [.. level.Document.Objects().SelectMany(entity => level.Document.PiecesOf(entity)).SelectMany(piece => piece.Solid?.Vertices.Select(vertex => piece.Pose.ToWorld(vertex.Position).ToVector3()) ?? [piece.Pose.Position])
                .Select(point => FormattableString.Invariant($"{MathF.Round(point.X, 2) + 0f:0.00} {MathF.Round(point.Y, 2) + 0f:0.00} {MathF.Round(point.Z, 2) + 0f:0.00}")).Order(StringComparer.Ordinal)];
        }
    }

    [Fact]
    public void ACopyCannotBeMadeCrookedOrVanishinglySmall()
    {
        var level = WithPrefab();
        level.Do("""{"op": "rotate", "objects": ["door"], "degrees": 45}""");
        var error = level.Fail("""{"op": "scale", "objects": ["door"], "factor": [2,1,1]}""");
        Assert.Equal("cannot_skew", error.Code);
        Assert.Contains("detach_copy", error.Hint);
        Assert.Equal("out_of_range", level.Fail("""{"op": "scale", "objects": ["door"], "factor": [0.0005,0.0005,0.0005]}""").Code);
        Assert.Equal("out_of_range", level.Fail("""{"op": "place_copy", "prefab": "door", "position": [0,0,0], "size": [1,0,1]}""").Code);
    }

    [Theory]
    [InlineData("""{"op": "place_copy", "prefab": "door", "name": "x", "position": [3,0,1]}""")]
    [InlineData("""{"op": "place_copy", "prefab": "door", "name": "x", "position": [3,1,1], "rotation": [0,90,0]}""")]
    [InlineData("""{"op": "place_copy", "prefab": "door", "name": "x", "position": [3,1,1], "rotation": [10,20,30], "size": [2,2,2]}""")]
    [InlineData("""{"op": "place_copy", "prefab": "door", "name": "x", "position": [3,1,1], "rotation": [0,20,0], "size": [-1,2,3]}""")]
    public void ADetachedCopyLooksTheSameAndIsMadeOfNormalObjects(string place)
    {
        var level = WithPrefab();
        level.Do("""{"op": "delete", "objects": ["door"]}""");
        level.Do(place);
        level.Do("""{"op": "create_layer", "name": "doors"}""");
        level.Do("""{"op": "arrange", "objects": ["x"], "layer": "doors"}""");
        var (state, look, id) = (level.State(), Look(level.Document), level.Info("x").Id);

        level.Do("""{"op": "detach_copy", "objects": ["x"]}""");

        Assert.Equal(look, Look(level.Document));
        Assert.Equal((LevelObjectKind.Group, id), (level.Info("x").Kind, level.Info("x").Id));
        Assert.Equal(["x.frame", "x.leaf", "x.lamp"], level.Info("x").Members);
        Assert.Equal("doors", level.Info("x.leaf").Layer);
        Assert.Equal(("door", "light"), (level.Info("x.leaf").Class, level.Info("x.lamp").Class));
        level.Do("""{"op": "set_material", "objects": ["x.frame"], "material": "pine"}""");
        _host.Editor.Undo(level.Session);

        // It no longer follows the prefab.
        File.Delete(Full(DoorPath));
        Prefabs.Update(level.Document);
        Assert.Equal(look, Look(level.Document));
        Assert.Equal("#aa4422", level.Document.ColorSetFor("oak")?.ToString());

        _host.Editor.Undo(level.Session);
        Assert.Equal(state, level.State());
        _host.Editor.Redo(level.Session);
        Assert.Equal(look, Look(level.Document));
    }

    [Fact]
    public void ThePrefabOfOneObjectIsDetachedIntoThatObject()
    {
        Make("crate");
        var level = new Level(_host);
        level.Do("""{"op": "place_copy", "prefab": "crate", "position": [0,0,0]}""");
        level.Do("""{"op": "detach_copy", "objects": ["crate-1"]}""");
        Assert.Equal(LevelObjectKind.Solid, level.Info("crate-1").Kind);
        Assert.Single(level.Document.Objects());
        Assert.Equal("not_a_copy", level.Fail("""{"op": "detach_copy", "objects": ["crate-1"]}""").Code);
    }

    [Fact]
    public void GroupsHiddenPartsAndCopiesInsideSurviveBothWays()
    {
        Make("crate");
        var level = new Level(_host);
        level.Do("""
                 [{"op": "create_box", "name": "shelf.board", "min": [0,0,0], "max": [2,0.1,1]},
                  {"op": "create_box", "name": "shelf.back", "min": [0,0,1], "max": [2,2,1.1]},
                  {"op": "group", "name": "shelf.wood", "objects": ["shelf.board", "shelf.back"]},
                  {"op": "place_copy", "name": "shelf.box", "prefab": "crate", "position": [0.5,0.1,0], "rotation": [0,30,0]},
                  {"op": "create_box", "name": "shelf.secret", "min": [0,3,0], "max": [1,4,1]},
                  {"op": "arrange", "objects": ["shelf.secret"], "hidden": true},
                  {"op": "group", "name": "shelf", "objects": ["shelf.wood", "shelf.box", "shelf.secret"]}]
                 """);
        var look = Look(level.Document);
        level.Do("""{"op": "make_prefab", "objects": ["shelf"], "prefab": "shelf"}""");
        Assert.Equal(4, level.Info("shelf").Parts!.Count);
        Assert.DoesNotContain("shelf/secret", level.Document.PiecesOf(level.Document.Objects()[0]).Select(piece => piece.Name));
        Assert.Contains("shelf/box/block", level.Document.PiecesOf(level.Document.Objects()[0]).Select(piece => piece.Name));

        level.Do("""{"op": "detach_copy", "objects": ["shelf"]}""");
        Assert.Equal(LevelObjectKind.Copy, level.Info("shelf.box").Kind);
        Assert.True(level.Info("shelf.secret").Hidden);
        Assert.Equal(["shelf.board", "shelf.back"], level.Info("shelf.wood").Members);
        Assert.Equal(look, Look(level.Document));

        // A turned copy inside one that is stretched one way is crooked. Its blocks can be, a copy cannot.
        _host.Editor.Undo(level.Session);
        level.Do("""{"op": "scale", "objects": ["shelf"], "factor": [3,1,1]}""");
        var stretched = Look(level.Document);
        var result = level.Do("""{"op": "detach_copy", "objects": ["shelf"]}""");
        Assert.Contains("no copy", Assert.Single(result.Warnings));
        Assert.Equal(LevelObjectKind.Solid, level.Info("shelf.box.block").Kind);
        Assert.Equal(stretched.Split('\n').Length, Look(level.Document).Split('\n').Length);
    }

    [Theory]
    [InlineData("""{"op": "set_material", "objects": ["door"], "material": "red"}""")]
    [InlineData("""{"op": "set_material", "objects": ["door/frame"], "material": "red"}""")]
    [InlineData("""{"op": "translate", "objects": ["door/leaf"], "by": [1,0,0]}""")]
    [InlineData("""{"op": "delete", "objects": ["door/leaf"]}""")]
    [InlineData("""{"op": "extrude_faces", "object": "door", "faces": "up", "distance": 1}""")]
    [InlineData("""{"op": "clip", "objects": ["door"], "point": [5,1,3], "normal": [0,1,0]}""")]
    [InlineData("""{"op": "subtract", "objects": ["door"], "min": [4,0,2], "max": [5,1,4]}""")]
    [InlineData("""{"op": "subtract", "min": [4,1,2], "max": [5,2,4]}""")]
    [InlineData("""{"op": "set_entity", "objects": ["door"], "class": "trigger"}""")]
    [InlineData("""{"op": "ungroup", "groups": ["door"]}""")]
    [InlineData("""{"op": "flip", "objects": ["door"]}""")]
    public void WhatIsInsideACopyIsNotChangedAndTheHintSaysWhatToDo(string operation)
    {
        var level = WithPrefab();
        var error = level.Fail(operation);
        Assert.Equal("inside_copy", error.Code);
        Assert.Contains(DoorPath, error.Hint);
        Assert.Contains("detach_copy", error.Hint);
    }

    [Fact]
    public void CopiesThatAreOnlyInTheWayAreLeftAloneWithAWarning()
    {
        var level = WithPrefab();
        level.Do("""{"op": "create_box", "name": "wall", "min": [0,0,2.9], "max": [10,3,3.1]}""");
        var cut = level.Do("""{"op": "subtract", "min": [4,0,2], "max": [6,2.2,4]}""");
        Assert.Contains("door is in the way", Assert.Single(cut.Warnings));
        level.Do("""{"op": "group", "name": "all", "objects": ["wall", "door"]}""");
        var painted = level.Do("""{"op": "set_material", "objects": ["all"], "material": "red"}""");
        Assert.Contains("door stayed", Assert.Single(painted.Warnings));
        Assert.Equal(["red"], level.Info("wall").Materials);
    }

    [Fact]
    public void APrefabThatWouldContainItselfIsRefusedWithTheChain()
    {
        Make("a");
        Make("b", "a");
        Make("c", "b");
        var a = OpenLevel("prefabs/a.prefab");
        var error = a.Fail("""{"op": "place_copy", "prefab": "c", "position": [0,0,0]}""");
        Assert.Equal("prefab_cycle", error.Code);
        Assert.Contains("prefabs/a.prefab → prefabs/c.prefab → prefabs/b.prefab → prefabs/a.prefab", error.Message);
        Assert.Contains("prefabs/a.prefab → prefabs/a.prefab", a.Fail("""{"op": "place_copy", "prefab": "a", "position": [0,0,0]}""").Message);

        // The same by saving a level under the name of something it uses.
        var level = new Level(_host);
        level.Do("""{"op": "place_copy", "prefab": "c", "position": [0,0,0]}""");
        var bytes = File.ReadAllBytes(Full("prefabs/a.prefab"));
        Assert.Equal("prefab_cycle", Assert.Throws<LevelEditException>(() => _host.Documents.Save(level.Document, "prefabs/a.prefab", true)).Code);
        Assert.Equal(bytes, File.ReadAllBytes(Full("prefabs/a.prefab")));
    }

    [Fact]
    public void AFileFromOutsideThatContainsItselfIsAPlaceholderWithTheChain()
    {
        Make("a");
        Make("b", "a");
        Make("outer", "b");
        Make("fine");
        var level = new Level(_host);
        level.Do("""[{"op": "place_copy", "prefab": "outer", "position": [0,0,0]}, {"op": "place_copy", "prefab": "fine", "position": [5,0,0]}]""");
        Outside(level.Document, () => Write("a", "b"));

        var problem = Assert.Single(level.Document.PrefabProblems());
        Assert.Equal("outer-1", level.Document.NameOf(problem.Copy));
        Assert.Contains("prefabs/b.prefab contains itself: prefabs/b.prefab → prefabs/a.prefab → prefabs/b.prefab".Replace("prefabs/b.prefab contains", "\"prefabs/b.prefab\" contains"), problem.Problem);
        // The rest of the outer one is still there.
        Assert.Equal([false, true], level.Document.PiecesOf(level.Document.Objects()[0]).Select(piece => piece.IsPlaceholder));

        // Opening the file itself works, so that somebody can repair it.
        var broken = OpenLevel("prefabs/a.prefab");
        Assert.Single(broken.Document.PrefabProblems());
        broken.Do("""{"op": "delete", "objects": ["part-1"]}""");
        _host.Documents.Save(broken.Document);
        Prefabs.Update(level.Document);
        Assert.Empty(level.Document.PrefabProblems());

        Write("self", "self");
        Assert.Contains("prefabs/self.prefab → prefabs/self.prefab", level.Fail("""{"op": "place_copy", "prefab": "self", "position": [0,0,0]}""").Message);
    }

    [Fact]
    public void PrefabsInsideEachOtherHaveALimitedDepth()
    {
        Make("p1");
        for (var i = 2; i <= 9; i++)
        {
            Write($"p{i}", $"p{i - 1}");
        }

        var level = new Level(_host);
        level.Do("""{"op": "place_copy", "prefab": "p8", "position": [0,0,0]}""");
        Assert.Equal("p8-1/part-1/part-1/part-1/part-1/part-1/part-1/part-1/block", Assert.Single(level.Document.PiecesOf(level.Document.Objects()[0])).Name);
        Assert.Contains("more than 8 deep", level.Fail("""{"op": "place_copy", "prefab": "p9", "position": [0,0,0]}""").Message);
        Assert.Contains("more than 8 deep", level.Fail("""{"op": "make_prefab", "objects": ["p8-1"], "prefab": "p10"}""").Message);
        Assert.False(File.Exists(Full("prefabs/p10.prefab")));
    }

    [Fact]
    public void AFileThatStandsForBillionsOfObjectsIsRefusedAtOnce()
    {
        // Each contains the one before a hundred times: 100 to the power of 6.
        Make("p1");
        for (var i = 2; i <= 7; i++)
        {
            Write($"p{i}", [.. Enumerable.Repeat($"p{i - 1}", 100)]);
        }

        Directory.CreateDirectory(Full("levels"));
        File.WriteAllText(Full("levels/bomb.level"), File.ReadAllText(Full("prefabs/p7.prefab")).Replace("fluint_prefab", "fluint_level").Replace("p6", "p7"));
        Level? level = null;
        var work = Measured.Bytes(() =>
        {
            level = OpenLevel("levels/bomb.level");
            Assert.Contains("more than 20,000 objects", level.Document.PrefabProblems()[0].Problem);
            _host.Queries.Describe(level.Document);
        });
        Assert.InRange(work, 0, 10_000_000);
        Assert.True(level!.Document.PiecesOf(level.Document.Objects()[0]).Count() < 1000);
    }

    [Fact]
    public void ALevelShowsALimitedNumberOfObjectsAndAnEditCannotGoBeyond()
    {
        Make("p1");
        Write("p2", [.. Enumerable.Repeat("p1", 100)]);
        Write("p3", [.. Enumerable.Repeat("p2", 60)]);
        var level = new Level(_host);
        level.Do("""{"op": "place_copy", "prefab": "p3", "position": [0,0,0]}""");
        var before = level.State();
        Assert.Equal("too_many_objects", level.Fail("""{"op": "duplicate", "objects": ["p3-1"], "count": 170}""").Code);
        Assert.Equal(before, level.State());
        Assert.Empty(level.Document.PrefabProblems());

        // A level from outside opens, with placeholders for what is too much.
        level.Do("""{"op": "duplicate", "objects": ["p3-1"], "count": 60}""");
        _host.Documents.Save(level.Document, "levels/large.level");
        Write("p2", [.. Enumerable.Repeat("p1", 300)]);
        var large = OpenLevel("levels/large.level");
        Assert.Contains("p3-61", large.Document.PrefabProblems().Select(item => large.Document.NameOf(item.Copy)));
    }

    [Fact]
    public void AMissingPrefabLosesNothingAndComesBackWithTheFile()
    {
        var level = WithPrefab();
        level.Do("""{"op": "place_copy", "prefab": "door", "name": "second", "position": [1,0,0], "size": [1,2,1]}""");
        _host.Documents.Save(level.Document, "levels/house.level");
        var (text, look) = (File.ReadAllText(Full("levels/house.level")), Look(level.Document));
        Outside(level.Document, () => File.Move(Full(DoorPath), Full("door.txt")));

        var opened = OpenLevel("levels/house.level");
        foreach (var document in new[] { level.Document, opened.Document })
        {
            Assert.Equal(["door", "second"], document.PrefabProblems().Select(item => document.NameOf(item.Copy)));
            Assert.All(document.PrefabProblems(), item => Assert.Equal($"There is no prefab \"{DoorPath}\".", item.Problem));
            var piece = Assert.Single(document.PiecesOf(document.FindByName("door")[0]));
            Assert.True(piece.IsPlaceholder);
            Assert.NotNull(piece.Solid);
            Assert.False(document.IsModified);
        }

        // It can still be moved, saved and is reported, but only once for both.
        var finding = Assert.Single(_host.Packet.GetSingleton<ILevelChecker>().Check(opened.Document).Findings, finding => finding.Rule == "prefab");
        Assert.Equal(["door", "second"], finding.Objects);
        Assert.Equal("unusable_prefab", opened.Fail("""{"op": "detach_copy", "objects": ["door"]}""").Code);
        Assert.Equal("unusable_prefab", opened.Fail("""{"op": "resize", "objects": ["door"], "min": [0,0,0], "max": [1,1,1]}""").Code);
        var missing = opened.Fail("""{"op": "place_copy", "prefab": "door", "position": [0,0,0]}""");
        Assert.Equal("unknown_prefab", missing.Code);
        opened.Do("""{"op": "translate", "objects": ["door"], "by": [1,0,0]}""");
        opened.Do("""{"op": "translate", "objects": ["door"], "by": [-1,0,0]}""");
        _host.Documents.Save(opened.Document);
        Assert.Equal(text, File.ReadAllText(Full("levels/house.level")));

        Outside(opened.Document, () => File.Move(Full("door.txt"), Full(DoorPath)));
        Prefabs.Update(level.Document);
        Assert.Equal(look, Look(opened.Document));
        Assert.Equal(look, Look(level.Document));
        Assert.Empty(opened.Document.PrefabProblems());
    }

    [Fact]
    public void ADamagedPrefabSaysTheLine()
    {
        var level = WithPrefab();
        Outside(level.Document, () => File.WriteAllLines(Full(DoorPath), [.. File.ReadAllLines(Full(DoorPath))[..2], "{\"id\":", ""]));
        Assert.Contains("line 3", Assert.Single(level.Document.PrefabProblems()).Problem);
        Assert.Contains("prefab", Assert.Single(level.Document.PrefabProblems()).Problem);
        Assert.Contains("line 3", level.Info("door").PrefabProblem);
        Assert.Equal("unusable_prefab", level.Fail("""{"op": "place_copy", "prefab": "door", "position": [0,0,0]}""").Code);
    }

    [Fact]
    public void AnotherPrefabIsNotReplacedByAccident()
    {
        var level = WithPrefab();
        var bytes = File.ReadAllBytes(Full(DoorPath));
        var error = level.Fail("""{"op": "make_prefab", "objects": ["ground"], "prefab": "door"}""");
        Assert.Equal("file_exists", error.Code);
        Assert.Contains("place_copy", error.Hint);
        Assert.Equal(bytes, File.ReadAllBytes(Full(DoorPath)));
        var outside = _host.Editor.ExecuteJson(level.Session, """{"op": "make_prefab", "objects": ["ground"], "prefab": "../ground"}""");
        Assert.False(outside.Ok);
        Assert.False(File.Exists(Path.Combine(_folder, "..", "ground.prefab")));
    }

    [Fact]
    public void SizeAndPathFromOutsideCanBeAnything()
    {
        Make("crate");
        var level = new Level(_host);
        level.Do("""{"op": "place_copy", "prefab": "crate", "position": [0,0,0], "size": [2,2,2]}""");
        _host.Documents.Save(level.Document, "levels/x.level");
        var text = File.ReadAllText(Full("levels/x.level"));
        foreach (var (from, to) in new[] { ("[2,2,2]", "[0,2,2]"), ("[2,2,2]", "[1e30,2,2]"), ("prefabs/crate.prefab", "../../secret.prefab"), ("prefabs/crate.prefab", "levels/x.level") })
        {
            File.WriteAllText(Full("levels/x.level"), text.Replace(from, to));
            var opened = OpenLevel("levels/x.level");
            Assert.Single(opened.Document.PrefabProblems());
            Assert.True(Assert.Single(opened.Document.PiecesOf(opened.Document.Objects()[0])).IsPlaceholder);
            _host.Queries.Describe(opened.Document);
        }

        File.WriteAllText(Full("levels/x.level"), text.Replace("\"prefabs/crate.prefab\"", "null"));
        Assert.Contains("line 2", Assert.Throws<LevelEditException>(() => _host.Documents.Open("levels/x.level")).Message);
    }

    [Fact]
    public void RaysBoxesAndComparisonsSeeWhatIsInCopies()
    {
        var level = WithPrefab();
        var hit = _host.Queries.Raycast(level.Document, new Vector3(5, 1, 10), new Vector3(0, 0, -1))[0];
        Assert.Equal((level.Info("door").Id, "door/leaf"), (hit.Id, hit.Name));
        var door = level.Document.FindByName("door")[0];
        Assert.Contains(door, _host.Queries.InBox(level.Document, new LevelBounds(new Vector3(4.05f, 1, 2), new Vector3(4.5f, 1.5f, 4))));
        Assert.DoesNotContain(door, _host.Queries.InBox(level.Document, new LevelBounds(new Vector3(6.5f, 1, 2), new Vector3(7, 1.5f, 4))));
        Assert.Equal([door], _host.Queries.InBox(level.Document, new LevelBounds(new Vector3(3, -0.5f, 2), new Vector3(7, 3, 4)), true));
        level.Do("""{"op": "create_box", "name": "box", "min": [4.5,1,2.5], "max": [5,1.5,3.5]}""");
        Assert.Equal(SolidRelation.Overlapping, _host.Queries.Compare(level.Document, door, level.Document.FindByName("box")[0]).Relation);
        Assert.Equal(new LevelBounds(new Vector3(4, 0, 2.9f), new Vector3(6, 2.2f, 3.1f)), level.Info("door").Bounds);
        Assert.Equal(["", "grass", "oak", "paint"], _host.Queries.Describe(level.Document).Materials.Keys);
    }

    [Fact]
    public void TheCheckLooksIntoCopiesButNotAtThePrefabAgainForEachOfThem()
    {
        var level = WithPrefab();
        var checker = _host.Packet.GetSingleton<ILevelChecker>();
        level.Do("""{"op": "duplicate", "objects": ["door"], "offset": [0,0,5]}""");
        Assert.Empty(checker.Check(level.Document).Findings);

        level.Do("""{"op": "place_copy", "prefab": "door", "name": "same", "position": [5,0,3]}""");
        Assert.Equal(["door", "same"], Assert.Single(checker.Check(level.Document).Findings, finding => finding.Rule == "duplicate").Objects);
        level.Do("""{"op": "translate", "objects": ["same"], "by": [0,5,0]}""");
        Assert.Equal(["same"], Assert.Single(checker.Check(level.Document).Findings, finding => finding.Rule == "floating").Objects);
        level.Do("""{"op": "delete", "objects": ["same"]}""");
        level.Do("""{"op": "create_box", "name": "crate", "min": [4.5,0,2.5], "max": [5.5,2,3.5]}""");
        Assert.Contains(checker.Check(level.Document).Findings, finding => finding.Rule == "overlap" && finding.Objects.Contains("door/leaf"));

        // In a copy, a doorway is looked at like any other.
        var normal = WithDoor();
        level.Do("""{"op": "delete", "objects": ["crate", "door-1"]}""");
        Assert.Equal(Doors(normal).Select(text => text.Replace("door.frame", "door/frame")), Doors(level));
        Assert.Single(Doors(level));

        string[] Doors(Level any)
        {
            return [.. checker.Check(any.Document, ["door"], new Dictionary<string, double> { ["door.min_width"] = 2 }).Findings.Select(finding => finding.Message)];
        }
    }

    [Fact]
    public void GltfWritesTheContentAndSharesOneMeshBetweenCopies()
    {
        var level = WithPrefab();
        level.Do("""{"op": "rotate", "objects": ["door"], "degrees": 30}""");
        level.Do("""{"op": "duplicate", "objects": ["door"], "offset": [0,0,2], "count": 9}""");
        level.Do("""{"op": "place_copy", "prefab": "door", "name": "large", "position": [9,0,0], "size": [2,2,2]}""");
        var result = _host.Export.Export(level.Document, "gltf");
        Assert.Empty(result.Warnings);
        var gltf = JsonDocument.Parse(result.Files[0].Content).RootElement;
        var nodes = gltf.GetProperty("nodes").EnumerateArray().ToList();
        Assert.Equal(1 + 11 * 4, nodes.Count);
        Assert.Equal(1 + 2 + 2, gltf.GetProperty("meshes").GetArrayLength()); // The ground, and frame and leaf in two sizes.

        var door = nodes.Single(node => node.GetProperty("name").GetString() == "door-3");
        Assert.Equal((DoorPath, "copy"), (door.GetProperty("extras").GetProperty("fluint_prefab").GetString(), door.GetProperty("extras").GetProperty("fluint_kind").GetString()));
        Assert.True(door.TryGetProperty("rotation", out _));
        var parts = door.GetProperty("children").EnumerateArray().Select(index => nodes[index.GetInt32()]).ToList();
        Assert.Equal(["door-3/frame", "door-3/leaf", "door-3/lamp"], parts.Select(part => part.GetProperty("name").GetString()));
        Assert.All(parts, part => Assert.False(part.TryGetProperty("rotation", out _))); // The copy is turned, not each part again.
        Assert.Equal(5, parts[2].GetProperty("extras").GetProperty("power").GetInt32());

        // A format without hierarchy gets the same places in the world.
        var scene = _host.Export.BuildScene(level.Document);
        foreach (var node in scene.Nodes.Where(node => node.Local != null))
        {
            var expected = scene.Nodes[node.Parent].Pose.ToWorld(node.Local!.Value);
            Assert.True((expected.Position - node.Pose.Position).Length() < 1e-5f);
        }

        File.Delete(Full(DoorPath));
        Outside(level.Document, () => File.WriteAllText(Full("prefabs/other.txt"), ""));
        var without = _host.Export.Export(level.Document, "obj");
        Assert.Contains("11 copies are not complete", without.Warnings[0]);
        Assert.DoesNotContain("missing", System.Text.Encoding.UTF8.GetString(without.Files[0].Content));
    }

    [Fact]
    public void BentAndManyCorneredFacesStayWhole()
    {
        var level = new Level(_host);
        level.Do("""
                 [{"op": "create_box", "name": "tent", "min": [0,0,0], "max": [2,1,2]},
                  {"op": "create_cylinder", "name": "post", "min": [3,0,0], "max": [4,2,1], "sides": 24}]
                 """);
        var top = level.Solid("tent").Vertices.First(vertex => vertex.Position.Y > 0).Id;
        level.Do($$"""{"op": "move_elements", "object": "tent", "vertices": [{{top}}], "by": [0,0.7,0]}""");
        var faces = Faces();
        level.Do("""{"op": "make_prefab", "objects": ["tent", "post"], "prefab": "tent"}""");
        Assert.Equal(faces, Faces());
        level.Do("""{"op": "scale", "objects": ["tent-1"], "factor": [2,1,-1]}""");
        Assert.Equal(faces, Faces());
        Assert.NotEmpty(ObjFaces());
        Assert.Equal(faces, ObjFaces().Select(line => line.Split(' ').Length - 1).Order());
        level.Do("""{"op": "detach_copy", "objects": ["tent-1"]}""");
        Assert.Equal(faces, Faces());

        int[] Faces()
        {
            return [.. level.Document.Objects().SelectMany(entity => level.Document.PiecesOf(entity)).SelectMany(piece => piece.Solid!.Faces).Select(face => face.Vertices.Length).Order()];
        }

        string[] ObjFaces()
        {
            return [.. System.Text.Encoding.UTF8.GetString(_host.Export.Export(level.Document, "obj").Files[0].Content).Split('\n').Where(line => line.StartsWith("f ", StringComparison.Ordinal))];
        }
    }

    [Fact]
    public void HundredsOfCopiesAreFast()
    {
        var level = WithPrefab();
        var place = Measure(() => level.Do("""{"op": "duplicate", "objects": ["door"], "offset": [0,0,3], "count": 999}"""), 200_000_000);
        var move = Measure(() => level.Do("""{"op": "translate", "objects": ["door-500"], "by": [1,0,0]}"""), 1_000_000);
        var idle = Measure(() =>
        {
            for (var i = 0; i < 1000; i++)
            {
                Prefabs.Update(level.Document);
            }
        }, 2_000_000);
        var prefab = OpenLevel(DoorPath);
        prefab.Do("""{"op": "create_box", "name": "handle", "min": [0.7,1,0], "max": [0.8,1.1,0.5]}""");
        _host.Documents.Save(prefab.Document);
        var change = Measure(() => Assert.True(Prefabs.Update(level.Document)), 1_000_000);
        var pieces = Measure(() => Assert.Equal(4001, level.Document.Objects().Sum(entity => level.Document.PiecesOf(entity).Count())), 5_000_000);
        var export = Measure(() => _host.Export.Export(level.Document, "glb"), 80_000_000);
        _host.Documents.Save(level.Document, "levels/street.level");
        var open = Measure(() => _host.Documents.Open("levels/street.level"), 12_000_000);
        _output.WriteLine(FormattableString.Invariant(
            $"1000 copies: place {place:0.0} ms, move one {move:0.0} ms, 1000 frames without a change {idle:0.0} ms, prefab changed {change:0.0} ms, all pieces {pieces:0.0} ms, glb {export:0.0} ms, open {open:0.0} ms, file {new FileInfo(Full("levels/street.level")).Length / 1000} kB"));
        Measured.Under(1000, change, "change");
        Measured.Under(1000, move, "move");
        Measured.Under(1000, idle, "idle");
        Measured.Under(3000, open, "open");
        Measured.Under(5000, export, "export");

        double Measure(Action action, long most, [CallerArgumentExpression(nameof(action))] string what = "")
        {
            var time = Stopwatch.StartNew();
            var work = Measured.Bytes(action);
            var took = time.Elapsed.TotalMilliseconds;
            _output.WriteLine($"{work / 1000} kB: {what}");
            Assert.True(work < most, $"{work} bytes and not {most}: {what}");
            return took;
        }
    }

    [Fact]
    public void PicturesShowCopies()
    {
        var level = WithPrefab();
        var with = _host.Renderer.Render(level.Document, new LevelViewOptions { View = LevelView.Front });
        level.Do("""{"op": "arrange", "objects": ["door"], "hidden": true}""");
        var without = _host.Renderer.Render(level.Document, new LevelViewOptions { View = LevelView.Front });
        Assert.NotEqual(with.Pixels, without.Pixels);
    }

    [Fact]
    public void AfterRandomEditsUndoLeadsBack()
    {
        Make("crate");
        Make("stack", "crate", "crate");
        var random = new Random(7);
        var level = new Level(_host);
        level.Do("""{"op": "place_copy", "prefab": "stack", "position": [0,0,0]}""");
        var states = new Stack<string>([level.State()]);
        for (var i = 0; i < 150; i++)
        {
            var names = level.Document.Objects().Select(level.Document.NameOf).ToList();
            var name = names[random.Next(names.Count)];
            var numbers = $"[{random.Next(-3, 4)},{random.Next(-3, 4)},{random.Next(-3, 4)}]";
            var result = _host.Editor.ExecuteJson(level.Session, random.Next(8) switch
            {
                0 => $$"""{"op": "place_copy", "prefab": "crate", "position": {{numbers}}}""",
                1 => $$"""{"op": "translate", "objects": ["{{name}}"], "by": {{numbers}}}""",
                2 => $$"""{"op": "rotate", "objects": ["{{name}}"], "degrees": {{random.Next(1, 8) * 45}}, "axis": "{{"xyz"[random.Next(3)]}}"}""",
                3 => $$"""{"op": "scale", "objects": ["{{name}}"], "factor": [-1,2,1]}""",
                4 => $$"""{"op": "duplicate", "objects": ["{{name}}"], "offset": {{numbers}}}""",
                5 => $$"""{"op": "detach_copy", "objects": ["{{name}}"]}""",
                6 => $$"""{"op": "make_prefab", "objects": ["{{name}}"], "prefab": "made-{{i}}"}""",
                _ => $$"""{"op": "group", "objects": ["{{name}}"]}"""
            });
            Assert.NotEqual("operation_failed", result.Error?.Code);
            if (result is { Ok: true, Label: not null })
            {
                states.Push(level.State());
            }
        }

        Assert.True(states.Count > 60, $"{states.Count}");
        _host.Documents.Save(level.Document, "levels/random.level");
        Assert.Equal(level.State(), OpenLevel("levels/random.level").State());
        while (states.Count > 1 && level.Session.History.Undo.Count > 1)
        {
            Assert.Equal(states.Pop(), level.State());
            _host.Editor.Undo(level.Session);
        }

        Assert.Equal(states.Pop(), level.State());
    }
}
