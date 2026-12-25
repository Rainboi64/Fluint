//
// GrowthTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Playing;
using Xunit;

namespace Fluint.Scripts.Tests;

/// <summary>A script grows a living thing, which then is like every other one.</summary>
public sealed class GrowthTests : IDisposable
{
    private readonly ScriptHost _host = new();

    public GrowthTests()
    {
        _host.Write("scripts/tree.script", ScriptHost.Sample("tree"));
    }

    private IPrefabs Prefabs => _host.Packet.GetSingleton<IPrefabs>();

    public void Dispose()
    {
        _host.Dispose();
    }

    private Entity Plant(string more = "")
    {
        _host.Do($$"""{"op":"grow","script":"tree.script","position":[10,0,0],"seed":3,"name":"oak"{{more}}}""");
        return Oak();
    }

    private Entity Oak()
    {
        Prefabs.Update(_host.Level, TimeSpan.MaxValue);
        return Assert.Single(_host.Level.FindByName("oak"));
    }

    private Growth Growth => _host.Level.Growths.Of(_host.Level.IdOf(Oak()));

    [Fact]
    public void TheTreeGrows_WithNamesForItsPieces()
    {
        Plant();
        Assert.Null(Growth.Problem);
        Assert.Equal(1 + 3 + 9 + 27 + 81 + 243, Growth.Pieces.Length);
        var names = Growth.Pieces.Select(piece => piece.Name.Path).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
        Assert.Contains("Branch", names);
        Assert.Contains("Branch/Branch 2/Branch 1", names);
        Assert.Contains("scripts/tree.script", _host.State());
    }

    [Fact]
    public void ASettingChangesIt_AndUndoBringsItBack()
    {
        Plant(""","settings":{"Steps left":2}""");
        Assert.Equal(13, Growth.Pieces.Length);
        var before = Growth.Pieces.ToList();
        _host.Do("""{"op":"set_growth","objects":["oak"],"settings":{"Steps left":1}}""");
        Assert.Equal(4, Growth.Pieces.Length);
        Assert.True(_host.Editor.Undo(_host.Session).Ok);
        Assert.Equal(before, Growth.Pieces.ToList());
    }

    [Fact]
    public void APieceChangedByHandStaysChanged_AndIsFoundAgainByItsName()
    {
        Plant();
        _host.Do("""{"op":"change_piece","object":"oak","pieces":["Branch/Branch 2"],"material":"gold"}""");
        var changed = _host.Level.Growths.ChangeOf(_host.Level.IdOf(Oak()), new PieceName("Branch/Branch 2"))!.Value;
        Assert.Equal(1 + 3 + 9 + 27 + 81, _host.Level.PiecesOf(changed).Count()); // With everything that grows on it.
        _host.Do("""{"op":"set_growth","objects":["oak"],"settings":{"Steps left":2,"Length":3}}""");
        Oak();
        Assert.Empty(Growth.Lost);
        Assert.Equal(4, _host.Level.PiecesOf(changed).Count());
        Assert.All(_host.Level.PiecesOf(changed).First().Solid!.Faces, face => Assert.Equal("gold", face.Material));
        _host.Do("""{"op":"set_growth","objects":["oak"],"settings":{"Steps left":0}}""");
        Oak();
        Assert.Equal([new PieceName("Branch/Branch 2")], Growth.Lost);
    }

    [Fact]
    public void TheBrushPaintsWithAScript()
    {
        _host.Do("""{"op":"paint","script":"tree.script","points":[[1,0,1],[11,0,1]],"spacing":2,"settings":{"Steps left":1}}""");
        Prefabs.Update(_host.Level, TimeSpan.MaxValue);
        var trees = _host.Level.Objects().Where(_host.Level.Registry.Has<Grown>).Select(tree => _host.Level.Growths.Of(_host.Level.IdOf(tree))).ToList();
        Assert.Equal(6, trees.Count);
        Assert.All(trees, tree => Assert.Equal(4, tree.Pieces.Length));
        Assert.True(_host.Editor.Undo(_host.Session).Ok);
        Assert.Empty(_host.Level.Objects());
    }

    [Fact]
    public void WhenItsFileChanges_ItGrowsAgain()
    {
        Plant(""","settings":{"Steps left":1}""");
        _host.Write("scripts/tree.script", ScriptHost.Sample("tree").Replace("\"times\":3", "\"times\":5"));
        Prefabs.Update(_host.Level, TimeSpan.MaxValue);
        Assert.Equal(6, Growth.Pieces.Length);
    }

    [Fact]
    public void ItIsTheSameOnAnyNumberOfCores_AndTooManyPiecesAreSaid()
    {
        var calculator = _host.Packet.GetSingleton<IGrowthCalculator>();
        var grown = new[] { 1, 4 }.Select(cores => calculator.Grow(new GrowthStart("scripts/tree.script", 1, PropertyMap.Empty, GrownFrom.Point) { Cores = cores }, null, CancellationToken.None)).ToList();
        Assert.Equal(grown[0].Pieces.ToList(), grown[1].Pieces.ToList());
        Assert.Empty(grown[0].Warnings);

        var failed = Assert.Throws<ScriptException>(() => calculator.Grow(new GrowthStart("scripts/tree.script", 1, PropertyMap.Empty.With("Steps left", "12"), GrownFrom.Point), null, CancellationToken.None));
        Assert.Contains("20000 pieces", failed.Message);
        Assert.Equal("Branch/wood", failed.Box);
        var line = new GrownFrom([default, new Fluint.Layer.Mathematics.Vector3(5, 0, 0)], 0, true);
        Assert.Contains("grows from a point, and this is a line", Assert.Throws<LevelEditException>(() => calculator.Grow(new GrowthStart("scripts/tree.script", 1, PropertyMap.Empty, line), null, CancellationToken.None)).Message);
    }

    [Fact]
    public void AFenceGrowsAlongALine()
    {
        const string fence = """
            {"name":"line","box":"grow-from-line","then":"posts"}
            {"name":"along","box":"points-along","from":{"points":"line.points"},"set":{"every":1}}
            {"name":"posts","box":"for-each","from":{"list":"along"},"then":{"each":"post"}}
            {"name":"post","box":"make-block","from":{"at":"posts.item"},"set":{"thick":0.1}}
            """;
        Assert.Equal("", _host.Problems(fence));
        var grown = _host.Packet.GetSingleton<IGrowthCalculator>().Grow(new GrowthStart("scripts/fence.script", 1, PropertyMap.Empty, new GrownFrom([default, new Fluint.Layer.Mathematics.Vector3(5, 0, 0)], 0, true))
        {
            Script = _host.Read(fence)
        }, null, CancellationToken.None);
        Assert.Equal(["post 1", "post 2", "post 3", "post 4", "post 5", "post 6"], grown.Pieces.Select(piece => piece.Name.Path));
    }

    [Fact]
    public void WhatHappensAgainAndAgainNeverGrows()
    {
        Assert.Contains("never be fully grown", _host.Problems(ScriptHost.Sample("tree") + """{"name":"b","box":"beat"}""" + "\n"));
    }

    [Fact]
    public void APieceKeepsItsNameAndItsChance_WhenThereIsOneMoreBesideIt()
    {
        _host.Write("scripts/leafy.script", ScriptHost.Sample("leafy-tree"));
        var three = Grow("leafy", 3).ToDictionary(piece => piece.Name);
        var four = Grow("leafy", 4).ToDictionary(piece => piece.Name);
        Assert.True(four.Count > three.Count);
        Assert.All(three.Keys, name => Assert.Contains(name, four.Keys));

        // How large a leaf is is left to chance, and it stays what it was with one more branch on the tree.
        Assert.All(three, one => Assert.Equal(one.Value.Size, four[one.Key].Size));
        Assert.True(three.Values.Select(piece => piece.Size).Distinct().Count() > three.Count / 2);

        List<Piece> Grow(string name, int branches)
        {
            var settings = PropertyMap.Empty.WithNumber("Branches", branches).WithNumber("Levels", 2);
            return [.. _host.Packet.GetSingleton<IGrowthCalculator>().Grow(new GrowthStart($"scripts/{name}.script", 1, settings, GrownFrom.Point), null, CancellationToken.None).Pieces];
        }
    }

    [Fact]
    public void ItGrowsAgain_WhenAFunctionOfAnotherScriptChanges()
    {
        const string shapes = """
            {"fluint_script":1}
            {"function":"Post","takes":[{"name":"at","type":"place"}]}
            {"name":"function","in":"Post","box":"function","then":"block"}
            {"name":"block","in":"Post","box":"make-block","from":{"at":"function.at"},"set":{"long":2}}
            """;
        _host.Write("scripts/shapes.script", shapes);
        _host.Write("scripts/outer.script", """
            {"fluint_script":1}
            {"name":"grow","box":"grow-from-point","then":"post"}
            {"name":"post","box":"scripts/shapes.script:Post","from":{"at":"grow.place"}}
            """);
        var calculator = _host.Packet.GetSingleton<IGrowthCalculator>();
        var before = calculator.FingerprintOf("scripts/outer.script");
        Assert.Equal(before, calculator.FingerprintOf("scripts/outer.script"));
        _host.Write("scripts/shapes.script", shapes.Replace("\"long\":2", "\"long\":3"));
        Assert.NotEqual(before, calculator.FingerprintOf("scripts/outer.script"));
        Assert.Equal(3, Assert.Single(Grow("outer").Pieces).Size.Y);
    }

    [Fact]
    public void PiecesWithTheSameNameAreNumbered_AndThatIsSaid()
    {
        _host.Write("scripts/same.script", """
            {"fluint_script":1}
            {"name":"grow","box":"grow-from-point","then":"each"}
            {"name":"each","box":"for-each","set":{"list":[1,2,3],"called":"x"},"then":{"each":"post"}}
            {"name":"post","box":"make-block","from":{"at":"grow.place"}}
            """);
        var grown = Grow("same");
        Assert.Equal(["post x", "post x (2)", "post x (3)"], grown.Pieces.Select(piece => piece.Name.Path));
        var warning = Assert.Single(grown.Warnings);
        Assert.Equal(("post", false), (warning.Box, warning.IsError));
    }

    [Fact]
    public void WhatGrowsNothingIsSaid()
    {
        _host.Write("scripts/plain.script", "{\"fluint_script\":1}\n{\"name\":\"go\",\"box\":\"start\"}");
        Assert.Equal("script_grows_nothing", Assert.Throws<LevelEditException>(() => Grow("plain")).Code);
    }

    private GrowthResult Grow(string name)
    {
        return _host.Packet.GetSingleton<IGrowthCalculator>().Grow(new GrowthStart($"scripts/{name}.script", 1, PropertyMap.Empty, GrownFrom.Point), null, CancellationToken.None);
    }
}
