//
// TraceTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;
using Xunit;

namespace Fluint.Scripts.Tests;

/// <summary>Looking at a run: which way it goes for one cell or one object, and what its boxes give.</summary>
public sealed class TraceTests : IDisposable
{
    private readonly ScriptHost _host = new();

    public void Dispose()
    {
        _host.Dispose();
    }

    private ScriptTrace? Look(ScriptWatch watch)
    {
        return _host.Runner.Watch(_host.Level, watch);
    }

    private ScriptTrace Seen(ScriptWatch watch, int ticks = 1)
    {
        Look(watch);
        _host.Step(ticks);
        return Assert.IsType<ScriptTrace>(Look(watch));
    }

    [Theory]
    [InlineData("fire")]
    [InlineData("life")]
    public void WhoeverLooksChangesNothing(string sample)
    {
        var watch = new ScriptWatch(null, new Vector3(3.5f, 0.5f, 3.5f));
        var prints = new List<string?>();
        foreach (var looks in new[] { false, true })
        {
            using var host = new ScriptHost();
            host.Start(ScriptHost.Sample(sample), 7);
            for (var i = 0; i < 25; i++)
            {
                if (looks)
                {
                    host.Runner.Watch(host.Level, watch);
                }

                host.Step();
            }

            Assert.Equal(looks, host.Runner.Watch(host.Level, watch) != null);
            prints.Add(host.Player.GetStatus(host.Level)!.Fingerprint);
        }

        Assert.Equal(prints[0], prints[1]);
        Assert.NotNull(prints[0]);
    }

    [Fact]
    public void ItSaysTheWayAndTheValuesOfOneCell()
    {
        _host.Start("""
                    {"fluint_script":1,"grid":{"size":[4,1,1],"cell":1,"at":[0,0,0]}}
                    {"variable":"Heat","type":"whole","per":"cell"}
                    {"name":"each","box":"every-cell","then":"big"}
                    {"name":"big","box":"if","from":{"is":"more"},"then":{"yes":"rise","no":"fall"}}
                    {"name":"more","box":"at-least","from":{"a":"now"},"set":{"b":2}}
                    {"name":"now","box":"get:Heat"}
                    {"name":"rise","box":"set:Heat","set":{"to":0}}
                    {"name":"fall","box":"increase:Heat","set":{"by":1}}
                    """);
        var watch = new ScriptWatch(null, new Vector3(2.5f, -0.2f, 0.5f)); // On the floor below the cells.
        Assert.Null(Look(watch));
        var trace = Seen(watch, 1);
        Assert.Equal([("big", "no"), ("each", "")], trace.Ways.Order());
        Assert.Equal(("0", "false"), (trace.Values[("now", "value")], trace.Values[("more", "result")]));
        trace = Seen(watch, 2);
        Assert.Equal(("2", "true"), (trace.Values[("now", "value")], trace.Values[("more", "result")]));
        Assert.Contains(("big", "yes"), trace.Ways);
        Assert.DoesNotContain(("big", "no"), trace.Ways);

        // Another place knows nothing yet, and one outside of the grid never does.
        Assert.Null(Look(new ScriptWatch(null, new Vector3(0.5f, 0.5f, 0.5f))));
        Assert.Empty(Seen(new ScriptWatch(null, new Vector3(9, 0.5f, 0.5f))).Ways);
    }

    [Fact]
    public void ItSaysWhatHappensForOneObject_AlsoInsideOfAFunction()
    {
        _host.Do("""{"op":"create_box","name":"left","min":[0,0,0],"max":[1,1,1]}""");
        _host.Do("""{"op":"create_box","name":"right","min":[5,0,0],"max":[6,1,1]}""");
        _host.Start("""
                    {"fluint_script":1}
                    {"variable":"sum","type":"number"}
                    {"function":"Twice","takes":[{"name":"n","type":"number"}],"gives":[{"name":"value","type":"number"}]}
                    {"name":"each","box":"every-block","then":"add"}
                    {"name":"add","box":"increase:sum","from":{"by":"twice"}}
                    {"name":"where","box":"parts-of-place","from":{"place":"each"}}
                    {"name":"twice","box":"call:Twice","from":{"n":"where.east"}}
                    {"in":"Twice","name":"in","box":"function"}
                    {"in":"Twice","name":"double","box":"times","from":{"a":"in"},"set":{"b":2}}
                    {"in":"Twice","name":"out","box":"return","from":{"value":"double"}}
                    """);
        var trace = Seen(new ScriptWatch(new LevelBounds(new Vector3(5, 0, 0), new Vector3(6, 1, 1))));
        Assert.Equal(("right", "11", "11"), (trace.Values[("each", "block")], trace.Values[("twice", "value")], trace.Values[("Twice/double", "result")]));
        trace = Seen(new ScriptWatch(new LevelBounds(new Vector3(0, 0, 0), new Vector3(1, 1, 1))));
        Assert.Equal("left", trace.Values[("each", "block")]);
    }

    [Fact]
    public void WhatHappensOnceIsToldWithoutPicking_AndNewRulesAreTold()
    {
        const string text = """
                            {"fluint_script":1}
                            {"variable":"n","type":"whole"}
                            {"name":"tick","box":"beat","then":"again"}
                            {"name":"again","box":"repeat","set":{"times":3},"then":{"each":"add"}}
                            {"name":"add","box":"increase:n","from":{"by":"again.number"}}
                            """;
        _host.Start(text);
        var trace = Seen(new ScriptWatch());
        Assert.Equal("3", trace.Values[("again", "number")]);
        Assert.Contains(("again", "each"), trace.Ways);
        _host.Runner.Change(_host.Level, _host.Read(text.Replace("\"times\":3", "\"times\":5")));
        trace = Seen(new ScriptWatch());
        Assert.Equal("5", trace.Values[("again", "number")]);
    }
}
