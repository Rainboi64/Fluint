//
// LivingTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;
using Xunit;

namespace Fluint.Scripts.Tests;

/// <summary>Living objects in a level: they grow in the background, stay changed, and are never saved as pieces.</summary>
public sealed class LivingTests : IDisposable
{
    private const string Slow = """
        {"fluint_script":1}
        {"variable":"width","type":"number","default":1,"setting":true}
        {"name":"seed","box":"grow-from-point","then":"wait"}
        {"name":"wait","box":"test-gate","then":"piece"}
        {"name":"width","box":"get:width"}
        {"name":"piece","box":"make-block","set":{"long":3,"deep":1},"from":{"at":"seed.place","thick":"width"}}
        """;

    private readonly ScriptHost _host = new(typeof(Gate));

    public LivingTests()
    {
        Gate.Open.Set();
        _host.Write("scripts/tree.script", ScriptHost.Sample("leafy-tree"));
    }

    private LevelDocument Level => _host.Level;

    private IPrefabs Prefabs => _host.Packet.GetSingleton<IPrefabs>();

    public void Dispose()
    {
        Gate.Open.Set();
        _host.Dispose();
    }

    private Entity Plant(string settings = "{\"Levels\":2}", string name = "oak")
    {
        _host.Do($$"""{"op":"grow","script":"tree","position":[10,0,0],"seed":3,"settings":{{settings}},"name":"{{name}}"}""");
        return Grown(name);
    }

    private Entity Grown(string name = "oak")
    {
        Prefabs.Update(Level, TimeSpan.MaxValue);
        return Find(name);
    }

    private Entity Find(string name)
    {
        return Assert.Single(Level.FindByName(name));
    }

    private Growth Of(string name = "oak")
    {
        return Level.Growths.Of(Level.IdOf(Find(name)));
    }

    private string Fail(string json)
    {
        var before = _host.State();
        var result = _host.Editor.ExecuteJson(_host.Session, json);
        Assert.False(result.Ok);
        Assert.Equal(before, _host.State());
        return $"{result.Error!.Code}: {result.Error.Message} {result.Error.Hint}";
    }

    private void Undo()
    {
        Assert.True(_host.Editor.Undo(_host.Session).Ok);
        Prefabs.Update(Level, TimeSpan.MaxValue);
    }

    private List<string> Shown(string name = "oak")
    {
        return [.. Level.PiecesOf(Find(name)).Select(piece => piece.Name)];
    }

    [Fact]
    public void ATreeStandsInTheLevelAndOnlyItsRecipeIsSaved()
    {
        var oak = Plant();
        Assert.Equal(LevelObjectKind.Living, Level.KindOf(oak));
        Assert.Equal(1 + 3 + 9 + 18, Of().Pieces.Length);
        Assert.Contains("oak/trunk/branch 1/branch 2", Shown());
        var box = Level.BoundsOf(oak)!.Value;
        Assert.InRange(box.Min.Y, -0.5f, 0.5f);
        Assert.InRange(box.Max.Y, 2, 9);
        Assert.InRange(box.Center.X, 7, 13);

        var documents = _host.Packet.GetSingleton<ILevelDocuments>();
        documents.Save(Level, "levels/garden.level");
        var text = System.Text.Encoding.UTF8.GetString(_host.Project.Read("levels/garden.level"));
        Assert.Contains("fluint.grown", text);
        Assert.DoesNotContain("trunk/branch 1", text);
        Assert.True(text.Length < 3000, $"{text.Length} characters");

        var again = documents.Open("levels/garden.level");
        Prefabs.Update(again, TimeSpan.MaxValue);
        Assert.Equal(Of().Pieces.ToList(), again.Growths.Of(Level.IdOf(oak)).Pieces.ToList());
    }

    [Fact]
    public void ItGrowsInTheBackgroundAndTheOldFormStays()
    {
        _host.Write("scripts/slow.script", Slow);
        _host.Do("""{"op":"grow","script":"slow","position":[0,0,0],"name":"slow"}""");
        Assert.Equal(1, Grown("slow") is var slow ? Level.BoundsOf(slow)!.Value.Size.X : 0);

        Gate.Open.Reset();
        _host.Do("""{"op":"set_growth","objects":["slow"],"settings":{"width":2}}""");
        Prefabs.Update(Level);
        Assert.True(Of("slow").IsGrowing); // The gate is closed, so nobody has waited for it.
        Assert.Equal(1, Level.BoundsOf(slow)!.Value.Size.X);

        Gate.Open.Set();
        Assert.Equal(2, Level.BoundsOf(Grown("slow"))!.Value.Size.X);
        Assert.False(Of("slow").IsGrowing);
        Undo();
        Assert.Equal(1, Level.BoundsOf(slow)!.Value.Size.X);
        Assert.Single(_host.Session.History.Undo); // Only the recipe is a step.
    }

    [Fact]
    public void ThingsWithTheSameRecipeGrowOnceAndShareWhatHasGrown()
    {
        _host.Write("scripts/slow.script", Slow);
        Gate.Open.Reset();
        Gate.Runs = 0;
        foreach (var name in new[] { "a", "b", "c" })
        {
            _host.Do($$"""{"op":"grow","script":"slow","position":[0,0,0],"seed":1,"name":"{{name}}"}""");
        }

        Prefabs.Update(Level);
        _host.Do("""{"op":"delete","objects":["a"]}"""); // It was the first to ask for it, and the others still wait for it.
        Prefabs.Update(Level);
        Gate.Open.Set();
        Grown("b");
        Assert.Equal(1, Gate.Runs);
        Assert.Single(Of("b").Pieces);
        Assert.Same(Level.ContentOf(Find("b")), Level.ContentOf(Find("c")));

        // One that is added later gets it too, and one that is different has its own.
        _host.Do("""{"op":"grow","script":"slow","position":[5,0,0],"seed":1,"name":"d"}""");
        _host.Do("""{"op":"set_growth","objects":["c"],"settings":{"width":2}}""");
        Grown("d");
        Assert.Equal(2, Gate.Runs);
        Assert.Same(Level.ContentOf(Find("b")), Level.ContentOf(Find("d")));
        Assert.NotSame(Level.ContentOf(Find("b")), Level.ContentOf(Find("c")));
    }

    [Fact]
    public void ManyQuickChangesEndWithTheLastOne()
    {
        Plant();
        for (var i = 0; i < 60; i++)
        {
            _host.Do($$"""{"op":"set_growth","objects":["oak"],"settings":{"Levels":5,"Height":{{4 + i % 20}} } }""");
            Prefabs.Update(Level);
        }

        Grown();
        var last = Of();
        _host.Do($$"""{"op":"grow","script":"tree","position":[0,0,0],"seed":3,"settings":{"Levels":5,"Height":{{4 + 59 % 20}} },"name":"same"}""");
        Grown("same");
        Assert.Equal(last.Pieces.ToList(), Of("same").Pieces.ToList());
        Assert.Equal(1, last.Progress);
    }

    [Fact]
    public void APieceChangedByHandSurvivesAndALostOneComesBack()
    {
        Plant();
        _host.Do("""{"op":"change_piece","object":"oak","pieces":["trunk/branch 3/branch 1"],"material":"gold"}""");
        var changed = Level.Growths.ChangeOf(Level.IdOf(Find("oak")), new PieceName("trunk/branch 3/branch 1"))!.Value;
        Assert.Equal("oak.trunk.branch 3.branch 1", Level.NameOf(changed));
        Assert.DoesNotContain("oak/trunk/branch 3/branch 1", Shown());
        Assert.All(Level.PiecesOf(changed).First().Solid!.Faces, face => Assert.Equal("gold", face.Material));
        Assert.Equal(["trunk/branch 3/branch 1", "trunk/branch 3/branch 1/leaves 1", "trunk/branch 3/branch 1/leaves 2"], Level.PiecesOf(changed).Select(piece => piece.Name[(piece.Name.IndexOf('/') + 1)..]));

        _host.Do("""{"op":"set_growth","objects":["oak"],"settings":{"Height":9}}""");
        Grown();
        Assert.True(Level.Growths.TryGetPiece(changed, out _, out var piece));
        Assert.Equal(piece.Size.Y, Level.PiecesOf(changed).First().Solid!.Bounds()!.Value.Size.Y, 4); // The rest still grows.

        _host.Do("""{"op":"set_growth","objects":["oak"],"settings":{"Branches":2}}""");
        Grown();
        Assert.Equal([new PieceName("trunk/branch 3/branch 1")], Of().Lost);
        Assert.Empty(Level.PiecesOf(changed));
        Assert.Contains("trunk/branch 3/branch 1", Level.Growths.LostText(Find("oak")));
        Assert.Equal("lost", _host.Packet.GetSingleton<ILevelQueries>().Describe(Level, changed).PieceState);

        _host.Do("""{"op":"set_growth","objects":["oak"],"settings":{"Branches":3}}""");
        Grown();
        Assert.Empty(Of().Lost);
        Assert.Equal("gold", Level.PiecesOf(changed).First().Solid!.Faces[0].Material);
    }

    [Fact]
    public void EveryChangeIsOneUndoStep()
    {
        Plant();
        var states = new List<(string State, string Shown)>();
        string[] steps =
        [
            """{"op":"set_growth","objects":["oak"],"new_seed":true}""",
            """{"op":"set_growth","objects":["oak"],"settings":{"Branches":4}}""",
            """{"op":"change_piece","object":"oak","pieces":["trunk"],"size":[1,2,1]}""",
            """{"op":"change_piece","object":"oak","pieces":["trunk/branch 1","trunk/branch 2/branch 1"],"removed":true}""",
            """{"op":"change_piece","object":"oak","pieces":["trunk/branch 3/branch 1"],"position":[12,4,0]}""",
            """{"op":"change_piece","object":"oak","pieces":["trunk/branch 3"],"rotation":[0,30,20]}""",
            """{"op":"translate","objects":["oak"],"by":[1,0,0]}""",
            """{"op":"delete","objects":["oak.trunk.branch 3"]}""",
            """{"op":"delete","objects":["oak.trunk.branch 3"]}""",
            """{"op":"bring_back_piece","object":"oak","pieces":["trunk/branch 1"]}""",
            """{"op":"make_plain","objects":["oak"]}""",
            """{"op":"delete","objects":["oak"]}"""
        ];
        foreach (var step in steps)
        {
            states.Add((_host.State(), All()));
            _host.Do(step);
            Prefabs.Update(Level, TimeSpan.MaxValue);
        }

        Assert.Empty(Level.Objects());
        foreach (var (state, shown) in Enumerable.Reverse(states))
        {
            Undo();
            Assert.Equal(state, _host.State());
            Assert.Equal(shown, All());
        }

        string All()
        {
            return string.Join('\n', Level.Objects().SelectMany(entity => Level.PiecesOf(entity)).Select(piece => $"{piece.Name} {piece.Bounds()}").Order(StringComparer.Ordinal));
        }
    }

    [Fact]
    public void MakingItPlainChangesNothingToSee()
    {
        Plant();
        _host.Do("""{"op":"rotate","objects":["oak"],"degrees":30}""");
        _host.Do("""{"op":"change_piece","object":"oak","pieces":["trunk/branch 2"],"position":[0,5,0]}""");
        _host.Do("""{"op":"change_piece","object":"oak","pieces":["trunk/branch 1"],"removed":true}""");
        var before = Boxes();
        _host.Do("""{"op":"make_plain","objects":["oak"]}""");
        Assert.Equal(LevelObjectKind.Group, Level.KindOf(Find("oak")));
        Assert.Equal(before, Boxes());
        Assert.False(Level.Growths.HasAny);
        Assert.Equal(LevelObjectKind.Solid, Level.KindOf(Find("oak.trunk.branch 2.branch 1")));

        List<string> Boxes()
        {
            return [.. Level.Objects().SelectMany(entity => Level.PiecesOf(entity)).Select(piece => $"{piece.Bounds()} {piece.Solid!.Faces[0].Material}").Order(StringComparer.Ordinal)];
        }
    }

    [Fact]
    public void DeletingAChangedPieceRemovesItAndOnceMoreBringsItBack()
    {
        Plant();
        _host.Do("""{"op":"change_piece","object":"oak","pieces":["trunk/branch 1"],"material":"gold"}""");
        _host.Do("""{"op":"delete","objects":["oak.trunk.branch 1"]}""");
        Assert.Empty(Level.PiecesOf(Find("oak.trunk.branch 1")));
        Assert.DoesNotContain("oak/trunk/branch 1", Shown());
        _host.Do("""{"op":"delete","objects":["oak.trunk.branch 1"]}""");
        Assert.Contains("oak/trunk/branch 1", Shown());
    }

    private List<string> Everything()
    {
        return [.. Level.Objects().SelectMany(entity => Level.PiecesOf(entity)).Select(piece => piece.Name).Order(StringComparer.Ordinal)];
    }

    // Where each piece is, by its own name. The names have the object in front that they belong to.
    private Dictionary<string, Pose> Places()
    {
        return Level.Objects().SelectMany(entity => Level.PiecesOf(entity)).Where(piece => piece.Name.Contains('/')).ToDictionary(piece => piece.Name[(piece.Name.IndexOf('/') + 1)..], piece => piece.Pose);
    }

    private static void AssertNear(Vector3 expected, Vector3 actual)
    {
        Assert.True((expected - actual).Length() < 1e-3f, $"{actual} and not {expected}");
    }

    [Theory]
    [InlineData("branch 1/leaves 2", "branch 1", true)]
    [InlineData("branch 1/branch 2/leaves 2", "branch 1", true)]
    [InlineData("branch 10", "branch 1", false)]
    [InlineData("branch 10/leaves 1", "branch 1", false)]
    [InlineData("branch 1", "branch 1", false)]
    [InlineData("branch 1", "", false)]
    public void ANameIsOnAnotherByWholeSteps(string name, string other, bool expected)
    {
        Assert.Equal(expected, new PieceName(name).IsOn(new PieceName(other)));
    }

    [Fact]
    public void ARemovedPieceTakesAllThatGrowsOnItAlong()
    {
        Plant("{\"Levels\":3,\"Branches\":11}");
        var all = Everything();
        _host.Do("""{"op":"change_piece","object":"oak","pieces":["trunk/branch 1/branch 2/branch 3"],"material":"gold"}""");
        var gold = Find("oak.trunk.branch 1.branch 2.branch 3");
        _host.Do("""{"op":"change_piece","object":"oak","pieces":["trunk/branch 1/branch 2"],"removed":true}""");
        Assert.Equal(2, Level.MembersOf(Find("oak")).Count); // One object, and the golden one from before.
        Check();
        Assert.Equal(all.Count - 1 - 11 - 22, Everything().Count);
        Assert.Contains("oak/trunk/branch 1", Shown());
        Assert.Contains("oak/trunk/branch 1/branch 1/branch 1/leaves 1", Shown());
        Assert.Equal(ChangeState.RemovedWithParent, Level.Growths.StateOf(gold));
        Assert.Empty(Of().Lost);
        Assert.Null(Level.Growths.LostText(Find("oak")));
        Assert.Contains("removed with", _host.Packet.GetSingleton<ILevelQueries>().Describe(Level, gold).PieceState);

        foreach (var step in (string[])["""{"op":"set_growth","objects":["oak"],"new_seed":true}""", """{"op":"set_growth","objects":["oak"],"settings":{"Height":9,"Branches":12}}"""])
        {
            _host.Do(step);
            Grown();
            Check();
        }

        var documents = _host.Packet.GetSingleton<ILevelDocuments>();
        documents.Save(Level, "levels/garden.level");
        var again = documents.Open("levels/garden.level");
        Prefabs.Update(again, TimeSpan.MaxValue);
        Assert.Equal(Everything(), again.Objects().SelectMany(entity => again.PiecesOf(entity)).Select(piece => piece.Name).Order(StringComparer.Ordinal));
        var nodes = _host.Packet.GetSingleton<ILevelExport>().BuildScene(Level).Nodes;
        Assert.Equal(Everything().Count, nodes.Count(node => node.Mesh != null));

        _host.Do("""{"op":"bring_back_piece","object":"oak","pieces":["trunk/branch 1/branch 2"]}""");
        Assert.Contains("oak/trunk/branch 1/branch 2/branch 1/leaves 1", Shown());
        Assert.Equal("gold", Level.PiecesOf(gold).First().Solid!.Faces[0].Material);
        Assert.Equal(1 + 12 + 144 + 1728 + 3456, Everything().Count);

        void Check()
        {
            Assert.DoesNotContain("oak/trunk/branch 1/branch 2", Everything());
            Assert.DoesNotContain(Everything(), name => name.StartsWith("oak/trunk/branch 1/branch 2/", StringComparison.Ordinal));
            Assert.Contains("oak/trunk/branch 1/branch 10", Shown());
            Assert.Contains("oak/trunk/branch 11/branch 2", Shown());
            Assert.Empty(Level.PiecesOf(gold));
        }
    }

    [Fact]
    public void WhatIsOnANameThatIsNoPieceCanBeRemovedToo()
    {
        // Only the trunk and the leaves are pieces here, so "trunk/branch 1" is a name and nothing else.
        _host.Write("scripts/tree.script", """
            {"fluint_script":1}
            {"variable":"Levels","type":"whole","default":2,"setting":true}
            {"function":"Trunk","takes":[{"name":"Place","type":"place"}]}
            {"function":"Branch","takes":[{"name":"Place","type":"place"}]}
            {"name":"seed","box":"grow-from-point","then":"trunk"}
            {"name":"trunk","box":"call:Trunk","from":{"Place":"seed.place"}}
            {"in":"Trunk","name":"begin","box":"function","then":"wood"}
            {"in":"Trunk","name":"wood","box":"make-block","from":{"at":"begin.Place"},"then":"branches"}
            {"in":"Trunk","name":"branches","box":"repeat","set":{"times":3},"then":{"each":"branch"}}
            {"in":"Trunk","name":"branch","box":"call:Branch","from":{"Place":"wood.top"}}
            {"in":"Branch","name":"begin","box":"function","then":"twigs"}
            {"in":"Branch","name":"twigs","box":"repeat","set":{"times":6},"then":{"each":"leaf"}}
            {"in":"Branch","name":"leaf","box":"make-block","from":{"at":"begin.Place"}}
            """);
        Plant();
        Assert.Equal(1 + 18, Everything().Count);
        Assert.Contains("unknown_piece", Fail("""{"op":"change_piece","object":"oak","pieces":["trunk/branch 1"],"material":"gold"}"""));
        Assert.Contains("unknown_piece", Fail("""{"op":"change_piece","object":"oak","pieces":["trunk/branch 7"],"removed":true}"""));
        _host.Do("""{"op":"change_piece","object":"oak","pieces":["trunk/branch 1"],"removed":true}""");
        Assert.Equal(1 + 12, Everything().Count);
        Assert.Empty(Of().Lost);
        Assert.Equal(ChangeState.Removed, Level.Growths.StateOf(Find("oak.trunk.branch 1")));
        _host.Do("""{"op":"set_growth","objects":["oak"],"new_seed":true}""");
        Grown();
        Assert.Equal(1 + 12, Everything().Count);
        _host.Do("""{"op":"bring_back_piece","object":"oak"}""");
        Assert.Equal(1 + 18, Everything().Count);
    }

    [Fact]
    public void WhatGrowsOnAMovedPieceMovesAndTurnsWithIt()
    {
        Plant("{\"Levels\":3}");
        _host.Do("""{"op":"rotate","objects":["oak"],"degrees":40}""");
        _host.Do("""{"op":"change_piece","object":"oak","pieces":["trunk/branch 1/branch 2"],"material":"gold"}""");
        _host.Do("""{"op":"change_piece","object":"oak","pieces":["trunk/branch 1/branch 3"],"rotation":[0,0,0]}""");
        var before = Places();
        _host.Do("""{"op":"change_piece","object":"oak","pieces":["trunk/branch 1"]}""");
        var original = before;
        AssertPlaces(before, Places(), pose => pose);
        _host.Do("""{"op":"translate","objects":["oak.trunk.branch 1"],"by":[0,2,0]}""");
        AssertPlaces(before, Places(), pose => pose with { Position = pose.Position + new Vector3(0, 2, 0) });
        _host.Do("""{"op":"rotate","objects":["oak.trunk.branch 1","oak.trunk.branch 1.branch 2"],"degrees":90,"axis":"y","pivot":[10,0,0]}""");
        var turn = new Pose(new Vector3(10, 0, 0), Pose.About(LevelAxis.Y, 90)).ToWorld(new Pose(new Vector3(-10, 2, 0), Quaternion.Identity));
        AssertPlaces(before, Places(), turn.ToWorld);

        // The branch is still what the script says, only elsewhere, so all on it is still in the right place when it gets longer.
        _host.Do("""{"op":"set_growth","objects":["oak"],"settings":{"Height":9}}""");
        Grown();
        var (branch, twig) = (Find("oak.trunk.branch 1"), Places()["trunk/branch 1/branch 1"]);
        Assert.True(Level.Growths.TryGetPiece(branch, out _, out var piece));
        Assert.True(Level.Growths.Of(Level.IdOf(Find("oak"))).TryFind("trunk/branch 1/branch 1", out var grown));
        AssertNear(Level.PoseOf(branch).ToWorld(piece.Pose.ToLocal(grown.Pose)).Position, twig.Position);
        Assert.Equal(piece.Size.Y, Level.PiecesOf(branch).First().Solid!.Bounds()!.Value.Size.Y, 3);

        // The whole tree takes each of them along once.
        before = Places();
        _host.Do("""{"op":"translate","objects":["oak"],"by":[5,0,0]}""");
        var after = Places();
        Assert.All(after, pair => AssertNear(before[pair.Key].Position + new Vector3(5, 0, 0), pair.Value.Position));
        Undo();

        Undo();

        // Without the change everything is back where it was, also what has a place of its own.
        _host.Do("""{"op":"bring_back_piece","object":"oak","pieces":["trunk/branch 1"]}""");
        AssertPlaces(original, Places(), pose => pose);

        void AssertPlaces(Dictionary<string, Pose> before, Dictionary<string, Pose> after, Func<Pose, Pose> move)
        {
            Assert.Equal(before.Count, after.Count);
            foreach (var (name, pose) in after)
            {
                var expected = name.StartsWith("trunk/branch 1", StringComparison.Ordinal) ? move(before[name]) : before[name];
                AssertNear(expected.Position, pose.Position);
                AssertNear(expected.ToWorld(new Double3(0, 1, 0)).ToVector3(), pose.ToWorld(new Double3(0, 1, 0)).ToVector3());
                AssertNear(expected.ToWorld(new Double3(1, 0, 0)).ToVector3(), pose.ToWorld(new Double3(1, 0, 0)).ToVector3());
            }
        }
    }

    [Fact]
    public void ABranchThatIsLargerOrAPrefabKeepsWhatIsOnIt_AlsoAsPlainBlocks()
    {
        _host.Do("""{"op":"create_box","name":"ball","min":[-0.5,0,-0.5],"max":[0.5,1,0.5],"material":"red"}""");
        _host.Do("""{"op":"make_prefab","objects":["ball"],"prefab":"ball"}""");
        _host.Do("""{"op":"delete","objects":["@all"]}""".Replace("@all", Level.NameOf(Level.Objects()[0])));
        Plant();
        var count = Level.PiecesOf(Find("oak")).Count();
        _host.Do("""{"op":"change_piece","object":"oak","pieces":["trunk/branch 1"],"prefab":"ball"}""");
        _host.Do("""{"op":"change_piece","object":"oak","pieces":["trunk/branch 2"],"size":[1,1,1],"position":[14,3,1]}""");
        _host.Do("""{"op":"change_piece","object":"oak","pieces":["trunk/branch 2/branch 1"],"position":[15,6,1]}""");
        _host.Do("""{"op":"change_piece","object":"oak","pieces":["trunk/branch 3/branch 1"],"removed":true}""");
        Grown();
        Assert.Equal(1 + 3 + 6, Level.PiecesOf(Find("oak.trunk.branch 1")).Count());
        var before = Boxes();
        Assert.Equal(count - 3, before.Count);
        _host.Do("""{"op":"make_plain","objects":["oak"]}""");
        Grown();
        Assert.Equal(before, Boxes());

        List<string> Boxes()
        {
            return [.. Level.Objects().SelectMany(entity => Level.PiecesOf(entity)).Select(piece => $"{piece.Bounds()} {piece.Solid!.Faces[0].Material}").Order(StringComparer.Ordinal)];
        }
    }

    [Fact]
    public void ManyPiecesAreSortedByWhatTheyAreOnQuickly_AndMovingABranchWorksNothingOutAgain()
    {
        Plant("{\"Levels\":7}", "big");
        _host.Do("""{"op":"change_piece","object":"big","pieces":["trunk/branch 1"]}""");
        var branch = Find("big.trunk.branch 1");
        PrefabContent? whole = null, part = null;
        var clock = Stopwatch.StartNew();
        var work = Measured.Bytes(() => (whole, part) = (Level.ContentOf(Find("big")), Level.ContentOf(branch)));
        Measured.Under(500, clock.Elapsed.TotalMilliseconds, "sorting");
        Console.WriteLine($"{whole!.Pieces.Length} and {part!.Pieces.Length} pieces sorted in {clock.Elapsed.TotalMilliseconds:0} ms, {work} bytes");
        Assert.InRange(work, 0, 3_000_000);
        _host.Do("""{"op":"translate","objects":["big.trunk.branch 1"],"by":[0,1,0]}""");
        Assert.Same(part, Level.ContentOf(branch));
        Assert.Same(whole, Level.ContentOf(Find("big")));
    }

    [Fact]
    public void ATreeThatGrowsIntoAHouseIsReportedOnce()
    {
        Plant("{\"Levels\":3}");
        Assert.Empty(Check("overlap"));
        _host.Do("""{"op":"change_piece","object":"oak","pieces":["trunk/branch 1"],"material":"gold"}""");
        Assert.Empty(Check("overlap")); // A changed piece is still a piece of the same tree.
        _host.Do("""[{"op":"create_box","name":"wall","min":[9.9,2,-9],"max":[10.2,9,9]},{"op":"create_box","name":"roof","min":[0,4,-9],"max":[9.8,4.2,9]},{"op":"create_box","name":"crate","min":[0,4.1,8],"max":[1,5,9]}]""");
        var findings = Check("overlap");
        Assert.Equal(2, findings.Count);
        Assert.Single(findings, finding => finding.Objects.Contains("crate") && finding.Objects.Contains("roof"));
        var tree = Assert.Single(findings, finding => finding.Objects[0] == "oak");
        Assert.Equal(["oak", "roof", "wall"], tree.Objects.Order());
        Assert.Matches(@"\d+ of its pieces share", tree.Message);

        _host.Do("""{"op":"delete","objects":["wall","roof","crate"]}""");
        _host.Do("""{"op":"grow","script":"tree","position":[11,0,0],"seed":8,"settings":{"Levels":3},"name":"elm"}""");
        Grown("elm");
        Assert.Equal(["oak", "elm"], Assert.Single(Check("overlap")).Objects); // Two trees are one finding.
        _host.Do("""{"op":"translate","objects":["oak.trunk.branch 1"],"by":[0,30,0]}""");
        Assert.DoesNotContain(Check("floating"), finding => finding.Objects.Contains("oak.trunk.branch 1"));

        IReadOnlyList<LevelFinding> Check(string rule)
        {
            var report = _host.Packet.GetSingleton<ILevelChecker>().Check(Level, [rule]);
            Assert.Empty(report.Failed);
            return report.Findings;
        }
    }

    [Fact]
    public void AChangedPieceMovesLikeAnyObjectAndWithItsTree()
    {
        Plant();
        _host.Do("""{"op":"change_piece","object":"oak","pieces":["trunk","trunk/branch 1"]}""");
        var (oak, trunk, branch) = (Find("oak"), Find("oak.trunk"), Find("oak.trunk.branch 1"));
        var before = (Trunk: Level.PoseOf(trunk).Position, Branch: Level.PoseOf(branch).Position);
        _host.Do("""{"op":"translate","objects":["oak.trunk"],"by":[0,1,0]}""");
        Assert.Equal(before.Trunk + new Vector3(0, 1, 0), Level.PoseOf(trunk).Position);
        _host.Do("""{"op":"translate","objects":["oak"],"by":[5,0,0]}""");
        Assert.Equal(before.Trunk + new Vector3(5, 1, 0), Level.PoseOf(trunk).Position);
        Assert.Equal(before.Branch + new Vector3(5, 1, 0), Level.PoseOf(branch).Position); // It is on the trunk.
        _host.Do("""{"op":"scale","objects":["oak.trunk.branch 1"],"factor":[2,2,2]}""");
        Assert.Equal(LevelObjectKind.Piece, Level.KindOf(branch));
        _host.Do("""{"op":"duplicate","objects":["oak"],"offset":[20,0,0]}""");
        Grown("oak-1");
        Assert.Equal(2, Level.MembersOf(Find("oak-1")).Count);
        Assert.Equal(Level.PoseOf(trunk).Position + new Vector3(20, 0, 0), Level.PoseOf(Find("oak-1.trunk")).Position);
        Assert.Equal(LevelObjectKind.Living, Level.KindOf(oak));
    }

    [Fact]
    public void WhatCannotBeDoneSaysWhatCan()
    {
        Plant();
        Assert.Contains("unknown_setting", Fail("""{"op":"set_growth","objects":["oak"],"settings":{"hight":3}}"""));
        Assert.Contains("Height", Fail("""{"op":"grow","script":"tree","position":[0,0,0],"settings":{"hight":3}}"""));
        Assert.Contains("trunk/branch 1/branch 1", Fail("""{"op":"change_piece","object":"oak","pieces":["trunk/branch 1/branch 9"],"material":"x"}"""));
        Assert.Contains("make_plain", Fail("""{"op":"extrude_faces","object":"oak","faces":"all","distance":1}"""));
        Assert.Contains("change_piece", Fail("""{"op":"set_material","objects":["oak/trunk/branch 1"],"material":"x"}"""));
        _host.Do("""{"op":"change_piece","object":"oak","pieces":["trunk"],"material":"x"}""");
        Assert.Contains("inside_living", Fail("""{"op":"duplicate","objects":["oak.trunk"]}"""));
        Assert.Contains("inside_living", Fail("""{"op":"group","objects":["oak.trunk"]}"""));
    }

    [Fact]
    public void ADamagedMissingOrEndlessScriptKeepsTheLastForm()
    {
        var oak = Plant();
        var good = ScriptHost.Sample("leafy-tree");
        var pieces = Of().Pieces;
        _host.Write("scripts/tree.script", "{\"fluint_script\":1}\nnonsense");
        Broken("tree.script");
        _host.Project.Delete("scripts/tree.script");
        Broken("tree.script");
        _host.Write("scripts/tree.script", good.Replace("\"set\":{\"b\":0},\"from\":{\"a\":\"begin.Levels left\"}", "\"set\":{\"b\":-1000000},\"from\":{\"a\":\"begin.Levels left\"}"));
        Broken("pieces", "waiting", "limit", "end");
        _host.Write("scripts/tree.script", good);
        Grown();
        Assert.Null(Of().Problem);
        Assert.Equal(pieces.ToList(), Of().Pieces.ToList());

        // One that has never grown has a block in its place. The gate keeps it from being done before its file is gone.
        _host.Write("scripts/slow.script", Slow);
        Gate.Open.Reset();
        _host.Do("""{"op":"grow","script":"slow","position":[0,0,0],"name":"young"}""");
        _host.Project.Delete("scripts/slow.script");
        _host.Project.Delete("scripts/tree.script");
        Prefabs.Update(Level);
        Gate.Open.Set();
        Grown("young");
        Assert.True(Assert.Single(Level.PiecesOf(Find("young"))).IsPlaceholder);
        Assert.Contains("not_grown", Fail("""{"op":"make_plain","objects":["oak"]}"""));

        void Broken(params string[] words)
        {
            Grown();
            Assert.Contains(words, word => Of().Problem!.Contains(word, StringComparison.OrdinalIgnoreCase));
            Assert.Equal(pieces.ToList(), Of().Pieces.ToList());
            var finding = Assert.Single(_host.Packet.GetSingleton<ILevelChecker>().Check(Level, ["living"]).Findings);
            Assert.Equal(["oak"], finding.Objects);
            Assert.Contains(Level.PrefabProblems(), problem => problem.Copy == oak);
        }
    }

    [Fact]
    public async Task AnExportWaitsUntilEverythingIsGrown()
    {
        _host.Write("scripts/slow.script", Slow);
        Gate.Open.Reset();
        _host.Do("""{"op":"grow","script":"slow","position":[2,0,0],"name":"slow"}""");
        Prefabs.Update(Level);
        // Opens as soon as the export waits.
        var export = Thread.CurrentThread;
        var opener = Task.Run(() =>
        {
            Patient.Until(() => export.ThreadState.HasFlag(System.Threading.ThreadState.WaitSleepJoin));
            Gate.Open.Set();
        });
        var scene = _host.Packet.GetSingleton<ILevelExport>().BuildScene(Level);
        await opener;
        Assert.Equal(["slow", "slow/piece"], scene.Nodes.Select(node => node.Name));
        var file = Assert.Single(_host.Packet.GetSingleton<ILevelExport>().Export(Level, "glb").Files);
        Assert.True(file.Content.Length > 500);
    }

    [Fact]
    public void ARayAndABoxFindTheTreeAndTellThePiece()
    {
        var oak = Plant("{\"Levels\":1}");
        var queries = _host.Packet.GetSingleton<ILevelQueries>();
        var hit = queries.Raycast(Level, new Vector3(10, 0.5f, 10), new Vector3(0, 0, -1))[0];
        Assert.Equal(Level.IdOf(oak), hit.Id);
        Assert.Equal("oak/trunk", hit.Name);
        Assert.Contains(oak, queries.InBox(Level, Level.BoundsOf(oak)!.Value, true));
        var living = queries.Describe(Level, oak).Living!;
        Assert.Equal(("scripts/tree.script", 3, (double?)null), (living.Script, living.Seed, living.Growing));
    }

    [Fact]
    public void APrefabCanHaveSomethingLivingInIt()
    {
        Plant();
        _host.Do("""{"op":"create_box","name":"pot","min":[9,-1,-1],"max":[11,0,1]}""");
        var count = Of().Pieces.Length;
        _host.Do("""{"op":"make_prefab","objects":["oak","pot"],"prefab":"potted","name":"potted"}""");
        Grown("potted");
        Assert.Equal(count + 1, Level.PiecesOf(Find("potted")).Count());
        Assert.Empty(Level.PrefabProblems());
        _host.Do("""{"op":"place_copy","prefab":"potted","position":[30,0,0],"size":[1,2,1],"name":"tall"}""");
        Grown("tall");
        Assert.Equal(2 * Level.BoundsOf(Find("potted"))!.Value.Size.Y, Level.BoundsOf(Find("tall"))!.Value.Size.Y, 2);
        _host.Write("scripts/tree.script", _host.Project.Read("scripts/tree.script") is var bytes ? System.Text.Encoding.UTF8.GetString(bytes).Replace("\"times\":2", "\"times\":1") : "");
        Grown("tall");
        Assert.Equal(count + 1 - 9, Level.PiecesOf(Find("tall")).Count());
        _host.Do("""{"op":"detach_copy","objects":["potted"]}""");
        Prefabs.Update(Level, TimeSpan.MaxValue);
        Assert.Contains(Level.Objects(), entity => Level.KindOf(entity) == LevelObjectKind.Living);
    }

    [Fact]
    public void APieceCanBeAPrefab()
    {
        _host.Do("""{"op":"create_box","name":"ball","min":[-0.5,0,-0.5],"max":[0.5,1,0.5],"material":"red"}""");
        _host.Do("""{"op":"make_prefab","objects":["ball"],"prefab":"ball"}""");
        Plant("{\"Levels\":1}");
        _host.Do("""{"op":"change_piece","object":"oak","pieces":["trunk/branch 1/leaves 1"],"prefab":"ball"}""");
        Grown();
        var changed = Find("oak.trunk.branch 1.leaves 1");
        Assert.Equal("red", Assert.Single(Level.PiecesOf(changed)).Solid!.Faces[0].Material);
        _host.Write("scripts/tree.script", ScriptHost.Sample("leafy-tree").Replace("\"material\":\"leaf\",", "").Replace("\"name\":\"leaves\",\"box\":\"make-block\",", "\"name\":\"leaves\",\"box\":\"make-block\",\"set\":{\"prefab\":\"prefabs/ball.prefab\"},"));
        Grown();
        Assert.Empty(Level.PrefabProblems());
        Assert.Contains(Level.PiecesOf(Find("oak")), piece => piece.Name.StartsWith("oak/trunk/branch 1/leaves 2/", StringComparison.Ordinal) && piece.Solid!.Faces[0].Material == "red");
        _host.Do("""{"op":"make_plain","objects":["oak"]}""");
        Assert.Equal(LevelObjectKind.Copy, Level.KindOf(Find("oak.trunk.branch 1.leaves 2")));
    }

    [Fact]
    public void ItCanBeGrownAndChangedInOneEdit()
    {
        _host.Do("""[{"op":"grow","script":"tree","position":[0,0,0],"name":"oak"},{"op":"change_piece","object":"oak","pieces":["trunk/branch 2"],"removed":true}]""");
        Assert.DoesNotContain("oak/trunk/branch 2", Shown());
        Undo();
        Assert.Empty(Level.Objects());
    }

    [Fact]
    public void LinksKnowThatALevelUsesAScript()
    {
        Plant();
        _host.Packet.GetSingleton<ILevelDocuments>().Save(Level, "levels/garden.level");
        var links = _host.Packet.GetSingleton<ILevelLinks>();
        Assert.Contains(links.UsersOf("scripts/tree.script"), user => user.Path == "levels/garden.level");
        Assert.Contains(links.UsersOf("scripts"), user => user.Path == "levels/garden.level");
        Assert.Empty(links.UsersOf("scripts/other.script"));
    }

    [Fact]
    public void DraggingAScriptIntoAViewPlantsIt()
    {
        var placer = Assert.Single(_host.Packet.GetInstances().OfType<IFilePlacer>(), placer => placer.CanPlace("scripts/tree.script"));
        _host.Do(placer.Place("scripts/tree.script", new Vector3(1, 0, 2)).ToJsonString());
        _host.Do(placer.Place("scripts/tree.script", new Vector3(4, 0, 2)).ToJsonString());
        Grown("tree-1");
        Assert.NotEqual(Of("tree-1").Pieces.ToList(), Of("tree-2").Pieces.ToList()); // Each has another seed.
    }

    [Fact]
    public void ManyPiecesAreShownQuickly()
    {
        _host.Do("""{"op":"grow","script":"tree","position":[0,0,0],"seed":1,"settings":{"Levels":7},"name":"big"}""");
        var clock = Stopwatch.StartNew();
        Grown("big");
        var grown = clock.Elapsed;
        clock.Restart();
        var count = 0;
        var work = Measured.Bytes(() => count = Level.PiecesOf(Find("big")).Count());
        Assert.Equal(7654, count);
        Measured.Under(2000, clock.Elapsed.TotalMilliseconds, "all pieces");
        clock.Restart();
        var idle = Measured.Bytes(() =>
        {
            for (var i = 0; i < 1000; i++)
            {
                Prefabs.Update(Level);
            }
        });
        Measured.Under(200, clock.Elapsed.TotalMilliseconds, "1000 looks at a level in which nothing happened");
        Console.WriteLine($"{count} pieces grew in {grown.TotalMilliseconds:0} ms. All pieces {work} bytes, 1000 looks {idle} bytes");
        Assert.InRange(work, 0, 12_000_000);
        Assert.InRange(idle, 0, 1_000_000);
    }

    public sealed class Gate : IScriptBoxes
    {
        public static readonly ManualResetEventSlim Open = new(true);

        public static int Runs;

        [ScriptBox("test-gate", "Waits until a test lets it go on.", Acts = true)]
        public static void Wait()
        {
            Interlocked.Increment(ref Runs);
            Open.Wait(Patient.Limit);
        }
    }
}
