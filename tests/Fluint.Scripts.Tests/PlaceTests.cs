//
// PlaceTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Xunit;

namespace Fluint.Scripts.Tests;

/// <summary>The boxes that find places along lines, in areas and on surfaces, and what a round of a loop is called.</summary>
public sealed class PlaceTests : IDisposable
{
    private readonly ScriptHost _host = new();

    public void Dispose()
    {
        _host.Dispose();
    }

    private GrowthResult Grow(string script, GrownFrom from, ISurface? on = null)
    {
        Assert.Equal("", _host.Problems(script));
        return _host.Packet.GetSingleton<IGrowthCalculator>().Grow(new GrowthStart("scripts/test.script", 1, PropertyMap.Empty, from) { Script = _host.Read(script), On = on }, null, CancellationToken.None);
    }

    [Theory]
    [InlineData(false, 7)]
    [InlineData(true, 10)]
    public void EveryCornerGetsAPlace_WhenThatIsWanted(bool isClosed, int count)
    {
        // 7 m to the east and 5 m to the south, and back.
        var found = ScriptHost.Run("""
            {"variable":"places","type":"list of place"}
            {"name":"go","box":"start","then":"keep"}
            {"name":"line","box":"points-along","set":{"points":[[0,0,0],[7,0,0],[7,0,5]],"every":2,"corners":true,"closed":CLOSED}}
            {"name":"keep","box":"set:places","from":{"to":"line"}}
            """.Replace("CLOSED", isClosed ? "true" : "false"))["places"];
        var places = System.Text.Json.JsonSerializer.Deserialize<double[][]>(found)!;
        Assert.Equal(count, places.Length);
        foreach (var corner in new[] { (0.0, 0.0), (7.0, 0.0), (7.0, 5.0) })
        {
            Assert.Single(places, place => (place[0], place[2]) == corner);
        }

        Assert.Equal(1.75, places[1][0]);
    }

    [Fact]
    public void ALineDrawnByHandHasNoPlaceAtEveryPoint_AndTheyClimbWithIt()
    {
        var points = Enumerable.Range(0, 101).Select(i => new Vector3(i * 0.1f, i * 0.05f, MathF.Sin(i * 0.1f) * 0.3f)).ToArray();
        var posts = Grow("""
            {"name":"line","box":"grow-from-line","then":"posts"}
            {"name":"along","box":"points-along","from":{"points":"line.points"},"set":{"every":2,"corners":true}}
            {"name":"posts","box":"for-each","from":{"list":"along"},"then":{"each":"post"}}
            {"name":"post","box":"make-block","from":{"at":"posts.item"},"set":{"thick":0.1}}
            """, new GrownFrom([.. points], 0, true)).Pieces.Select(piece => piece.Pose.Position).ToList();
        Assert.InRange(posts.Count, 6, 7);
        Assert.All(posts.Zip(posts.Skip(1)), pair => Assert.InRange(pair.Second.Y - pair.First.Y, 0.5, 1.2));
    }

    [Fact]
    public void WhatLiesInAnAreaStays_WhenItsOutlineChanges()
    {
        const string stones = """
            {"name":"area","box":"grow-from-area","then":"each"}
            {"name":"scattered","box":"points-in-area","from":{"points":"area.points"}}
            {"name":"each","box":"for-each","from":{"list":"scattered","called":"square"},"then":{"each":"stone"}}
            {"name":"square","box":"square-name","from":{"place":"each.item"}}
            {"name":"how high","box":"random","set":{"from":1,"to":2}}
            {"name":"stone","box":"make-block","from":{"at":"each.item","long":"how high"}}
            """;
        var small = Grow(stones, new GrownFrom([new Vector3(-3, 0, -3), new Vector3(3, 0, -3), new Vector3(3, 0, 3), new Vector3(-3, 0, 3)], 0)).Pieces.ToList();
        var large = Grow(stones, new GrownFrom([new Vector3(-9, 0, -3), new Vector3(3, 0, -3), new Vector3(3, 0, 3), new Vector3(-9, 0, 3)], 0)).Pieces.ToList();
        Assert.Equal(36, small.Count);
        Assert.Equal(72, large.Count);
        Assert.Contains(small, piece => piece.Name.Path == "stone -3,2");
        Assert.Empty(small.Except(large));
        Assert.Equal(36, small.Select(piece => piece.Size.Y).Distinct().Count());
    }

    [Fact]
    public void ARoundWithoutANameHasItsNumber_AndTheListCannotDependOnTheRound()
    {
        const string two = """
            {"name":"grow","box":"grow-from-point","then":"each"}
            {"name":"each","box":"for-each","set":{"list":["","b"]},"from":{"called":"each.item"},"then":{"each":"block"}}
            {"name":"block","box":"make-block","from":{"at":"grow.place"}}
            """;
        Assert.Equal(["block 1", "block b"], Grow(two, GrownFrom.Point).Pieces.Select(piece => piece.Name.Path));
        Assert.Contains("goes around in a circle", _host.Problems("""
            {"name":"grow","box":"start","then":"each"}
            {"name":"longer","box":"add-item","from":{"list":"each.item"},"set":{"item":1}}
            {"name":"each","box":"for-each","from":{"list":"longer"}}
            """));
    }

    [Fact]
    public void SomethingCreepsAlongTheGround_AndPastAnEdgeNothingIsFound()
    {
        const string creeps = """
            {"variable":"far","type":"number","default":0,"setting":true}
            {"name":"grow","box":"grow-from-point","then":"is there"}
            {"name":"far away","box":"place","from":{"east":"get far"}}
            {"name":"get far","box":"get:far"}
            {"name":"on","box":"on-surface","from":{"at":"far away"},"set":{"lie":true,"upright":true,"lift":0.5}}
            {"name":"is there","box":"if","from":{"is":"on.found"},"then":{"yes":"block"}}
            {"name":"block","box":"make-block","from":{"at":"on"}}
            """;
        var piece = Assert.Single(Grow(creeps, GrownFrom.Point, new Table()).Pieces);
        Assert.Equal(new Vector3(0, 2.5f, 0), piece.Pose.Position);
        Assert.Equal(new Vector3(0, 2.5f, -1), piece.Pose.ToWorld(Pose.At(new Vector3(0, 1, 0))).Position); // It lies to the north.
        Assert.Empty(Grow(creeps.Replace("\"default\":0", "\"default\":9"), GrownFrom.Point, new Table()).Pieces);
    }

    [Fact]
    public void APlaceLooksAtAnother_AndAnUprightBoxGoesAroundThem()
    {
        var found = ScriptHost.Run("""
            {"variable":"ahead","type":"place"}
            {"variable":"middle","type":"place"}
            {"variable":"size","type":"list of number"}
            {"name":"go","box":"start","then":"a"}
            {"name":"look","box":"look-at","set":{"from":[1,0,0],"to":[4,4,0]}}
            {"name":"five ahead","box":"go","from":{"from":"look"},"set":{"ahead":5}}
            {"name":"a","box":"set:ahead","from":{"to":"without turn"},"then":"b"}
            {"name":"parts","box":"parts-of-place","from":{"place":"five ahead"}}
            {"name":"without turn","box":"place","from":{"east":"parts.east","up":"parts.up","south":"parts.south"}}
            {"name":"around","box":"box-around","set":{"places":[[1,2,3],[5,1,-3]]}}
            {"name":"b","box":"set:middle","from":{"to":"around.place"},"then":"c"}
            {"name":"one","box":"add-item","from":{"item":"around.wide"},"set":{"list":[]}}
            {"name":"two","box":"add-item","from":{"list":"one","item":"around.high"}}
            {"name":"three","box":"add-item","from":{"list":"two","item":"around.deep"}}
            {"name":"c","box":"set:size","from":{"to":"three"}}
            """);
        Assert.Equal("[4,4,0]", found["ahead"]);
        Assert.Equal("[3,1,0]", found["middle"]);
        Assert.Equal("[4,1,6]", found["size"]);
    }

    [Fact]
    public void AMessageCarriesAnObjectAndAPlace_AlsoOneThatIsMadeInTheSameMoment()
    {
        _host.Start("""
            {"variable":"class","type":"text"}
            {"variable":"height","type":"number"}
            {"name":"go","box":"start","then":"make"}
            {"name":"make","box":"make-block","set":{"at":[0,0,0],"class":"ant"},"then":"tell"}
            {"name":"tell","box":"tell","from":{"about":"make.block"},"set":{"message":"step","itself":true,"after":1,"place":[0,7,0]}}
            {"name":"told","box":"told","then":"keep"}
            {"name":"what","box":"about-block","from":{"block":"told.about"}}
            {"name":"keep","box":"set:class","from":{"to":"what.class"},"then":"keep place"}
            {"name":"where","box":"parts-of-place","from":{"place":"told.place"}}
            {"name":"keep place","box":"set:height","from":{"to":"where.up"}}
            """);
        _host.Step(2);
        Assert.Equal("\"ant\"", _host.Value("class"));
        Assert.Equal("7", _host.Value("height"));
    }

    [Fact]
    public void BlocksBesideAnotherOneAreFoundFromItsSides()
    {
        _host.Do("""{"op":"create_box","name":"long","min":[-10,0,-0.5],"max":[10,1,0.5]}""");
        _host.Do("""{"op":"create_box","name":"near","min":[10.5,0,0],"max":[11,1,1],"material":"red"}""");
        _host.Do("""{"op":"create_box","name":"far","min":[15,0,0],"max":[16,1,1]}""");
        _host.Start("""
            {"variable":"all","type":"whole"}
            {"variable":"red","type":"whole"}
            {"name":"go","box":"start","then":"a"}
            {"name":"long","box":"find-block","set":{"name":"long"}}
            {"name":"beside","box":"blocks-beside","from":{"block":"long"},"set":{"within":1}}
            {"name":"reds","box":"blocks-beside","from":{"block":"long"},"set":{"within":9,"material":"red"}}
            {"name":"count","box":"count-items","from":{"list":"beside"}}
            {"name":"count reds","box":"count-items","from":{"list":"reds"}}
            {"name":"a","box":"set:all","from":{"to":"count"},"then":"b"}
            {"name":"b","box":"set:red","from":{"to":"count reds"}}
            """);
        _host.Step();
        Assert.Equal("1", _host.Value("all"));
        Assert.Equal("1", _host.Value("red"));
    }

    /// <summary>A table of 10 by 10 metres, two metres high.</summary>
    private sealed class Table : ISurface
    {
        public SurfacePoint? Find(Vector3 point, Vector3 along = default)
        {
            return MathF.Abs(point.X) > 5 || MathF.Abs(point.Z) > 5 ? null : new SurfacePoint(point with { Y = 2 }, new Vector3(0, 1, 0));
        }
    }
}
