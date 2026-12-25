//
// TogetherTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;
using Xunit;

namespace Fluint.Scripts.Tests;

/// <summary>Several scripts play on one level at once.</summary>
public sealed class TogetherTests : IDisposable
{
    private const string Lift = """
        {"variable":"by","type":"number","setting":true,"default":1}
        {"name":"beat","box":"every-block","then":"up"}
        {"name":"by","box":"get:by"}
        {"name":"higher","box":"go","from":{"from":"beat","up":"by"}}
        {"name":"up","box":"move-block","from":{"to":"higher"}}
        """;

    // Counts how often the block was still on the floor.
    private const string Look = """
        {"variable":"seen","type":"whole"}
        {"name":"beat","box":"beat","then":"there"}
        {"name":"on floor","box":"is-something-at","set":{"at":[0.5,0.5,0.5]}}
        {"name":"there","box":"if","from":{"is":"on floor"},"then":{"yes":"count"}}
        {"name":"count","box":"increase:seen"}
        """;

    private readonly ScriptHost _host = new();

    private LevelDocument Level => _host.Level;

    public void Dispose()
    {
        _host.Dispose();
    }

    private static string Paint(string material)
    {
        return $$$"""
            {"name":"beat","box":"every-block","then":"paint"}
            {"name":"paint","box":"set-material","set":{"material":"{{{material}}}"}}
            """;
    }

    private FlowStatus Start(string name, string text, int? cores = null, FlowLimits? limits = null)
    {
        return _host.Runner.Start(_host.Session, new FlowStart { Path = "scripts/test.script", Name = name, Speed = 0, Ticks = 0, Cores = cores, Limits = limits }, _host.Read(text));
    }

    private IReadOnlyList<FlowStatus> StepAll(int ticks = 1)
    {
        foreach (var status in _host.Player.All(Level, run => _host.Player.Step(run, ticks)))
        {
            _host.Player.Wait(new FlowTarget(Level, status.Name), TimeSpan.FromSeconds(60));
        }

        return _host.Player.GetAll(Level);
    }

    private void Stop(string name, bool keep = true)
    {
        var status = _host.Player.Stop(new FlowTarget(Level, name), keep);
        Assert.Equal(FlowState.Stopped, status.State);
    }

    private void Undo()
    {
        Assert.True(_host.Editor.Undo(_host.Session).Ok);
    }

    private float Height => Level.BoundsOf(Level.Objects().First(entity => Level.TryGetSolid(entity, out _)))!.Value.Min.Y;

    private void Block()
    {
        _host.Do("""{"op":"create_box","min":[0,0,0],"max":[1,1,1]}""");
    }

    [Fact]
    public void TheSameScriptTwice_WithOtherSettings()
    {
        Block();
        var start = new FlowStart { Path = "scripts/lift.script", Speed = 0, Ticks = 0 };
        Assert.Equal("lift", _host.Runner.Start(_host.Session, start, _host.Read(Lift)).Name);
        Assert.Equal("lift 2", _host.Runner.Start(_host.Session, start with { Settings = PropertyMap.Empty.With("by", "5") }, _host.Read(Lift)).Name);
        Assert.Equal(["lift", "lift 2"], _host.Player.GetAll(Level).Select(status => status.Name));

        // Without a name it is not clear which one is meant.
        var unclear = Assert.Throws<LevelEditException>(() => _host.Player.Pause(Level));
        Assert.Contains("\"lift\", \"lift 2\"", unclear.Message);
        Assert.Contains("\"lift 2\"", Assert.Throws<LevelEditException>(() => _host.Player.Pause(new FlowTarget(Level, "left"))).Hint);
        Assert.Throws<LevelEditException>(() => _host.Runner.Start(_host.Session, start with { Name = "lift 2" }, _host.Read(Lift)));

        // One of them alone.
        _host.Player.Step(new FlowTarget(Level, "lift 2"), 2);
        Assert.Equal(2, _host.Player.Wait(new FlowTarget(Level, "lift 2"), TimeSpan.FromSeconds(60)).Ticks);
        Assert.Equal(0, _host.Player.GetStatus(new FlowTarget(Level, "lift"))!.Ticks);
        Stop("lift 2");
        Assert.Equal(10, Height);

        // Now there is only one again.
        Assert.Equal("lift", _host.Player.Stop(Level).Name);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AllSeeHowItWasBeforeTheBeat(bool isLiftFirst)
    {
        Block();
        Start("a", isLiftFirst ? Lift : Look);
        Start("b", isLiftFirst ? Look : Lift);
        StepAll(4);
        var seen = _host.Player.GetStatus(new FlowTarget(Level, isLiftFirst ? "b" : "a"))!.Variables.Single().Value;

        // Once: in the first beat one lifts it, and the other sees nothing of that.
        Assert.Equal("1", seen);
    }

    [Fact]
    public void WhenTwoChangeTheSame_TheLaterCounts_AndEachIsItsOwnStep()
    {
        Block();
        var before = _host.State();
        Start("a", Paint("stone"));
        Start("b", Paint("brick"));
        StepAll();
        Stop("a");
        Assert.Contains("stone", _host.State());
        Stop("b");
        Assert.Contains("brick", _host.State());
        Assert.DoesNotContain("stone", _host.State());
        Undo();
        Assert.Contains("stone", _host.State());
        Undo();
        Assert.Equal(before, _host.State());
    }

    [Fact]
    public void TakingOneBack_LeavesWhatTheOtherDid()
    {
        Block();
        var before = _host.State();
        Start("stone", Paint("stone"));
        Start("brick", Paint("brick"));
        Start("lift", Lift);
        StepAll(3);
        Stop("brick", false);
        Stop("lift");
        Assert.Equal(3, Height);
        Assert.DoesNotContain("stone", _host.State()); // That one has not ended.
        Stop("stone");
        Assert.Contains("stone", _host.State()); // What was covered is there again.
        Assert.Equal(3, Height);
        Undo();
        Undo();
        Assert.Equal(before, _host.State());
    }

    [Fact]
    public void WhatOneMakes_OthersCanChange()
    {
        Start("make", """
            {"name":"go","box":"start","then":"make"}
            {"name":"make","box":"make-block","set":{"at":[0,1,0],"material":"wood"}}
            {"name":"beat","box":"beat"}
            """);
        Start("lift", Lift);
        var all = StepAll(3);
        Assert.Equal((1, 0), (all[0].Made, all[0].Changed));
        Assert.Equal((0, 1), (all[1].Made, all[1].Changed));

        // It is not in the level yet, so this goes there together with it.
        Stop("lift");
        Assert.Empty(Level.Objects());
        Stop("make");
        Assert.Equal(2.5, Height, 4);

        Start("make", """
            {"name":"go","box":"start","then":"make"}
            {"name":"make","box":"make-block","set":{"at":[9,1,0],"material":"wood"}}
            {"name":"beat","box":"beat"}
            """);
        Start("lift", Lift);
        StepAll(3);
        Stop("make", false);
        Stop("lift");
        Assert.Single(Level.Objects(), entity => Level.TryGetSolid(entity, out _));
        Assert.Equal(5.5, Height, 4);
    }

    [Fact]
    public void OneThatHasEndedStartsAgain_BesideTheOther()
    {
        Block();
        Start("paint", Paint("stone"));
        Start("lift", Lift);
        StepAll(2);
        Stop("lift");
        Assert.Equal(2, Height);
        _host.Player.Restart(new FlowTarget(Level, "lift"));
        Assert.Equal(0, Height);
        Assert.Equal(["paint", "lift"], _host.Player.GetAll(Level).Select(status => status.Name));
        StepAll();
        Stop("lift");
        Stop("paint");
        Assert.Equal(1, Height);
        Assert.Contains("stone", _host.State());

        // One that goes on keeps its place, which is what decides who counts.
        Start("a", Paint("wood"));
        Start("b", Paint("brick"));
        _host.Player.Restart(new FlowTarget(Level, "a"));
        Assert.Equal(["a", "b"], _host.Player.GetAll(Level).Where(status => !status.HasEnded).Select(status => status.Name));
        StepAll();
        _host.Player.All(Level, run => _host.Player.Stop(run));
        Assert.Contains("brick", _host.State());
    }

    [Fact]
    public void ABoxThatHangs_HoldsUpNobodyForLong()
    {
        Block();
        Start("hang", """
            {"name":"go","box":"start","then":"hang"}
            {"name":"hang","box":"test-hang"}
            """, limits: new FlowLimits { SecondsPerTick = 0.3 });
        Start("lift", Lift);
        var all = StepAll();
        Assert.Equal((FlowState.Failed, FlowState.Paused), (all[0].State, all[1].State));
        Assert.Contains("hang", all[0].Problem!.Box);
        StepAll(2);
        Stop("lift");
        Assert.Equal(3, Height);
    }

    [Fact]
    public void AMistakeInOne_IsNoneInTheOthers()
    {
        Block();
        Start("wrong", """
            {"variable":"n","type":"number"}
            {"name":"beat","box":"beat","then":"count"}
            {"name":"count","box":"increase:n","from":{"by":"bad"}}
            {"name":"bad","box":"test-fail"}
            """);
        Start("lift", Lift);
        var all = StepAll();
        Assert.Equal((FlowState.Failed, FlowState.Paused), (all[0].State, all[1].State));
        Stop("lift");
        Assert.Equal(1, Height);
    }

    [Fact]
    public void ThePersonGoesOnWorking_AndTheNextScriptSeesIt()
    {
        Block();
        Start("lift", Lift);
        StepAll();
        _host.Do("""{"op":"create_box","min":[5,0,0],"max":[6,1,1]}""");
        Start("look", """
            {"variable":"seen","type":"whole"}
            {"name":"beat","box":"every-block","then":"look"}
            {"name":"look","box":"increase:seen"}
            """);
        StepAll();
        Assert.Equal("2", _host.Player.GetStatus(new FlowTarget(Level, "look"))!.Variables.Single().Value);
    }

    [Fact]
    public void TheNumberOfCoresChangesNothing()
    {
        Assert.Equal(Run(1), Run(8));

        static string Run(int cores)
        {
            using var tests = new TogetherTests();
            for (var i = 0; i < 40; i++)
            {
                tests._host.Do($$"""{"op":"create_box","min":[{{i * 3}},0,0],"max":[{{i * 3 + 1}},1,1]}""");
            }

            tests.Start("life", ScriptHost.Sample("life"), cores);
            tests.Start("fire", ScriptHost.Sample("fire"), cores);
            tests.Start("lift", Lift, cores);
            var prints = tests.StepAll(12).Select(status => status.Fingerprint).ToList();
            Assert.All(prints, Assert.NotNull);
            tests._host.Player.All(tests.Level, run => tests._host.Player.Stop(run));
            return string.Join('\n', prints) + tests._host.State();
        }
    }
}
