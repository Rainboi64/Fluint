//
// LivingTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Xunit;

namespace Fluint.Multiplayer.Tests;

/// <summary>Living objects in a shared level: only recipes travel, and everybody grows them alone.</summary>
public sealed class LivingTests : IDisposable
{
    private const string Tree = """
        {"fluint_flow":1,"settings":{"count":3}}
        {"name":"seed","box":"grown-from","to":{"out":["size.in"]}}
        {"name":"size","box":"size","set":{"width":1,"height":3,"depth":1},"to":{"out":["twigs.in"]}}
        {"name":"twigs","box":"split","set":{"count":"$count","length_by_chance":0.5,"name":"twig"},"to":{"out":["piece.in"]}}
        {"name":"piece","box":"piece"}
        """;

    private readonly string _folder = Directory.CreateTempSubdirectory("fluint-shared-living-").FullName;
    private readonly TestHost _annModules;
    private readonly World _world;
    private readonly Player _ann;

    public LivingTests()
    {
        _world = new World(project: Directory.CreateDirectory(Path.Combine(_folder, "hana")).FullName);
        _annModules = new TestHost(Directory.CreateDirectory(Path.Combine(_folder, "ann")).FullName);
        Write("hana");
        _world.Must(_world.HostSession, """{"op":"grow","flow":"tree","position":[0,0,0],"name":"oak","seed":4}""");
        _ann = _world.Join("Ann");
    }

    public void Dispose()
    {
        _world.Dispose();
        _annModules.Dispose();
        Directory.Delete(_folder, true);
    }

    private void Write(string who)
    {
        Directory.CreateDirectory(Path.Combine(_folder, who, "flows"));
        File.WriteAllText(Path.Combine(_folder, who, "flows", "tree.flow"), Tree);
    }

    private static Growth Grown(TestHost modules, LevelDocument level)
    {
        modules.Prefabs.Update(level, TimeSpan.MaxValue);
        return level.Growths.Of(level.IdOf(Assert.Single(level.FindByName("oak"))));
    }

    private void Must(string json)
    {
        var result = _annModules.Editor.ExecuteJson(_ann.Session, json);
        Assert.True(result.Ok, result.Error?.Message);
        _world.Settle();
        _world.AssertSame();
    }

    [Fact]
    public void EverybodyGrowsTheSameThing_AndChangesTravelAsRecipes()
    {
        Write("ann");
        var pieces = Grown(_world.Modules, _world.Level).Pieces;
        Assert.Equal(3, pieces.Length);
        Assert.Equal(pieces.ToList(), Grown(_annModules, _ann.Level).Pieces.ToList()); // To the last bit.

        Must("""{"op":"set_growth","objects":["oak"],"settings":{"count":5}}""");
        Must("""{"op":"change_piece","object":"oak","pieces":["twig 5"],"material":"gold"}""");
        Assert.Equal(5, Grown(_world.Modules, _world.Level).Pieces.Length);
        Assert.Equal("gold", _world.Level.PiecesOf(Assert.Single(_world.Level.FindByName("oak.twig 5"))).Single().Solid!.Faces[0].Material);
        Assert.Equal(2, _world.Level.Objects().Count); // No piece travelled.
        _world.Must(_world.HostSession, """{"op":"set_growth","objects":["oak"],"settings":{"count":2}}""");
        _world.Settle();
        Assert.Equal([new PieceName("twig 5")], Grown(_annModules, _ann.Level).Lost);
    }

    [Fact]
    public void ARemovedOrMovedBranchIsOneObjectAndLooksTheSameForEverybody()
    {
        foreach (var who in (string[])["hana", "ann"])
        {
            File.WriteAllText(Path.Combine(_folder, Directory.CreateDirectory(Path.Combine(_folder, who, "flows")).FullName, "big.flow"),
                File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "tree.flow")));
        }

        _world.Must(_world.HostSession, """{"op":"grow","flow":"big","position":[5,0,0],"name":"big","seed":4,"settings":{"levels":2}}""");
        _world.Settle();
        Grown(_annModules, _ann.Level);
        Must("""{"op":"change_piece","object":"big","pieces":["trunk/branch 1"],"removed":true}""");
        Must("""{"op":"change_piece","object":"big","pieces":["trunk/branch 2"],"position":[9,4,0]}""");
        Assert.Equal(4, _world.Level.Objects().Count);
        Grown(_world.Modules, _world.Level);
        var shown = Shown(_world.Level);
        Assert.Equal(shown, Shown(_ann.Level));
        Assert.Equal(1 + 2 * 10, shown.Count);

        static List<string> Shown(LevelDocument level)
        {
            return [.. level.Objects().SelectMany(entity => level.PiecesOf(entity)).Where(piece => piece.Name.StartsWith("big", StringComparison.Ordinal))
                .Select(piece => $"{piece.Name} {piece.Bounds()}").Order(StringComparer.Ordinal)];
        }
    }

    [Fact]
    public void SomebodyWithoutTheFlowSeesABlock_UntilTheFileIsThere()
    {
        Assert.Equal("Your project has no \"flows/tree.flow\". What it grows is shown as a block until the file is there.", Grown(_annModules, _ann.Level).Problem);
        var oak = Assert.Single(_ann.Level.FindByName("oak"));
        Assert.True(Assert.Single(_ann.Level.PiecesOf(oak)).IsPlaceholder);
        Must("""{"op":"translate","objects":["oak"],"by":[3,0,0]}""");
        Must("""{"op":"set_growth","objects":["oak"],"new_seed":true}""");
        Write("ann");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (Grown(_annModules, _ann.Level).Problem != null)
        {
            Assert.True(clock.Elapsed.TotalSeconds < 20);
            Thread.Sleep(20);
        }

        Assert.Equal(Grown(_world.Modules, _world.Level).Pieces.ToList(), Grown(_annModules, _ann.Level).Pieces.ToList());
    }

    [Theory]
    [InlineData("fluint.grown", """{"flow":"../x.flow","seed":1,"settings":{}}""")]
    [InlineData("fluint.grown", """{"flow":"flows/x.level","seed":1,"settings":{}}""")]
    [InlineData("fluint.grown", """{}""")]
    [InlineData("fluint.grown", """{"flow":null}""")]
    [InlineData("fluint.grown-from", """{"outline":[],"height":0}""")]
    [InlineData("fluint.grown-from", """{"outline":[[1e30,0,0]],"height":0}""")]
    [InlineData("fluint.grown-from", """{"outline":[[0,0,0]],"height":-1}""")]
    [InlineData("fluint.by-hand", """{"piece":""}""")]
    [InlineData("fluint.by-hand", """{}""")]
    public void AGuestCannotSendABadRecipe(string part, string value)
    {
        var before = World.State(_world.Level);
        var id = $"{_ann.Level.Registry.PeerId:x}-f001";
        _ann.AtHost.Receive(Encoding.UTF8.GetBytes($$$$"""{"is":"edit","number":1,"agent":false,"drag":0,"objects":[{"id":"{{{{id}}}}","created":true,"parts":{"fluint.name":{"value":{"value":"bad"}},"{{{{part}}}}":{"value":{{{{value}}}} } } }]}"""));
        for (var i = 0; i < 3; i++)
        {
            _world.Now += 1000;
            _world.Host.Pump(_world.Now);
        }

        Assert.Equal(before, World.State(_world.Level));
        Assert.Empty(_world.Level.FindByName("bad"));
    }
}
