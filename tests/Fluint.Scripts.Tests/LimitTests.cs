//
// LimitTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Flows;
using Fluint.Layer.Levels;
using Xunit;

namespace Fluint.Scripts.Tests;

/// <summary>What never ends, ends with a message that names the box, and leaves the level alone.</summary>
public class LimitTests
{
    private static FlowProblem Fail(string text, FlowLimits? limits = null)
    {
        using var host = new ScriptHost();
        host.Do("""{"op":"create_box","min":[0,0,0],"max":[1,1,1]}""");
        var before = host.State();
        host.Start(text, limits: limits);
        var status = host.Step();
        Assert.Equal(FlowState.Failed, status.State);
        Assert.Equal(before, host.State());
        return status.Problem!;
    }

    [Fact]
    public void ALoopWithoutEnd()
    {
        var problem = Fail("""
            {"name":"go","box":"start","then":"make"}
            {"name":"make","box":"make-block","set":{"at":[5,0,5]},"then":"on and on"}
            {"name":"on and on","box":"repeat-while","set":{"is":true}}
            """);
        Assert.Equal("on and on", problem.Box);
        Assert.Contains("10000000", problem.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFunctionThatCallsItselfWithoutEnd(bool acts)
    {
        var function = !acts
            ? """
              {"in":"F","name":"in","box":"function"}
              {"in":"F","name":"again","box":"call:F","from":{"n":"in"}}
              {"in":"F","name":"out","box":"return","from":{"r":"again"}}
              """
            : """
              {"in":"F","name":"in","box":"function","then":"again"}
              {"in":"F","name":"again","box":"call:F","from":{"n":"in"}}
              """;
        var problem = Fail(string.Join('\n',
            """{"variable":"x","type":"number"}""",
            """{"function":"F","takes":[{"name":"n","type":"number"}],"gives":[{"name":"r","type":"number"}]}""",
            acts ? """{"name":"go","box":"start","then":"f"}""" : """{"name":"go","box":"start","then":"s"}""",
            """{"name":"s","box":"set:x","from":{"to":"f"}}""",
            acts ? """{"name":"f","box":"call:F","set":{"n":1},"then":"s"}""" : """{"name":"f","box":"call:F","set":{"n":1}}""",
            function), new FlowLimits { SecondsPerTick = 10_000, Calls = 10_000 });
        Assert.Equal("F/again", problem.Box);
        Assert.Contains("inside each other", problem.Message);
    }

    [Fact]
    public void ABoxThatFails()
    {
        var problem = Fail("""
            {"variable":"x","type":"number"}
            {"name":"go","box":"start","then":"s"}
            {"name":"s","box":"set:x","from":{"to":"bad"}}
            {"name":"bad","box":"test-fail"}
            """);
        Assert.Equal(("bad", "InvalidOperationException: It is broken."), (problem.Box, problem.Message));
    }

    [Fact]
    public void ARunIsStoppedInTheMiddleOfALoop()
    {
        using var host = new ScriptHost();
        host.Start("""
            {"name":"go","box":"start","then":"long"}
            {"name":"long","box":"repeat-while","set":{"is":true},"then":{"each":"count"}}
            {"name":"count","box":"test-count"}
            """, limits: new FlowLimits { StepsPerRun = int.MaxValue, SecondsPerTick = 10_000 });
        var before = TestBoxes.Counted;
        host.Player.Play(host.Level);
        Patient.Until(() => TestBoxes.Counted > before);
        Assert.Equal(FlowState.Stopped, host.Player.Stop(host.Level).State);

        // The loop itself has ended too, and is not only left behind.
        var (last, still) = (TestBoxes.Counted, 0);
        Patient.Until(() =>
        {
            (still, last) = (TestBoxes.Counted == last ? still + 1 : 0, TestBoxes.Counted);
            return still == 20;
        }, what: "the loop ends");
    }

    [Fact]
    public void ABoxThatHangsIsNamed()
    {
        var problem = Fail("""
            {"name":"go","box":"start","then":"hang"}
            {"name":"hang","box":"test-hang"}
            """, new FlowLimits { SecondsPerTick = 1.5 });
        Assert.Equal("hang", problem.Box);
    }

    [Fact]
    public void ATangleOfLoopsDoesNotFillTheMemory()
    {
        var lines = Enumerable.Range(0, 40).Select(i => $"{{\"name\":\"l{i}\",\"box\":\"repeat\",\"then\":{{\"each\":\"l{i + 1}\",\"after\":\"l{i + 1}\"}}}}");
        using var host = new ScriptHost();
        Assert.Contains("too much code", host.Problems(string.Join('\n', ["{\"name\":\"go\",\"box\":\"start\",\"then\":\"l0\"}", .. lines, "{\"name\":\"l40\",\"box\":\"repeat\"}"])));
    }

    [Fact]
    public void AScriptThatOnlyGrowsDoesNotRunOnALevel()
    {
        using var host = new ScriptHost();
        Assert.Equal("script_grows", Assert.Throws<LevelEditException>(() => host.Start(ScriptHost.Sample("tree"))).Code);
    }
}
