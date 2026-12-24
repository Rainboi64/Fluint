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

namespace Fluint.Flows.Tests;

/// <summary>Strokes, through the operation that people and agents share.</summary>
public sealed class PaintTests : IDisposable
{
    private const string Post = """
        {"fluint_flow":1,"settings":{"height":1}}
        {"name":"seed","box":"grown-from","to":{"out":["size.in"]}}
        {"name":"size","box":"size","set":{"width":0.2,"height":"$height","depth":0.2},"to":{"out":["piece.in"]}}
        {"name":"piece","box":"piece"}
        """;

    private readonly FlowHost _host = new();

    public PaintTests()
    {
        _host.Write("flows/post.flow", Post);
        _host.Write("flows/other.flow", Post);
        _host.Write("flows/row.flow", Post.Replace("\"settings\"", "\"takes\":[\"line\"],\"settings\""));
        _host.Write("flows/field.flow", Post.Replace("\"settings\"", "\"takes\":[\"area\",\"volume\"],\"settings\""));
    }

    private LevelDocument Level => _host.Level;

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

    private List<(Pose Pose, GrownFrom From, StableId[] On, int Seed)> Living(string flow = "flows/post.flow")
    {
        var found = new List<(Pose, GrownFrom, StableId[], int)>();
        foreach (var entity in Level.Objects())
        {
            if (Level.Registry.TryGet<Grown>(entity, out var grown) && grown.Flow == flow)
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
        _host.Do("""{"op":"paint","flow":"post","points":[[1,0,1],[11,0,1]],"spacing":2,"settings":{"height":3}}""");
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
        _host.Do("""{"op":"paint","flow":"post","points":[[1,0,1],[9,0,1]],"spacing":2,"width":8}""");
        Assert.Equal(5 * 2, Living().Count);
        Assert.All(Living(), one => Assert.InRange(one.Pose.Position.Z, 0, 4));

        _host.Do("""{"op":"paint","flow":"other","points":[[1,0,2],[19,0,2]],"spacing":1,"width":2,"chance":1}""");
        var places = Living("flows/other.flow").Select(one => one.Pose.Position).ToList();
        Assert.True(places.Count > 25);
        Assert.Contains(places, place => Math.Abs(place.X - MathF.Round(place.X)) > 0.1f);
        Assert.All(places, place => Assert.All(places.Where(other => (other - place).Length() > 0), other => Assert.True((other - place).Length() > 0.49)));
    }

    [Fact]
    public void GoingBackOverAStrokePlantsNothingTwice()
    {
        _host.Do("""{"op":"paint","flow":"post","points":[[0,0,0],[10,0,0],[0,0,0]],"spacing":1}""");
        Assert.Equal(11, Living().Count);
        Assert.All(Living(), one => Assert.Empty(one.On));
    }

    [Fact]
    public void UpAWallAndBelowACeilingTheyLeadAwayFromIt()
    {
        Box("wall", "[0,0,0]", "[10,10,1]");
        Box("ceiling", "[0,10,0]", "[10,11,10]");
        _host.Do("""{"op":"paint","flow":"post","points":[[5,1,1],[5,9,1]],"spacing":2}""");
        Assert.Equal(5, Living().Count);
        Assert.All(Living(), one =>
        {
            Assert.Equal([Id("wall")], one.On);
            Assert.Equal(1, UpOf(one.Pose).Z, 5);
            Assert.Equal(1, one.Pose.DirectionToWorld(new Double3(0, 0, -1)).Y, 5); // Its north is up.
        });
        _host.Do("""{"op":"paint","flow":"other","points":[[2,10,5],[8,10,5]],"spacing":2}""");
        Assert.Equal(4, Living("flows/other.flow").Count);
        Assert.All(Living("flows/other.flow"), one => Assert.Equal(-1, UpOf(one.Pose).Y, 5));
        _host.Do("""{"op":"paint","flow":"other","points":[[2,5,1]],"upright":true,"seed":50}""");
        Assert.Equal(1, UpOf(Living("flows/other.flow")[^1].Pose).Y, 5);
    }

    [Fact]
    public void AStrokeAcrossTwoThingsBelongsToBoth()
    {
        Box("low", "[0,-1,0]", "[5,0,5]");
        Box("high", "[5,-1,0]", "[10,1,5]");
        _host.Do("""{"op":"paint","flow":"row","points":[[1,0,2],[4.9,0,2],[5.1,1,2],[9,1,2]]}""");
        var row = Assert.Single(Living("flows/row.flow"));
        Assert.Equal(StrokeKind.Line, row.From.Kind);
        Assert.Equal(new[] { Id("low"), Id("high") }.Order(), row.On.Order());
        Assert.Equal(new Vector3(1, 0, 2), row.Pose.Position);

        // Many things only grow on the one they are on.
        _host.Do("""{"op":"paint","flow":"post","points":[[1,0,2],[4.9,0,2],[5.1,1,2],[9,1,2]],"spacing":1}""");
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

        _host.Do($$"""{"op":"paint","flow":"field","points":[{{At(-2, -2)}},{{At(2, -2)}},{{At(2, 2)}},{{At(-2, 2)}}]}""");
        var field = Assert.Single(Living("flows/field.flow"));
        Assert.Equal(StrokeKind.Area, field.From.Kind);
        Assert.Equal(cos, UpOf(field.Pose).Y, 4);
        Assert.All(field.From.Points, point => Assert.Equal(0, point.Y, 3));
        _host.Do($$"""{"op":"paint","flow":"field","kind":"volume","height":4,"upright":true,"points":[{{At(-2, -2)}},{{At(2, -2)}},{{At(2, 2)}},{{At(-2, 2)}}]}""");
        var tall = Living("flows/field.flow")[1];
        Assert.Equal((StrokeKind.Volume, 4f), (tall.From.Kind, tall.From.Height));
        Assert.Equal(1, UpOf(tall.Pose).Y, 6);
        Assert.Equal([Id("slope")], tall.On);
    }

    [Fact]
    public void ItLooksThroughWhatTheSameFlowHasGrownAndCanBeToldOtherwise()
    {
        Box("floor", "[-5,-1,-5]", "[5,0,5]");
        _host.Do("""{"op":"grow","flow":"post","position":[0,0,0],"on":["floor"],"name":"old"}""");
        _host.Packet.GetSingleton<IPrefabs>().Update(Level, TimeSpan.MaxValue);
        _host.Do("""{"op":"paint","flow":"post","points":[[0,1,0]]}""");
        Assert.Empty(Living()[^1].On);
        _host.Do("""{"op":"paint","flow":"other","points":[[0,1,0]]}""");
        Assert.Equal([Id("old")], Assert.Single(Living("flows/other.flow")).On);
        _host.Do("""{"op":"paint","flow":"post","points":[[0,3,0]],"on":["old"]}""");
        Assert.Equal((1f, Id("old")), (Living()[^1].Pose.Position.Y, Assert.Single(Living()[^1].On)));
        _host.Do("""{"op":"paint","flow":"post","points":[[0,0,0]],"on":[]}""");
        Assert.Empty(Living()[^1].On);

        // What is hidden cannot be painted on.
        _host.Do("""{"op":"arrange","objects":["floor"],"hidden":true}""");
        _host.Do("""{"op":"paint","flow":"post","points":[[3,0,3]]}""");
        Assert.Empty(Living()[^1].On);
    }

    [Theory]
    [InlineData("flow_takes", """{"op":"paint","flow":"row","kind":"area","points":[[0,0,0],[1,0,0],[1,0,1]]}""")]
    [InlineData("flow_takes", """{"op":"paint","flow":"post","kind":"line","points":[[0,0,0],[1,0,0]]}""")]
    [InlineData("out_of_range", """{"op":"paint","flow":"row","points":[[0,0,0]]}""")]
    [InlineData("out_of_range", """{"op":"paint","flow":"post","points":[]}""")]
    [InlineData("out_of_range", """{"op":"paint","flow":"post","points":[[0,0,0],[1,0,0]],"spacing":0}""")]
    [InlineData("out_of_range", """{"op":"paint","flow":"field","kind":"volume","points":[[0,0,0],[1,0,0],[1,0,1]]}""")]
    [InlineData("too_many", """{"op":"paint","flow":"post","points":[[0,0,0],[1000,0,0]],"spacing":0.1}""")]
    [InlineData("too_small", """{"op":"paint","flow":"field","points":[[0,0,0],[1,0,0],[2,0,0]]}""")]
    [InlineData("too_small", """{"op":"paint","flow":"row","points":[[1,0,0],[1,0,0]]}""")]
    [InlineData("unknown_setting", """{"op":"paint","flow":"post","points":[[1,0,0]],"settings":{"nothing":1}}""")]
    public void WhatCannotBePaintedChangesNothing(string code, string json)
    {
        Assert.Equal(code, Fail(json));
    }

    [Fact]
    public void ThePlanIsWhatIsBuilt()
    {
        Box("floor", "[-10,-1,-10]", "[10,0,10]");
        var stroke = new Stroke(new Brush("flows/post.flow", StrokeKind.Point, 1, 3, 0.7f), [new Vector3(-8, 0, 0), new Vector3(8, 0, 3)]);
        var plan = _host.Packet.GetSingleton<IStrokes>().Plan(Level, stroke);
        _host.Do("""{"op":"paint","flow":"post","points":[[-8,0,0],[8,0,3]],"spacing":1,"width":3,"chance":0.7,"group":"stroke"}""");
        Assert.Equal(plan.Select(one => (one.Pose, one.Seed)).ToArray(), Living().Select(one => (one.Pose, one.Seed)).ToArray());
        Assert.Equal(plan.Length, Level.MembersOf(Assert.Single(Level.FindByName("stroke"))).Count);
    }

    [Fact]
    public void TheSamplesGrowFromTheirKindOfStroke()
    {
        foreach (var name in new[] { "fence", "stones", "ivy" })
        {
            _host.Write($"flows/{name}.flow", File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", $"{name}.flow")));
            Assert.Empty(_host.Runner.Check($"flows/{name}.flow"));
        }

        Box("slope", "[-10,-1,-10]", "[10,0,10]");
        _host.Do("""{"op":"rotate","objects":["slope"],"axis":"z","degrees":20,"pivot":[0,0,0]}""");
        var rise = Math.Tan(20 * Math.PI / 180);
        _host.Do($$"""{"op":"paint","flow":"fence","upright":true,"points":[{{On(-5, -5)}},{{On(5, -5)}},{{On(5, 3)}}]}""");
        var posts = Pieces("fence-1").Where(piece => piece.Name.Path.StartsWith("post", StringComparison.Ordinal)).ToList();
        Assert.Equal(10, posts.Count);
        Assert.Equal(9 * 2, Pieces("fence-1").Count - posts.Count);
        Assert.All(posts, post => Assert.Equal(post.Place.X * rise, post.Place.Y, 2));

        _host.Do($$"""{"op":"paint","flow":"stones","points":[{{On(-4, -4)}},{{On(4, -4)}},{{On(4, 4)}},{{On(-4, 4)}}]}""");
        Assert.InRange(Pieces("stones-1").Count, 60, 80);

        Box("wall", "[20,0,0]", "[30,3,1]");
        _host.Do("""{"op":"paint","flow":"ivy","points":[[25,0.3,1]]}""");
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
}
