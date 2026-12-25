//
// GrownOnTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Xunit;

namespace Fluint.Scripts.Tests;

/// <summary>Living objects that grow on other things.</summary>
public sealed class GrownOnTests : IDisposable
{
    // As high as its setting, and it stands on whatever is there.
    private const string Block = """
        {"fluint_script":1}
        {"variable":"colour","type":"text","default":"grey","setting":true}
        {"variable":"height","type":"number","default":1,"setting":true}
        {"variable":"width","type":"number","default":4,"setting":true}
        {"name":"seed","box":"grow-from-point","then":"piece"}
        {"name":"colour","box":"get:colour"}
        {"name":"height","box":"get:height"}
        {"name":"width","box":"get:width"}
        {"name":"piece","box":"make-block","from":{"at":"seed.place","long":"height","thick":"width","material":"colour"}}
        """;

    // Creeps over a surface in short parts that lie on it.
    private const string Creeper = """
        {"fluint_script":1}
        {"variable":"parts","type":"whole","default":6,"setting":true}
        {"function":"Creep","takes":[{"name":"From","type":"place"},{"name":"Left","type":"whole"}]}
        {"name":"seed","box":"grow-from-point","then":"on"}
        {"name":"parts","box":"get:parts"}
        {"name":"on","box":"call:Creep","from":{"From":"seed.place","Left":"parts"}}
        {"in":"Creep","name":"begin","box":"function","then":"part"}
        {"in":"Creep","name":"lie","box":"on-surface","set":{"lie":true},"from":{"at":"begin.From"}}
        {"in":"Creep","name":"part","box":"make-block","set":{"long":0.5,"thick":0.1},"from":{"at":"lie.place"},"then":"more"}
        {"in":"Creep","name":"left","box":"minus","set":{"b":1},"from":{"a":"begin.Left"}}
        {"in":"Creep","name":"are there more","box":"more-than","set":{"b":0},"from":{"a":"left"}}
        {"in":"Creep","name":"more","box":"if","from":{"is":"are there more"},"then":{"yes":"on"}}
        {"in":"Creep","name":"on","box":"call:Creep","from":{"From":"part.top","Left":"left"}}
        """;

    private const string Pebbles = """
        {"fluint_script":1}
        {"variable":"every","type":"number","default":1,"setting":true}
        {"variable":"size","type":"number","default":0.3,"setting":true}
        {"name":"area","box":"grow-from-area","then":"each"}
        {"name":"every","box":"get:every"}
        {"name":"size","box":"get:size"}
        {"name":"lie","box":"points-in-area","from":{"points":"area.points","every":"every"}}
        {"name":"each","box":"for-each","from":{"list":"lie","called":"square"},"then":{"each":"piece"}}
        {"name":"square","box":"square-name","from":{"place":"each.item","every":"every"}}
        {"name":"on","box":"on-surface","set":{"upright":true},"from":{"at":"each.item"}}
        {"name":"piece","box":"make-block","from":{"at":"on.place","long":"size","thick":"size"}}
        """;

    private readonly ScriptHost _host = new();

    public GrownOnTests()
    {
        _host.Write("scripts/block.script", Block);
        _host.Write("scripts/creeper.script", Creeper);
        _host.Write("scripts/pebbles.script", Pebbles);
    }

    private LevelDocument Level => _host.Level;

    private IPrefabs Prefabs => _host.Packet.GetSingleton<IPrefabs>();

    public void Dispose()
    {
        _host.Dispose();
    }

    private Growth Of(string name, LevelDocument? level = null)
    {
        level ??= Level;
        Prefabs.Update(level, TimeSpan.MaxValue);
        return level.Growths.Of(level.IdOf(Assert.Single(level.FindByName(name))));
    }

    private Entity Find(string name)
    {
        return Assert.Single(Level.FindByName(name));
    }

    private string Fail(string json)
    {
        var before = _host.State();
        var result = _host.Editor.ExecuteJson(_host.Session, json);
        Assert.False(result.Ok);
        Assert.Equal(before, _host.State());
        return result.Error!.Code;
    }

    private void Undo()
    {
        Assert.True(_host.Editor.Undo(_host.Session).Ok);
    }

    /// <summary>Where the foot of its first piece is in the level.</summary>
    private Vector3 Foot(string name)
    {
        var growth = Of(name);
        Assert.Null(growth.Problem);
        return Level.PoseOf(Find(name)).ToWorld(growth.Pieces[0].Pose).Position;
    }

    private void Box(string name, string min, string max)
    {
        _host.Do($$"""{"op":"create_box","min":{{min}},"max":{{max}},"name":"{{name}}"}""");
    }

    // terrain, on it a floor, on it a nest.
    private void Chain()
    {
        Box("rock", "[-10,-1,-10]", "[10,0,10]");
        _host.Do("""{"op":"grow","script":"block","position":[2,0,0],"on":["rock"],"name":"low"}""");
        _host.Do("""{"op":"grow","script":"block","position":[2,1,0],"on":["low"],"settings":{"width":2},"name":"middle"}""");
        _host.Do("""{"op":"grow","script":"block","position":[2,2,0],"on":["middle"],"settings":{"width":1},"name":"top"}""");
    }

    [Fact]
    public void WhatIsBelowComesFirstAndTheRestFollows()
    {
        Chain();
        Assert.Equal(2, Foot("top").Y, 3);
        _host.Do("""{"op":"set_growth","objects":["low"],"settings":{"height":3}}""");
        Assert.Equal(4, Foot("top").Y, 3);
        Assert.Equal(3, Foot("middle").Y, 3);
        Assert.Equal(2, Level.PoseOf(Find("top")).Position.Y); // Only grown again, not moved.

        // The other way round nothing happens below.
        var low = Of("low").Pieces;
        _host.Do("""{"op":"set_growth","objects":["top"],"settings":{"height":3}}""");
        Assert.Equal(3, Of("top").Pieces[0].Size.Y);
        Assert.Equal(low, Of("low").Pieces);

        // Another colour below is no other form.
        var recipe = Of("middle").Recipe;
        _host.Do("""{"op":"set_growth","objects":["low"],"settings":{"colour":"red"}}""");
        Assert.Equal(recipe, Of("middle").Recipe);
    }

    [Fact]
    public void MovingWhatIsBelowMovesTheRestInOneStepWithoutGrowingItAgain()
    {
        Chain();
        _host.Do("""{"op":"grow","script":"block","position":[8,0,8],"name":"apart"}""");
        var (top, recipe, before) = (Foot("top"), Of("top").Recipe, _host.State());
        _host.Do("""{"op":"translate","objects":["rock"],"by":[5,1,0.5]}""");
        Assert.Equal(new Vector3(7, 3, 0.5f), Foot("top"));
        Assert.Equal(recipe, Of("top").Recipe);
        Assert.Equal(new Vector3(8, 0, 8), Foot("apart"));
        Undo();
        Assert.Equal(before, _host.State());
        Assert.Equal(top, Foot("top"));

        // Turned about the corner of the level, everything on it turns with it.
        _host.Do("""{"op":"rotate","objects":["rock"],"axis":"y","degrees":90,"pivot":[0,0,0]}""");
        Assert.InRange((Foot("top") - new Vector3(0, 2, -2)).Length(), 0, 1e-3);

        // Moved itself, it finds the new place under it.
        Undo();
        _host.Do("""{"op":"translate","objects":["top"],"by":[3,0,0]}""");
        Assert.InRange((Foot("top") - new Vector3(5, 2, 0)).Length(), 0, 1e-3); // Past the edge of the middle one it stays in the air.
        _host.Do("""{"op":"translate","objects":["top"],"by":[-3.5,4,0]}""");
        Assert.InRange((Foot("top") - new Vector3(1.5f, 2, 0)).Length(), 0, 1e-3);
    }

    [Fact]
    public void ALargerThingBelowDoesNotPushWhatIsOnIt()
    {
        Box("rock", "[-10,-1,-10]", "[10,0,10]");
        _host.Do("""{"op":"grow","script":"block","position":[2,0,0],"on":["rock"],"name":"low"}""");
        _host.Do("""{"op":"scale","objects":["rock"],"factor":[1,3,1],"pivot":[0,-1,0]}""");
        Assert.Equal(new Vector3(2, 0, 0), Level.PoseOf(Find("low")).Position);
        Assert.Equal(2, Foot("low").Y, 3);
    }

    [Fact]
    public void NothingGrowsOnItself()
    {
        Chain();
        Assert.Equal("grows_in_circle", Fail("""{"op":"set_growth","objects":["low"],"on":["top"]}"""));
        Assert.Equal("grows_in_circle", Fail("""{"op":"set_growth","objects":["low"],"on":["low"]}"""));

        // Also by way of a group.
        _host.Do("""{"op":"group","objects":["rock"],"name":"base"}""");
        _host.Do("""{"op":"set_growth","objects":["low"],"on":["base"]}""");
        Assert.Equal("grows_in_circle", Fail("""{"op":"grow","script":"block","position":[0,0,0],"on":["top"],"group":"base"}"""));
    }

    [Fact]
    public void ACircleThatArrivesInAFileIsSaidAndDoesNoHarm()
    {
        Chain();
        Level.Registry.Set(Find("low"), new GrownOn([Level.IdOf(Find("top"))]));
        foreach (var name in (string[])["low", "middle", "top"])
        {
            Assert.NotNull(Of(name).Problem);
        }

        Assert.Contains(((string[])["low", "middle", "top"]).Select(name => Of(name).Problem!), problem => problem.Contains("would grow on itself, by way of"));
        Assert.Contains(Level.PrefabProblems(), item => item.Problem.Contains("itself"));
        Level.Registry.Set(Find("low"), new GrownOn([Level.IdOf(Find("rock"))]));
        Assert.Equal(2, Foot("top").Y, 3);
    }

    [Fact]
    public void ADeletedThingLeavesTheFormAndUndoBringsTheLinkBack()
    {
        // A slope, so that every place is different.
        Box("rock", "[-6,-1,-6]", "[6,0,6]");
        _host.Do("""{"op":"rotate","objects":["rock"],"axis":"z","degrees":17}""");
        _host.Do("""{"op":"grow","script":"pebbles","position":[0,0,0],"outline":[[-4,0,-4],[4,0,-4],[4,0,4],[-4,0,4]],"on":["rock"],"name":"pebbles"}""");
        var form = Of("pebbles").Pieces;
        Assert.InRange(form.Length, 50, 70);
        Assert.True(form.Max(piece => piece.Pose.Position.Y) - form.Min(piece => piece.Pose.Position.Y) > 1.5);
        var before = _host.State();

        _host.Do("""{"op":"delete","objects":["rock"]}""");
        Assert.Equal(form.AsEnumerable(), Of("pebbles").Pieces.AsEnumerable());
        Assert.Contains("grew on rock, which was deleted", Level.Growths.GoneText(Find("pebbles")));

        // Saved and opened, by a program that never saw the rock.
        var documents = _host.Packet.GetSingleton<ILevelDocuments>();
        documents.Save(Level, "levels/left.level");
        using (var other = new ScriptHost())
        {
            other.Write("scripts/pebbles.script", Pebbles);
            other.Project.Write("levels/left.level", _host.Project.Read("levels/left.level"));
            var level = other.Packet.GetSingleton<ILevelDocuments>().Open("levels/left.level");
            other.Packet.GetSingleton<IPrefabs>().Update(level, TimeSpan.MaxValue);
            Assert.Equal(form.AsEnumerable(), level.Growths.Of(level.IdOf(Assert.Single(level.FindByName("pebbles")))).Pieces.AsEnumerable());
        }

        // Still alive: more of them lie about where the slope was.
        _host.Do("""{"op":"set_growth","objects":["pebbles"],"settings":{"every":0.5}}""");
        var more = Of("pebbles").Pieces;
        Assert.True(more.Length > form.Length * 3);
        Assert.All(more, piece => Assert.InRange(Math.Abs(piece.Pose.Position.Y - piece.Pose.Position.X * MathF.Tan(17 * MathF.PI / 180)), 0, 0.05));
        Undo();

        Undo();
        Assert.Equal(before, _host.State());
        Assert.Null(Level.Growths.GoneText(Find("pebbles")));
        _host.Do("""{"op":"translate","objects":["rock"],"by":[0,1,0]}""");
        Assert.Equal(form.AsEnumerable(), Of("pebbles").Pieces.AsEnumerable());
        Assert.Equal(1, Level.PoseOf(Find("pebbles")).Position.Y);
    }

    [Fact]
    public void SomethingOnTwoThingsStandsOnBothAlsoWhenOneIsDeleted()
    {
        Box("left", "[-6,-1,-3]", "[0,0,3]");
        Box("right", "[0,-1,-3]", "[6,1,3]");
        _host.Do("""{"op":"grow","script":"pebbles","position":[0,0,0],"outline":[[-4,0,-2],[4,0,-2],[4,0,2],[-4,0,2]],"on":["left","right"],"name":"pebbles"}""");
        var form = Of("pebbles").Pieces;
        Assert.Equal([0f, 1f], form.Select(piece => MathF.Round(piece.Pose.Position.Y, 3)).Distinct().Order());
        _host.Do("""{"op":"delete","objects":["right"]}""");
        Assert.Equal(form.AsEnumerable(), Of("pebbles").Pieces.AsEnumerable());

        // Only one of the two moves, so it stays and grows again.
        Undo();
        _host.Do("""{"op":"translate","objects":["right"],"by":[0,1,0]}""");
        Assert.Equal(0, Level.PoseOf(Find("pebbles")).Position.Y);
        Assert.Equal([0f, 2f], Of("pebbles").Pieces.Select(piece => MathF.Round(piece.Pose.Position.Y, 3)).Distinct().Order());
        _host.Do("""{"op":"translate","objects":["left","right"],"by":[0,1,0]}""");
        Assert.Equal(1, Level.PoseOf(Find("pebbles")).Position.Y);
    }

    [Fact]
    public void ItCreepsUpAWallAndAlongACeiling()
    {
        Box("wall", "[-5,0,-1]", "[5,6,0]");
        _host.Do("""{"op":"grow","script":"creeper","position":[0,0.5,0.2],"on":["wall"],"name":"up"}""");
        var parts = Of("up").Pieces;
        Assert.Equal(6, parts.Length);
        Assert.All(parts, part => Assert.Equal(-0.2, part.Pose.Position.Z, 3)); // On the wall, 0.2 m from where it was planted.
        Assert.Equal(2.5, parts.Max(part => part.Pose.Position.Y), 3);
        Assert.All(parts, part => Assert.InRange(part.Pose.DirectionToWorld(new Double3(0, 0, 1)).Z, 0.9999, 1.0001));

        Box("slab", "[-5,8,-5]", "[5,9,5]");
        _host.Do("""{"op":"grow","script":"creeper","position":[0,7.8,0],"on":["slab"],"rotation":[90,0,0],"name":"below"}""");
        var level = Level.PoseOf(Find("below"));
        Assert.All(Of("below").Pieces, part =>
        {
            var world = level.ToWorld(part.Pose);
            Assert.Equal(8, world.Position.Y, 3);
            Assert.InRange(world.DirectionToWorld(new Double3(0, 0, 1)).Y, -1.0001, -0.9999);
        });
    }

    [Fact]
    public void TheResultIsTheSameOnOneCoreAndOnAll()
    {
        Box("rock", "[-20,-1,-20]", "[20,0,20]");
        _host.Do("""{"op":"rotate","objects":["rock"],"axis":"z","degrees":17}""");
        var surface = _host.Packet.GetSingleton<ISurfaces>().Of(Level, [Level.IdOf(Find("rock"))], Pose.Identity);
        var calculator = _host.Packet.GetSingleton<IGrowthCalculator>();
        var from = new GrownFrom([new Vector3(-15, 0, -15), new Vector3(15, 0, -15), new Vector3(15, 0, 15), new Vector3(-15, 0, 15)], 0);
        var results = new[] { 1, 3, 8 }.Select(cores => calculator.Grow(new GrowthStart("scripts/pebbles.script", 1, PropertyMap.Empty.WithNumber("every", 0.5), from) { On = surface.Surface, Cores = cores },
            null, CancellationToken.None)).ToList();
        Assert.True(results[0].Pieces.Length > 3000);
        Assert.All(results, result => Assert.Equal(results[0].Pieces.AsEnumerable(), result.Pieces.AsEnumerable()));
        Assert.All(results, result => Assert.Equal(results[0].Asked.AsEnumerable(), result.Asked.AsEnumerable()));
    }

    [Fact]
    public void ACopyGrowsOnTheCopyAndAloneOnTheSame()
    {
        Chain();
        _host.Do("""{"op":"duplicate","objects":["middle","low"],"offset":[0,0,5]}""");
        Assert.Equal([Level.IdOf(Find("low-1"))], On("middle-1"));
        Assert.Equal([Level.IdOf(Find("rock"))], On("low-1"));

        // A prefab has its own.
        _host.Do("""{"op":"make_prefab","objects":["low-1","middle-1"],"prefab":"pile","name":"pile"}""");
        Prefabs.Update(Level, TimeSpan.MaxValue);
        Assert.Equal(2, Level.PiecesOf(Find("pile")).Count());
        var box = Level.BoundsOf(Find("pile"))!.Value;
        Assert.InRange(box.Max.Y, 1.99, 2.01);
        _host.Do("""{"op":"detach_copy","objects":["pile"]}""");
        Assert.Equal([Level.IdOf(Find("pile.low-1"))], On("pile.middle-1"));

        // Normal blocks grow on nothing, and what is on them stays on them.
        _host.Do("""{"op":"make_plain","objects":["middle"]}""");
        Assert.False(Level.Registry.Has<GrownOn>(Find("middle")));
        Assert.Equal(2, Foot("top").Y, 3);
        _host.Do("""{"op":"translate","objects":["middle"],"by":[0,0,1]}""");
        Assert.Equal(1, Foot("top").Z, 3);

        StableId[] On(string name)
        {
            return Level.Registry.TryGet<GrownOn>(Find(name), out var on) ? [.. on.Things] : [];
        }
    }

    [Fact]
    public void ALevelSaysWhatGrowsOnWhat()
    {
        Chain();
        var queries = _host.Packet.GetSingleton<ILevelQueries>();
        Assert.Equal(["low"], queries.Describe(Level, Find("middle")).Living!.On);
        _host.Do("""{"op":"delete","objects":["low"]}""");
        var info = queries.Describe(Level, Find("middle"));
        Assert.Null(info.Living!.On);
        Assert.Contains("low, which was deleted", info.PrefabProblem);
        _host.Do("""{"op":"set_growth","objects":["middle"],"on":["rock"]}""");
        Assert.False(Level.Registry.Has<GrownOnGone>(Find("middle")));
        Assert.Equal(0, Foot("middle").Y, 3);
        _host.Do("""{"op":"set_growth","objects":["middle"],"on":[]}""");
        Assert.Equal(1, Foot("middle").Y, 3);
    }
}
