//
// RunTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Playing;
using Xunit;

namespace Fluint.Scripts.Tests;

/// <summary>What a script does to a level, and how it is changed while it plays.</summary>
public class RunTests
{
    private const string Counting = """
        {"variable":"by","type":"whole","default":1,"setting":true}
        {"variable":"n","type":"whole"}
        {"name":"by","box":"get:by"}
        {"name":"beat","box":"beat","then":"count"}
        {"name":"count","box":"increase:n","from":{"by":"by"}}
        """;

    [Fact]
    public void ABlockForEveryRound_AsOneUndoStep()
    {
        using var host = new ScriptHost();
        host.Start("""
            {"name":"go","box":"start","then":"five"}
            {"name":"five","box":"repeat","set":{"times":5},"then":{"each":"post"}}
            {"name":"far","box":"times","from":{"a":"five.number"},"set":{"b":2}}
            {"name":"at","box":"place","from":{"east":"far"}}
            {"name":"post","box":"make-block","from":{"at":"at"},"set":{"long":3,"thick":0.5,"material":"wood"}}
            """);
        host.Step();
        var status = host.Step();
        Assert.Equal((RunState.Finished, 5), (status.State, status.Made));
        Assert.Equal(5, Wooden(host));
        Assert.True(host.Editor.Undo(host.Session).Ok);
        Assert.Empty(host.Level.Objects());
        Assert.True(host.Editor.Redo(host.Session).Ok);
        Assert.Equal(5, Wooden(host));

        static int Wooden(ScriptHost host)
        {
            return host.State().Split('\n').Count(line => line.Contains("wood", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void EveryBlockIsChanged_AndTheLaterOfTwoChangesCounts()
    {
        using var host = new ScriptHost();
        for (var i = 0; i < 700; i++)
        {
            host.Do($$"""{"op":"create_box","min":[{{i * 2}},0,0],"max":[{{i * 2 + 1}},1,1]}""");
        }

        host.Start("""
            {"variable":"n","type":"whole"}
            {"name":"all","box":"every-block-at-start","then":"a"}
            {"name":"a","box":"set-material","set":{"material":"stone"},"then":"b"}
            {"name":"b","box":"set-material","set":{"material":"brick"},"then":"up"}
            {"name":"higher","box":"go","from":{"from":"all"},"set":{"up":2}}
            {"name":"up","box":"move-block","from":{"to":"higher"},"then":"count"}
            {"name":"count","box":"increase:n"}
            """);
        var status = host.Step();
        Assert.Null(status.Problem);
        Assert.Equal((700, "700"), (status.Changed, host.Value("n")));
        host.Player.Stop(host.Level);
        Assert.DoesNotContain("stone", host.State());
        Assert.All(host.Level.Objects(), block => Assert.Equal(2, host.Level.BoundsOf(block)!.Value.Min.Y, 4));
        Assert.True(host.Editor.Undo(host.Session).Ok);
        Assert.DoesNotContain("brick", host.State());
    }

    [Fact]
    public void WhatIsShownGoesAwayWhenItIsNoLongerShown()
    {
        using var host = new ScriptHost();
        const string script = """
            {"variable":"n","type":"whole"}
            {"name":"beat","box":"beat","then":"count"}
            {"name":"count","box":"increase:n","then":"early"}
            {"name":"n","box":"get:n"}
            {"name":"is early","box":"at-most","from":{"a":"n"},"set":{"b":2}}
            {"name":"early","box":"if","from":{"is":"is early"},"then":{"yes":"show"}}
            {"name":"show","box":"show-block","set":{"at":[0,1,0]}}
            """;
        host.Start(script);
        Assert.Equal(1, host.Step().Made);
        Assert.Equal(1, host.Step().Made);
        Assert.Equal(0, host.Step().Made);

        // Also when the event that showed it is gone.
        host.Runner.Change(host.Level, host.Read(script.Replace("\"b\":2", "\"b\":9")));
        Assert.Equal(1, host.Step().Made);
        host.Runner.Change(host.Level, host.Read(script.Replace("\"name\":\"beat\"", "\"name\":\"tick\"").Replace("\"b\":2", "\"b\":0")));
        Assert.Equal(0, host.Step().Made);
    }

    [Fact]
    public void AScriptIsChangedWhileItPlays_AndKeepsWhatItKnows()
    {
        using var host = new ScriptHost();
        host.Start(Counting);
        host.Step(3);
        Assert.Equal("3", host.Value("n"));

        // The default of a setting that no box sets follows the file.
        Assert.Empty(host.Runner.Change(host.Level, host.Read(Counting.Replace("\"default\":1", "\"default\":10"))).Rejected);
        host.Step(2);
        Assert.Equal("23", host.Value("n"));

        var rejected = host.Runner.Change(host.Level, host.Read(Counting.Replace("increase:n", "increase:m")));
        Assert.Contains("no variable \"m\"", Assert.Single(rejected.Rejected).Message);
        var status = host.Step();
        Assert.Equal(("33", 6.0), (host.Value("n"), status.Time));

        // A new variable, and an event that is new starts like all others did.
        host.Runner.Change(host.Level, host.Read(Counting + "\n" + """
            {"variable":"late","type":"whole"}
            {"name":"new","box":"start","then":"l"}
            {"name":"l","box":"increase:late"}
            """));
        host.Step(4);
        Assert.Equal("1", host.Value("late"));
    }

    [Fact]
    public void RestartBeginsAgain_AndScriptsAndFlowsKeepOutOfEachOther()
    {
        using var host = new ScriptHost();
        host.Start(Counting, settings: """{"by":4}""");
        var first = host.Step(3);
        Assert.Equal("12", host.Value("n"));
        host.Player.Restart(host.Level);
        host.Player.Pause(host.Level);
        host.Player.Stop(host.Level);
        host.Start(Counting, settings: """{"by":4}""");
        Assert.Equal(first.Fingerprint, host.Step(3).Fingerprint);

        var flows = host.Packet.GetSingleton<IFlowRunner>();
        Assert.Contains("script-change", Assert.Throws<LevelEditException>(() => flows.Change(host.Level)).Hint);
        host.Player.Stop(host.Level);
        flows.Start(host.Session, new RunStart { Path = "flows/a.flow", Ticks = 0, Flow = host.Packet.GetSingleton<IFlowFormat>().Read("flows/a.flow", System.Text.Encoding.UTF8.GetBytes("""
            {"fluint_flow":1}
            {"name":"clock","box":"clock"}
            """)) });
        Assert.Contains("flow-change", Assert.Throws<LevelEditException>(() => host.Runner.Change(host.Level)).Hint);
    }

    [Fact]
    public void TimeAndBeats()
    {
        using var host = new ScriptHost();
        host.Start("""
            {"fluint_script":1,"beat":0.1}
            {"variable":"fast","type":"whole"}
            {"variable":"slow","type":"whole"}
            {"name":"a","box":"beat","then":"f"}
            {"name":"f","box":"increase:fast"}
            {"name":"b","box":"beat","set":{"every":0.3},"then":"s"}
            {"name":"s","box":"increase:slow"}
            """);
        var status = host.Step(10);
        Assert.Equal((1.0, "10", "3"), (status.Time, host.Value("fast"), host.Value("slow")));
    }
}
