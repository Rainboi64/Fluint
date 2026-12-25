//
// LivingTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Multiplayer.Tests;

/// <summary>Living objects in a shared level: only recipes travel, and everybody grows them alone.</summary>
public sealed class LivingTests : IDisposable
{
    private const string Tree = """
        {"fluint_script":1}
        {"variable":"count","type":"whole","default":3,"setting":true}
        {"name":"seed","box":"grow-from-point","then":"twigs"}
        {"name":"count","box":"get:count"}
        {"name":"twigs","box":"repeat","from":{"times":"count"},"then":{"each":"twig"}}
        {"name":"around","box":"times","set":{"b":70},"from":{"a":"twigs.number"}}
        {"name":"aside","box":"turn","set":{"tilt":40},"from":{"from":"seed.place","around":"around"}}
        {"name":"how long","box":"random","set":{"from":1,"to":3}}
        {"name":"twig","box":"make-block","from":{"at":"aside","long":"how long"}}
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
        _world.Must(_world.HostSession, """{"op":"grow","script":"tree","position":[0,0,0],"name":"oak","seed":4}""");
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
        Directory.CreateDirectory(Path.Combine(_folder, who, "scripts"));
        File.WriteAllText(Path.Combine(_folder, who, "scripts", "tree.script"), Tree);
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
            File.WriteAllText(Path.Combine(_folder, Directory.CreateDirectory(Path.Combine(_folder, who, "scripts")).FullName, "big.script"),
                File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "leafy-tree.script")));
        }

        _world.Must(_world.HostSession, """{"op":"grow","script":"big","position":[5,0,0],"name":"big","seed":4,"settings":{"Levels":2}}""");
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
    public void AGuestPaintsOnAThing_AndItFollowsForEverybody()
    {
        const string standing = """
            {"fluint_script":1}
            {"variable":"height","type":"number","default":1,"setting":true}
            {"name":"seed","box":"grow-from-point","then":"piece"}
            {"name":"height","box":"get:height"}
            {"name":"on","box":"on-surface","from":{"at":"seed.place"}}
            {"name":"piece","box":"make-block","set":{"thick":0.31},"from":{"at":"on.place","long":"height"}}
            """;
        Write("ann");
        foreach (var who in (string[])["hana", "ann"])
        {
            File.WriteAllText(Path.Combine(_folder, who, "scripts", "low.script"), standing);
            File.WriteAllText(Path.Combine(_folder, who, "scripts", "high.script"), standing);
        }

        _world.Must(_world.HostSession, """[{"op":"create_box","name":"rock","min":[-10,-1,-10],"max":[10,0,10]},{"op":"rotate","objects":["rock"],"axis":"z","degrees":13,"pivot":[0,0,0]}]""");
        _world.Settle();
        Must("""{"op":"paint","script":"low","points":[[-3,0,1],[3,0,1]],"on":["rock"],"spacing":3,"width":3}""");
        Same("low-1");
        Must("""{"op":"grow","script":"high","position":[0,1,1],"on":["low-1"],"name":"top"}""");
        Same("top");

        // The host moves the lowest, and the guest gives the middle another form.
        var top = PlaceOf(_ann.Level, "top");
        _world.Must(_world.HostSession, """{"op":"translate","objects":["rock"],"by":[1,2,0]}""");
        _world.Settle();
        _world.AssertSame();
        Assert.Equal(top + new Vector3(1, 2, 0), PlaceOf(_ann.Level, "top"));
        Must("""{"op":"set_growth","objects":["low-1"],"settings":{"height":2.5}}""");
        Same("low-1");
        Same("top");

        // Deleted by one while the other changes it. Both have the same afterwards, and undo brings the link back.
        Must("""{"op":"delete","objects":["low-1"]}""");
        Same("top");
        Assert.Contains("low-1", _world.Level.Growths.GoneText(Assert.Single(_world.Level.FindByName("top"))));
        Assert.True(_annModules.Editor.Undo(_ann.Session).Ok);
        _world.Settle();
        _world.AssertSame();
        Assert.Null(_world.Level.Growths.GoneText(Assert.Single(_world.Level.FindByName("top"))));

        // Each alone is fine, and together they would be a circle.
        Must("""[{"op":"grow","script":"low","position":[20,0,0],"name":"a"},{"op":"grow","script":"low","position":[21,0,0],"name":"b"}]""");
        _world.Must(_world.HostSession, """{"op":"set_growth","objects":["a"],"on":["b"]}""");
        Assert.True(_annModules.Editor.ExecuteJson(_ann.Session, """{"op":"set_growth","objects":["b"],"on":["a"]}""").Ok);
        _world.Settle();
        _world.AssertSame();
        Assert.False(_world.Level.Registry.Has<GrownOn>(_world.Level.FindByName("b")[0]));
        Assert.Contains(_ann.Notices, notice => notice.Contains("would grow on itself"));

        static Vector3 PlaceOf(LevelDocument level, string name)
        {
            return level.PoseOf(level.FindByName(name)[0]).Position;
        }

        void Same(string name)
        {
            var (here, there) = (Of(_world.Modules, _world.Level), Of(_annModules, _ann.Level));
            Assert.Null(here.Problem);
            Assert.NotEmpty(here.Pieces);
            Assert.Equal(here.Pieces.ToList(), there.Pieces.ToList()); // To the last bit.

            Growth Of(TestHost modules, LevelDocument level)
            {
                modules.Prefabs.Update(level, TimeSpan.MaxValue);
                return level.Growths.Of(level.IdOf(Assert.Single(level.FindByName(name))));
            }
        }
    }

    [Fact]
    public void SomebodyWithoutTheScriptSeesABlock_UntilTheFileIsThere()
    {
        Assert.Equal("Your project has no \"scripts/tree.script\". What it grows is shown as a block until the file is there.", Grown(_annModules, _ann.Level).Problem);
        var oak = Assert.Single(_ann.Level.FindByName("oak"));
        Assert.True(Assert.Single(_ann.Level.PiecesOf(oak)).IsPlaceholder);
        Must("""{"op":"translate","objects":["oak"],"by":[3,0,0]}""");
        Must("""{"op":"set_growth","objects":["oak"],"new_seed":true}""");
        Write("ann");
        Patient.Until(() => Grown(_annModules, _ann.Level).Problem == null);

        Assert.Equal(Grown(_world.Modules, _world.Level).Pieces.ToList(), Grown(_annModules, _ann.Level).Pieces.ToList());
    }

    [Theory]
    [InlineData("fluint.grown", """{"script":"../x.script","seed":1,"settings":{}}""")]
    [InlineData("fluint.grown", """{"script":"scripts/x.level","seed":1,"settings":{}}""")]
    [InlineData("fluint.grown", """{}""")]
    [InlineData("fluint.grown", """{"script":null}""")]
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
