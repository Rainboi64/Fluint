//
// PaintTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Scripts.Tests;

/// <summary>Strokes, through the operation that people and agents share.</summary>
public sealed class PaintTests : IDisposable
{
    private const string Post = """
        {"fluint_script":1}
        {"variable":"height","type":"number","default":1,"setting":true}
        {"name":"seed","box":"grow-from-point","then":"piece"}
        {"name":"height","box":"get:height"}
        {"name":"piece","box":"make-block","from":{"at":"seed.place","long":"height"}}
        """;

    private readonly ScriptHost _host = new();

    public PaintTests()
    {
        _host.Write("scripts/post.script", Post);
        _host.Write("scripts/other.script", Post);
        _host.Write("scripts/row.script", Many("line"));
        _host.Write("scripts/field.script", Many("area", "volume"));
    }

    private LevelDocument Level => _host.Level;

    /// <summary>One post at each point of a line or area.</summary>
    private static string Many(params string[] kinds)
    {
        return string.Join('\n', ["{\"fluint_script\":1}", .. kinds.SelectMany(kind => new[]
        {
            $$$"""{"name":"{{{kind}}}","box":"grow-from-{{{kind}}}","then":"each of {{{kind}}}"}""",
            $$$"""{"name":"each of {{{kind}}}","box":"for-each","from":{"list":"{{{kind}}}.points"},"then":{"each":"post of {{{kind}}}"}}""",
            $$$"""{"name":"post of {{{kind}}}","box":"make-block","from":{"at":"each of {{{kind}}}.item"}}"""
        })]);
    }

    public void Dispose()
    {
        _host.Dispose();
    }

    private void Box(string name, string min, string max)
    {
        _host.Do($$"""{"op":"create_box","min":{{min}},"max":{{max}},"name":"{{name}}"}""");
    }

    private StableId Id(string name)
    {
        return Level.IdOf(Assert.Single(Level.FindByName(name)));
    }

    private List<(Pose Pose, GrownFrom From, StableId[] On, int Seed)> Living(string script = "scripts/post.script")
    {
        var found = new List<(Pose, GrownFrom, StableId[], int)>();
        foreach (var entity in Level.Objects())
        {
            if (Level.Registry.TryGet<Grown>(entity, out var grown) && grown.Script == script)
            {
                Level.Registry.TryGet<GrownFrom>(entity, out var from);
                Level.Registry.TryGet<GrownOn>(entity, out var on);
                found.Add((Level.PoseOf(entity), from, [.. on.Things], grown.Seed));
            }
        }

        return [.. found.OrderBy(one => one.Item4)];
    }

    private string Fail(string json)
    {
        var before = _host.State();
        var result = _host.Editor.ExecuteJson(_host.Session, json);
        Assert.False(result.Ok);
        Assert.Equal(before, _host.State());
        return result.Error!.Code;
    }

    private static Double3 UpOf(Pose pose)
    {
        return pose.DirectionToWorld(new Double3(0, 1, 0));
    }

    [Fact]
    public void AStrokePlantsManyThingsInOneUndoStep()
    {
        Box("floor", "[0,-1,0]", "[20,0,20]");
        var before = _host.State();
        _host.Do("""{"op":"paint","script":"post","points":[[1,0,1],[11,0,1]],"spacing":2,"settings":{"height":3}}""");
        var made = Living();
        Assert.Equal([1f, 3, 5, 7, 9, 11], made.Select(one => one.Pose.Position.X));
        Assert.Equal([1, 2, 3, 4, 5, 6], made.Select(one => one.Seed));
        Assert.All(made, one => Assert.Equal([Id("floor")], one.On));
        Assert.All(made, one => Assert.Equal(StrokeKind.Point, one.From.Kind));
        Assert.True(_host.Editor.Undo(_host.Session).Ok);
        Assert.Equal(before, _host.State());
    }

    [Fact]
    public void WidthAndChanceSpreadThemAndNobodyStandsPastAnEdge()
    {
        Box("floor", "[0,-1,0]", "[20,0,4]");
        // Five rows from 4 m before the middle to 4 m behind it, and the floor ends after 3 and 1.
        _host.Do("""{"op":"paint","script":"post","points":[[1,0,1],[9,0,1]],"spacing":2,"width":8}""");
        Assert.Equal(5 * 2, Living().Count);
        Assert.All(Living(), one => Assert.InRange(one.Pose.Position.Z, 0, 4));

        _host.Do("""{"op":"paint","script":"other","points":[[1,0,2],[19,0,2]],"spacing":1,"width":2,"chance":1}""");
        var places = Living("scripts/other.script").Select(one => one.Pose.Position).ToList();
        Assert.True(places.Count > 25);
        Assert.Contains(places, place => Math.Abs(place.X - MathF.Round(place.X)) > 0.1f);
        Assert.All(places, place => Assert.All(places.Where(other => (other - place).Length() > 0), other => Assert.True((other - place).Length() > 0.49)));
    }

    [Fact]
    public void GoingBackOverAStrokePlantsNothingTwice()
    {
        _host.Do("""{"op":"paint","script":"post","points":[[0,0,0],[10,0,0],[0,0,0]],"spacing":1}""");
        Assert.Equal(11, Living().Count);
        Assert.All(Living(), one => Assert.Empty(one.On));
    }

    [Fact]
    public void UpAWallAndBelowACeilingTheyLeadAwayFromIt()
    {
        Box("wall", "[0,0,0]", "[10,10,1]");
        Box("ceiling", "[0,10,0]", "[10,11,10]");
        _host.Do("""{"op":"paint","script":"post","points":[[5,1,1],[5,9,1]],"spacing":2}""");
        Assert.Equal(5, Living().Count);
        Assert.All(Living(), one =>
        {
            Assert.Equal([Id("wall")], one.On);
            Assert.Equal(1, UpOf(one.Pose).Z, 5);
            Assert.Equal(1, one.Pose.DirectionToWorld(new Double3(0, 0, -1)).Y, 5); // Its north is up.
        });
        _host.Do("""{"op":"paint","script":"other","points":[[2,10,5],[8,10,5]],"spacing":2}""");
        Assert.Equal(4, Living("scripts/other.script").Count);
        Assert.All(Living("scripts/other.script"), one => Assert.Equal(-1, UpOf(one.Pose).Y, 5));
        _host.Do("""{"op":"paint","script":"other","points":[[2,5,1]],"upright":true,"seed":50}""");
        Assert.Equal(1, UpOf(Living("scripts/other.script")[^1].Pose).Y, 5);
    }

    [Fact]
    public void AStrokeAcrossTwoThingsBelongsToBoth()
    {
        Box("low", "[0,-1,0]", "[5,0,5]");
        Box("high", "[5,-1,0]", "[10,1,5]");
        _host.Do("""{"op":"paint","script":"row","points":[[1,0,2],[4.9,0,2],[5.1,1,2],[9,1,2]]}""");
        var row = Assert.Single(Living("scripts/row.script"));
        Assert.Equal(StrokeKind.Line, row.From.Kind);
        Assert.Equal(new[] { Id("low"), Id("high") }.Order(), row.On.Order());
        Assert.Equal(new Vector3(1, 0, 2), row.Pose.Position);

        // Many things only grow on the one they are on.
        _host.Do("""{"op":"paint","script":"post","points":[[1,0,2],[4.9,0,2],[5.1,1,2],[9,1,2]],"spacing":1}""");
        Assert.All(Living(), one => Assert.Equal([one.Pose.Position.X < 5 ? Id("low") : Id("high")], one.On));
        Assert.All(Living(), one => Assert.Equal(one.Pose.Position.X < 5 ? 0 : 1, one.Pose.Position.Y, 4));
    }

    [Fact]
    public void AnAreaLiesOnTheSlopeAndCanBePulledUp()
    {
        Box("slope", "[-10,-1,-10]", "[10,0,10]");
        _host.Do("""{"op":"rotate","objects":["slope"],"axis":"z","degrees":30,"pivot":[0,0,0]}""");
        var (cos, sin) = (Math.Cos(Math.PI / 6), 0.5);
        string At(double x, double z)
        {
            return FormattableString.Invariant($"[{x * cos},{x * sin},{z}]");
        }

        _host.Do($$"""{"op":"paint","script":"field","points":[{{At(-2, -2)}},{{At(2, -2)}},{{At(2, 2)}},{{At(-2, 2)}}]}""");
        var field = Assert.Single(Living("scripts/field.script"));
        Assert.Equal(StrokeKind.Area, field.From.Kind);
        Assert.Equal(cos, UpOf(field.Pose).Y, 4);
        Assert.All(field.From.Points, point => Assert.Equal(0, point.Y, 3));
        _host.Do($$"""{"op":"paint","script":"field","kind":"volume","height":4,"upright":true,"points":[{{At(-2, -2)}},{{At(2, -2)}},{{At(2, 2)}},{{At(-2, 2)}}]}""");
        var tall = Living("scripts/field.script")[1];
        Assert.Equal((StrokeKind.Volume, 4f), (tall.From.Kind, tall.From.Height));
        Assert.Equal(1, UpOf(tall.Pose).Y, 6);
        Assert.Equal([Id("slope")], tall.On);
    }

    [Fact]
    public void ItLooksThroughWhatTheSameScriptHasGrownAndCanBeToldOtherwise()
    {
        Box("floor", "[-5,-1,-5]", "[5,0,5]");
        _host.Do("""{"op":"grow","script":"post","position":[0,0,0],"on":["floor"],"name":"old"}""");
        _host.Packet.GetSingleton<IPrefabs>().Update(Level, TimeSpan.MaxValue);
        _host.Do("""{"op":"paint","script":"post","points":[[0,1,0]]}""");
        Assert.Empty(Living()[^1].On);
        _host.Do("""{"op":"paint","script":"other","points":[[0,1,0]]}""");
        Assert.Equal([Id("old")], Assert.Single(Living("scripts/other.script")).On);
        _host.Do("""{"op":"paint","script":"post","points":[[0,3,0]],"on":["old"]}""");
        Assert.Equal((1f, Id("old")), (Living()[^1].Pose.Position.Y, Assert.Single(Living()[^1].On)));
        _host.Do("""{"op":"paint","script":"post","points":[[0,0,0]],"on":[]}""");
        Assert.Empty(Living()[^1].On);

        // What is hidden cannot be painted on.
        _host.Do("""{"op":"arrange","objects":["floor"],"hidden":true}""");
        _host.Do("""{"op":"paint","script":"post","points":[[3,0,3]]}""");
        Assert.Empty(Living()[^1].On);
    }

    [Theory]
    [InlineData("script_takes", """{"op":"paint","script":"row","kind":"area","points":[[0,0,0],[1,0,0],[1,0,1]]}""")]
    [InlineData("script_takes", """{"op":"paint","script":"post","kind":"line","points":[[0,0,0],[1,0,0]]}""")]
    [InlineData("out_of_range", """{"op":"paint","script":"row","points":[[0,0,0]]}""")]
    [InlineData("out_of_range", """{"op":"paint","script":"post","points":[]}""")]
    [InlineData("out_of_range", """{"op":"paint","script":"post","points":[[0,0,0],[1,0,0]],"spacing":0}""")]
    [InlineData("out_of_range", """{"op":"paint","script":"field","kind":"volume","points":[[0,0,0],[1,0,0],[1,0,1]]}""")]
    [InlineData("too_many", """{"op":"paint","script":"post","points":[[0,0,0],[1000,0,0]],"spacing":0.1}""")]
    [InlineData("too_small", """{"op":"paint","script":"field","points":[[0,0,0],[1,0,0],[2,0,0]]}""")]
    [InlineData("too_small", """{"op":"paint","script":"row","points":[[1,0,0],[1,0,0]]}""")]
    [InlineData("unknown_setting", """{"op":"paint","script":"post","points":[[1,0,0]],"settings":{"nothing":1}}""")]
    public void WhatCannotBePaintedChangesNothing(string code, string json)
    {
        Assert.Equal(code, Fail(json));
    }

    [Fact]
    public void ThePlanIsWhatIsBuilt()
    {
        Box("floor", "[-10,-1,-10]", "[10,0,10]");
        var stroke = new Stroke(new Brush("scripts/post.script", StrokeKind.Point, 1, 3, 0.7f), [new Vector3(-8, 0, 0), new Vector3(8, 0, 3)]);
        var plan = _host.Packet.GetSingleton<IStrokes>().Plan(Level, stroke);
        _host.Do("""{"op":"paint","script":"post","points":[[-8,0,0],[8,0,3]],"spacing":1,"width":3,"chance":0.7,"group":"stroke"}""");
        Assert.Equal(plan.Select(one => (one.Pose, one.Seed)).ToArray(), Living().Select(one => (one.Pose, one.Seed)).ToArray());
        Assert.Equal(plan.Length, Level.MembersOf(Assert.Single(Level.FindByName("stroke"))).Count);
    }

    [Fact]
    public void TheSamplesGrowFromTheirKindOfStroke()
    {
        foreach (var name in new[] { "fence", "stones", "ivy" })
        {
            _host.Write($"scripts/{name}.script", ScriptHost.Sample(name));
            Assert.Empty(_host.Runner.Check($"scripts/{name}.script"));
        }

        Box("slope", "[-10,-1,-10]", "[10,0,10]");
        _host.Do("""{"op":"rotate","objects":["slope"],"axis":"z","degrees":20,"pivot":[0,0,0]}""");
        var rise = Math.Tan(20 * Math.PI / 180);
        _host.Do($$"""{"op":"paint","script":"fence","upright":true,"points":[{{On(-5, -5)}},{{On(5, -5)}},{{On(5, 3)}}]}""");
        var posts = Pieces("fence-1").Where(piece => piece.Name.Path.Contains("post", StringComparison.Ordinal)).ToList();
        Assert.Equal(10, posts.Count);
        Assert.Equal(9 * 2, Pieces("fence-1").Count - posts.Count);
        Assert.All(posts, post => Assert.Equal(post.Place.X * rise, post.Place.Y, 2));

        _host.Do($$"""{"op":"paint","script":"stones","points":[{{On(-4, -4)}},{{On(4, -4)}},{{On(4, 4)}},{{On(-4, 4)}}]}""");
        Assert.InRange(Pieces("stones-1").Count, 60, 80);

        Box("wall", "[20,0,0]", "[30,3,1]");
        _host.Do("""{"op":"paint","script":"ivy","points":[[25,0.3,1]]}""");
        var shoots = Pieces("ivy-1").Where(piece => !piece.Name.Path.Contains("leaf")).ToList();
        Assert.Equal(1 + 2 + 4 + 8 + 16 + 32 + 64, shoots.Count);
        Assert.All(shoots, shoot => Assert.True(shoot.Place is { Z: > 0.99f and < 1.01f } || shoot.Place.Y > 2.99f || shoot.Place.Y < 0.01f, $"{shoot.Name.Path} is at {shoot.Place}"));
        Assert.True(shoots.Max(shoot => shoot.Place.Y) > 2);

        string On(double x, double z)
        {
            return FormattableString.Invariant($"[{x},{x * rise},{z}]");
        }

        List<(PieceName Name, Vector3 Place)> Pieces(string name)
        {
            _host.Packet.GetSingleton<IPrefabs>().Update(Level, TimeSpan.MaxValue);
            var growth = Level.Growths.Of(Id(name));
            Assert.Null(growth.Problem);
            var pose = Level.PoseOf(Assert.Single(Level.FindByName(name)));
            return [.. growth.Pieces.Select(piece => (piece.Name, pose.ToWorld(piece.Pose).Position))];
        }
    }

    [Fact]
    public void ALineInAFileIsReadBackAndAnOldOutlineStaysWhatItWas()
    {
        const string old = """{"height":2,"outline":[[0,0,0],[4,0,0],[4,0,4]]}""";
        var area = LevelJson.Deserialize<GrownFrom>(old);
        Assert.Equal(StrokeKind.Volume, area.Kind);
        Assert.Equal(old, LevelJson.Serialize(area));
        var line = new GrownFrom(area.Points, 0, true);
        Assert.Equal(StrokeKind.Line, line.Kind);
        Assert.Equal(line, LevelJson.Deserialize<GrownFrom>(LevelJson.Serialize(line)));
        Assert.NotEqual(line, line with { IsLine = false });
    }

    [Fact]
    public void AxesBecomeTheRotationThatHasThem()
    {
        var random = new Random(5);
        for (var i = 0; i < 1000; i++)
        {
            var (up, east) = (Any(), Any());
            var pose = new Pose(Vector3.Zero, Pose.RotationFromAxes(up, east));
            Assert.InRange((pose.DirectionToWorld(new Double3(0, 1, 0)) - up.Normalized()).Length, 0, 1e-5);
            Assert.InRange(Math.Abs(Double3.Dot(pose.DirectionToWorld(new Double3(0, 0, 1)), east)), 0, 1e-5);
            Assert.True(Double3.Dot(pose.DirectionToWorld(new Double3(1, 0, 0)), east) > 0);
        }

        Assert.Equal(Quaternion.Identity, Pose.RotationFromAxes(new Double3(0, 1, 0), new Double3(1, 0, 0)));

        Double3 Any()
        {
            return new Double3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5);
        }
    }
}
