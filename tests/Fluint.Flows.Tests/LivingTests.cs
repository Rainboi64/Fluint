//
// LivingTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using Fluint.Layer.Ecs;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Flows.Tests;

/// <summary>Living objects in a level: they grow in the background, stay changed, and are never saved as pieces.</summary>
public sealed class LivingTests : IDisposable
{
    private const string Slow = """
        {"fluint_flow":1,"settings":{"width":1}}
        {"name":"seed","box":"grown-from","to":{"out":["size.in"]}}
        {"name":"size","box":"size","set":{"width":"$width","height":3,"depth":1},"to":{"out":["wait.in"]}}
        {"name":"wait","box":"gate","to":{"out":["piece.in"]}}
        {"name":"piece","box":"piece"}
        """;

    private readonly FlowHost _host = new(modules => modules.AddInstanced(typeof(Gate)));

    public LivingTests()
    {
        Gate.Open.Set();
        _host.Write("flows/tree.flow", File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "tree.flow")));
    }

    private LevelDocument Level => _host.Level;

    private IPrefabs Prefabs => _host.Packet.GetSingleton<IPrefabs>();

    public void Dispose()
    {
        Gate.Open.Set();
        _host.Dispose();
    }

    private Entity Plant(string settings = "{\"levels\":2}", string name = "oak")
    {
        _host.Do($$"""{"op":"grow","flow":"tree","position":[10,0,0],"seed":3,"settings":{{settings}},"name":"{{name}}"}""");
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
        Assert.Contains("oak/branch 1/branch 2", Shown());
        var box = Level.BoundsOf(oak)!.Value;
        Assert.InRange(box.Min.Y, -0.5f, 0.5f);
        Assert.InRange(box.Max.Y, 2, 9);
        Assert.InRange(box.Center.X, 7, 13);

        var documents = _host.Packet.GetSingleton<ILevelDocuments>();
        documents.Save(Level, "levels/garden.level");
        var text = System.Text.Encoding.UTF8.GetString(_host.Project.Read("levels/garden.level"));
        Assert.Contains("fluint.grown", text);
        Assert.DoesNotContain("branch 1", text);
        Assert.True(text.Length < 3000, $"{text.Length} characters");

        var again = documents.Open("levels/garden.level");
        Prefabs.Update(again, TimeSpan.MaxValue);
        Assert.Equal(Of().Pieces.ToList(), again.Growths.Of(Level.IdOf(oak)).Pieces.ToList());
    }

    [Fact]
    public void ItGrowsInTheBackgroundAndTheOldFormStays()
    {
        _host.Write("flows/slow.flow", Slow);
        _host.Do("""{"op":"grow","flow":"slow","position":[0,0,0],"name":"slow"}""");
        Assert.Equal(1, Grown("slow") is var slow ? Level.BoundsOf(slow)!.Value.Size.X : 0);

        Gate.Open.Reset();
        _host.Do("""{"op":"set_growth","objects":["slow"],"settings":{"width":2}}""");
        var clock = Stopwatch.StartNew();
        Prefabs.Update(Level);
        Assert.True(clock.Elapsed.TotalSeconds < 1);
        Assert.True(Of("slow").IsGrowing);
        Assert.Equal(1, Level.BoundsOf(slow)!.Value.Size.X);

        Gate.Open.Set();
        Assert.Equal(2, Level.BoundsOf(Grown("slow"))!.Value.Size.X);
        Assert.False(Of("slow").IsGrowing);
        Undo();
        Assert.Equal(1, Level.BoundsOf(slow)!.Value.Size.X);
        Assert.Single(_host.Session.History.Undo); // Only the recipe is a step.
    }

    [Fact]
    public void ManyQuickChangesEndWithTheLastOne()
    {
        Plant();
        for (var i = 0; i < 60; i++)
        {
            _host.Do($$"""{"op":"set_growth","objects":["oak"],"settings":{"levels":5,"height":{{4 + i % 20}} } }""");
            Prefabs.Update(Level);
        }

        Grown();
        var last = Of();
        _host.Do($$"""{"op":"grow","flow":"tree","position":[0,0,0],"seed":3,"settings":{"levels":5,"height":{{4 + 59 % 20}} },"name":"same"}""");
        Grown("same");
        Assert.Equal(last.Pieces.ToList(), Of("same").Pieces.ToList());
        Assert.Equal(1, last.Progress);
    }

    [Fact]
    public void APieceChangedByHandSurvivesAndALostOneComesBack()
    {
        Plant();
        _host.Do("""{"op":"change_piece","object":"oak","pieces":["branch 3/branch 1"],"material":"gold"}""");
        var changed = Level.Growths.ChangeOf(Level.IdOf(Find("oak")), new PieceName("branch 3/branch 1"))!.Value;
        Assert.Equal("oak.branch 3.branch 1", Level.NameOf(changed));
        Assert.DoesNotContain("oak/branch 3/branch 1", Shown());
        Assert.All(Assert.Single(Level.PiecesOf(changed)).Solid!.Faces, face => Assert.Equal("gold", face.Material));

        _host.Do("""{"op":"set_growth","objects":["oak"],"settings":{"height":9}}""");
        Grown();
        Assert.True(Level.Growths.TryGetPiece(changed, out _, out var piece));
        Assert.Equal(piece.Size.Y, Level.PiecesOf(changed).First().Solid!.Bounds()!.Value.Size.Y, 4); // The rest still grows.

        _host.Do("""{"op":"set_growth","objects":["oak"],"settings":{"branches":2}}""");
        Grown();
        Assert.Equal([new PieceName("branch 3/branch 1")], Of().Lost);
        Assert.Empty(Level.PiecesOf(changed));
        Assert.Contains("branch 3/branch 1", Level.Growths.LostText(Find("oak")));
        Assert.Equal("lost", _host.Packet.GetSingleton<ILevelQueries>().Describe(Level, changed).PieceState);

        _host.Do("""{"op":"set_growth","objects":["oak"],"settings":{"branches":3}}""");
        Grown();
        Assert.Empty(Of().Lost);
        Assert.Equal("gold", Assert.Single(Level.PiecesOf(changed)).Solid!.Faces[0].Material);
    }

    [Fact]
    public void EveryChangeIsOneUndoStep()
    {
        Plant();
        var states = new List<(string State, string Shown)>();
        string[] steps =
        [
            """{"op":"set_growth","objects":["oak"],"new_seed":true}""",
            """{"op":"set_growth","objects":["oak"],"settings":{"branches":4}}""",
            """{"op":"change_piece","object":"oak","pieces":["trunk"],"size":[1,2,1]}""",
            """{"op":"change_piece","object":"oak","pieces":["branch 1","branch 2/branch 1"],"removed":true}""",
            """{"op":"translate","objects":["oak"],"by":[1,0,0]}""",
            """{"op":"bring_back_piece","object":"oak","pieces":["branch 1"]}""",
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
        _host.Do("""{"op":"change_piece","object":"oak","pieces":["branch 2"],"position":[0,5,0]}""");
        _host.Do("""{"op":"change_piece","object":"oak","pieces":["branch 1"],"removed":true}""");
        var before = Boxes();
        _host.Do("""{"op":"make_plain","objects":["oak"]}""");
        Assert.Equal(LevelObjectKind.Group, Level.KindOf(Find("oak")));
        Assert.Equal(before, Boxes());
        Assert.False(Level.Growths.HasAny);
        Assert.Equal(LevelObjectKind.Solid, Level.KindOf(Find("oak.branch 2.branch 1")));

        List<string> Boxes()
        {
            return [.. Level.Objects().SelectMany(entity => Level.PiecesOf(entity)).Select(piece => $"{piece.Bounds()} {piece.Solid!.Faces[0].Material}").Order(StringComparer.Ordinal)];
        }
    }

    [Fact]
    public void DeletingAChangedPieceRemovesItAndOnceMoreBringsItBack()
    {
        Plant();
        _host.Do("""{"op":"change_piece","object":"oak","pieces":["branch 1"],"material":"gold"}""");
        _host.Do("""{"op":"delete","objects":["oak.branch 1"]}""");
        Assert.Empty(Level.PiecesOf(Find("oak.branch 1")));
        Assert.DoesNotContain("oak/branch 1", Shown());
        _host.Do("""{"op":"delete","objects":["oak.branch 1"]}""");
        Assert.Contains("oak/branch 1", Shown());
    }

    [Fact]
    public void AChangedPieceMovesLikeAnyObjectAndWithItsTree()
    {
        Plant();
        _host.Do("""{"op":"change_piece","object":"oak","pieces":["trunk","branch 1"]}""");
        var (oak, trunk, branch) = (Find("oak"), Find("oak.trunk"), Find("oak.branch 1"));
        var before = (Trunk: Level.PoseOf(trunk).Position, Branch: Level.PoseOf(branch).Position);
        _host.Do("""{"op":"translate","objects":["oak.trunk"],"by":[0,1,0]}""");
        Assert.Equal(before.Trunk + new Vector3(0, 1, 0), Level.PoseOf(trunk).Position);
        _host.Do("""{"op":"translate","objects":["oak"],"by":[5,0,0]}""");
        Assert.Equal(before.Trunk + new Vector3(5, 1, 0), Level.PoseOf(trunk).Position);
        Assert.Equal(before.Branch + new Vector3(5, 0, 0), Level.PoseOf(branch).Position);
        _host.Do("""{"op":"scale","objects":["oak.branch 1"],"factor":[2,2,2]}""");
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
        Assert.Contains("height", Fail("""{"op":"grow","flow":"tree","position":[0,0,0],"settings":{"hight":3}}"""));
        Assert.Contains("branch 1/branch 1", Fail("""{"op":"change_piece","object":"oak","pieces":["branch 1/branch 9"],"material":"x"}"""));
        Assert.Contains("make_plain", Fail("""{"op":"extrude_faces","object":"oak","faces":"all","distance":1}"""));
        Assert.Contains("change_piece", Fail("""{"op":"set_material","objects":["oak/branch 1"],"material":"x"}"""));
        _host.Do("""{"op":"change_piece","object":"oak","pieces":["trunk"],"material":"x"}""");
        Assert.Contains("inside_living", Fail("""{"op":"duplicate","objects":["oak.trunk"]}"""));
        Assert.Contains("inside_living", Fail("""{"op":"group","objects":["oak.trunk"]}"""));
    }

    [Fact]
    public void ADamagedMissingOrEndlessFlowKeepsTheLastForm()
    {
        var oak = Plant();
        var good = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "tree.flow"));
        var pieces = Of().Pieces;
        _host.Write("flows/tree.flow", "{\"fluint_flow\":1}\nnonsense");
        Broken("tree.flow");
        _host.Project.Delete("flows/tree.flow");
        Broken("tree.flow");
        _host.Write("flows/tree.flow", good.Replace("\"is\":\"less\"", "\"is\":\"more\"").Replace("\"levels\":4", "\"levels\":-1"));
        _host.Do("""{"op":"set_growth","objects":["oak"],"unset":["levels"]}""");
        Broken("pieces", "waiting", "limit", "end");
        _host.Write("flows/tree.flow", good);
        _host.Do("""{"op":"set_growth","objects":["oak"],"settings":{"levels":2}}""");
        Grown();
        Assert.Null(Of().Problem);
        Assert.Equal(pieces.ToList(), Of().Pieces.ToList());

        // One that has never grown has a block in its place.
        _host.Do("""{"op":"grow","flow":"tree","position":[0,0,0],"name":"young"}""");
        _host.Project.Delete("flows/tree.flow");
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
    public void AnExportWaitsUntilEverythingIsGrown()
    {
        _host.Write("flows/slow.flow", Slow);
        Gate.Open.Reset();
        _host.Do("""{"op":"grow","flow":"slow","position":[2,0,0],"name":"slow"}""");
        Prefabs.Update(Level);
        var timer = new Timer(_ => Gate.Open.Set(), null, 300, Timeout.Infinite);
        var scene = _host.Packet.GetSingleton<ILevelExport>().BuildScene(Level);
        timer.Dispose();
        Assert.Equal(["slow", "slow/piece"], scene.Nodes.Select(node => node.Name));
        var file = Assert.Single(_host.Packet.GetSingleton<ILevelExport>().Export(Level, "glb").Files);
        Assert.True(file.Content.Length > 500);
    }

    [Fact]
    public void ARayAndABoxFindTheTreeAndTellThePiece()
    {
        var oak = Plant("{\"levels\":0}");
        var queries = _host.Packet.GetSingleton<ILevelQueries>();
        var hit = queries.Raycast(Level, new Vector3(10, 0.5f, 10), new Vector3(0, 0, -1))[0];
        Assert.Equal(Level.IdOf(oak), hit.Id);
        Assert.Equal("oak/trunk", hit.Name);
        Assert.Contains(oak, queries.InBox(Level, Level.BoundsOf(oak)!.Value, true));
        var living = queries.Describe(Level, oak).Living!;
        Assert.Equal(("flows/tree.flow", 3, (double?)null), (living.Flow, living.Seed, living.Growing));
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
        _host.Write("flows/tree.flow", _host.Project.Read("flows/tree.flow") is var bytes ? System.Text.Encoding.UTF8.GetString(bytes).Replace("\"count\":2", "\"count\":1") : "");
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
        Plant("{\"levels\":0}");
        _host.Do("""{"op":"change_piece","object":"oak","pieces":["branch 1/leaves 1"],"prefab":"ball"}""");
        Grown();
        var changed = Find("oak.branch 1.leaves 1");
        Assert.Equal("red", Assert.Single(Level.PiecesOf(changed)).Solid!.Faces[0].Material);
        _host.Write("flows/tree.flow", File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "tree.flow")).Replace("{\"material\":\"$leaf\"}", "{\"prefab\":\"prefabs/ball.prefab\"}"));
        Grown();
        Assert.Empty(Level.PrefabProblems());
        Assert.Contains(Level.PiecesOf(Find("oak")), piece => piece.Name.StartsWith("oak/branch 1/leaves 2/", StringComparison.Ordinal) && piece.Solid!.Faces[0].Material == "red");
        _host.Do("""{"op":"make_plain","objects":["oak"]}""");
        Assert.Equal(LevelObjectKind.Copy, Level.KindOf(Find("oak.branch 1.leaves 2")));
    }

    [Fact]
    public void ItCanBeGrownAndChangedInOneEdit()
    {
        _host.Do("""[{"op":"grow","flow":"tree","position":[0,0,0],"name":"oak"},{"op":"change_piece","object":"oak","pieces":["branch 2"],"removed":true}]""");
        Assert.DoesNotContain("oak/branch 2", Shown());
        Undo();
        Assert.Empty(Level.Objects());
    }

    [Fact]
    public void LinksKnowThatALevelUsesAFlow()
    {
        Plant();
        _host.Packet.GetSingleton<ILevelDocuments>().Save(Level, "levels/garden.level");
        var links = _host.Packet.GetSingleton<ILevelLinks>();
        Assert.Contains(links.UsersOf("flows/tree.flow"), user => user.Path == "levels/garden.level");
        Assert.Contains(links.UsersOf("flows"), user => user.Path == "levels/garden.level");
        Assert.Empty(links.UsersOf("flows/other.flow"));
    }

    [Fact]
    public void DraggingAFlowIntoAViewPlantsIt()
    {
        var placer = Assert.Single(_host.Packet.GetInstances().OfType<IFilePlacer>(), placer => placer.CanPlace("flows/tree.flow"));
        _host.Do(placer.Place("flows/tree.flow", new Vector3(1, 0, 2)).ToJsonString());
        _host.Do(placer.Place("flows/tree.flow", new Vector3(4, 0, 2)).ToJsonString());
        Grown("tree-1");
        Assert.NotEqual(Of("tree-1").Pieces.ToList(), Of("tree-2").Pieces.ToList()); // Each has another seed.
    }

    [Fact]
    public void ManyPiecesAreShownQuickly()
    {
        _host.Do("""{"op":"grow","flow":"tree","position":[0,0,0],"seed":1,"settings":{"levels":7},"name":"big"}""");
        var clock = Stopwatch.StartNew();
        Grown("big");
        var grown = clock.Elapsed;
        clock.Restart();
        var count = Level.PiecesOf(Find("big")).Count();
        Assert.Equal(7654, count);
        Assert.True(clock.Elapsed.TotalSeconds < 2, $"{clock.Elapsed}");
        clock.Restart();
        for (var i = 0; i < 1000; i++)
        {
            Prefabs.Update(Level);
        }

        Assert.True(clock.Elapsed.TotalMilliseconds < 200, $"{clock.Elapsed} for 1000 looks at a level in which nothing happened.");
        Console.WriteLine($"{count} pieces grew in {grown.TotalMilliseconds:0} ms");
    }

    [FlowNode("gate", "Waits until a test lets things through.")]
    [Reach(0)]
    [In<Space>("in")]
    [Out<Space>("out")]
    public sealed class Gate : IFlowNode
    {
        public static readonly ManualResetEventSlim Open = new(true);

        public void Run(IFlow flow)
        {
            Open.Wait(TimeSpan.FromSeconds(1.5));
            foreach (var space in flow.Read<Space>("in"))
            {
                flow.Send("out", space);
            }
        }
    }
}
