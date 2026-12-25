//
// HandViewTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Rendering;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;
using Fluint.Layer.UI;
using Fluint.Layer.VirtualFileSystem;
using Fluint.Machines.Editor;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Editor.Map.Tests;

/// <summary>A clock that only goes when a test says so.</summary>
internal sealed class HandClock : TimeProvider
{
    private long _now;

    public override long TimestampFrequency => 1_000_000;

    public override long GetTimestamp()
    {
        return _now;
    }

    public void Go(double seconds)
    {
        _now += (long)Math.Round(seconds * TimestampFrequency);
    }
}

/// <summary>Somebody takes what runs with the mouse, and throws it.</summary>
public sealed class HandViewTests : IDisposable
{
    private const LevelView Front = LevelView.Front, Space = LevelView.Perspective;

    private readonly ITestOutputHelper _output;
    private readonly HandClock _clock = new();
    private readonly MapDriver _map;
    private readonly IMachines _machines;
    private readonly ILevelRunner _runner;

    // A wheel of 1 m that turns before a slab, and a crate on the ground beside it.
    public HandViewTests(ITestOutputHelper output)
    {
        _output = output;
        var host = new Levels.Tests.TestHost(workspace: new LevelWorkspace(Directory.CreateTempSubdirectory("fluint-map-").FullName));
        var packet = host.Packet;
        (_machines, _runner) = (packet.GetSingleton<IMachines>(), packet.GetSingleton<ILevelRunner>());
        _map = new MapDriver(host, [new SelectTool(), new BlockTool(), new JointTool(_machines, packet.GetSingleton<IRoundEdges>())]);
        IReadOnlyList<IMapOverlay> overlays = [new MachineOverlay(_runner, packet.GetSingleton<ILevelHand>(), scripts: packet.GetSingleton<ILevelScripts>(), clock: _clock)];
        _map.Map.Overlays = () => overlays;
        IReadOnlyList<ViewLookEntry> looks = ViewLooks.Among([.. packet.GetInstances(), new MaterialsLook()]);
        _map.Map.Looks = new LookChoice(_map.Map, () => looks);
        _map.Session.Grid = new LevelGrid(0.25f, false);
        _map.Box("slab", new(-4, -3, -1), new(4, 3, 0));
        _map.Box("floor", new(-20, -3.5f, -5), new(20, -3, 5));
        _map.Do("""
            [{"op": "create_cylinder", "name": "wheel", "min": [-1, -1, 0], "max": [1, 1, 0.5], "axis": "z", "sides": 32},
             {"op": "create_joint", "kind": "hinge", "name": "turn", "part": "wheel", "on": "slab", "at": [0, 0, 0], "axis": [0, 0, 1], "speed": 6},
             {"op": "create_box", "name": "crate", "min": [2, -3, 0.5], "max": [2.5, -2.5, 1]}, {"op": "set_loose", "objects": ["crate"]}]
            """);
        _map.Session.Selection = LevelSelection.Empty;
        _map.Frame();
    }

    private LevelDocument Level => _map.Document;

    private LevelMotion Motion => Level.Motion;

    public void Dispose()
    {
        _map.Dispose();
    }

    private double Turns => _machines.Read(Level, Level.IdOf(Level.FindByName("turn").Single())).Speed!.Value;

    private MovingPart Crate => Motion.PartOf(Level.FindByName("crate").Single())!;

    // At least so many steps, whatever the clock on the wall says.
    private void Run(int steps)
    {
        _runner.RunTo(Level, (Motion.Step + steps) * LevelMotion.TimeStep);
        _runner.Play(Level);
    }

    private void Press(string view, Vector2 at)
    {
        _map.Input.MouseLocation = at;
        _map.Frame();
        _map.Input.Press(MouseButton.Left);
        _map.Frame();
    }

    private void Release()
    {
        _map.Input.Release(MouseButton.Left);
        _map.Frame();
    }

    // Goes with a speed in the plane of the view, 60 times a second.
    private void Flick(LevelView view, Vector3 from, Vector3 speed, int pictures = 6)
    {
        Press(_map.Of(view), _map.On(view, from));
        for (var i = 1; i <= pictures; i++)
        {
            _clock.Go(1 / 60.0);
            _map.Input.MouseLocation = _map.On(view, from + speed * (i / 60f));
            _map.Frame();
            Assert.Equal(MotionState.Playing, Motion.State);
            Run(2);
        }
    }

    private OthersTests.Paper Drawn(LevelView view)
    {
        var paper = new OthersTests.Paper(_map.Map.ViewOf(_map.Of(view))!);
        _map.Map.Draw(paper);
        return paper;
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(10)]
    public void ACrateIsThrownWithTheSpeedOfTheMouse(float speed)
    {
        Run(1);
        var (revision, steps) = (Level.Revision, _map.Session.History.Undo.Count);
        Flick(Front, new(2.25f, -2.75f, 1), new Vector3(0, speed, 0));
        Release();
        Run(1);
        _output.WriteLine($"mouse {speed} m/s: leaves with {Crate.Speed.Length:0.00} m/s");
        Assert.InRange(Crate.Speed.Y, speed * 0.93 - 0.5, speed * 1.03);
        Assert.Equal((revision, steps, MotionState.Playing), (Level.Revision, _map.Session.History.Undo.Count, Motion.State));
        Assert.Empty(_map.Selected());
    }

    [Theory]
    [InlineData("select", "", Front)]
    [InlineData("joint", "", Front)]
    [InlineData("select", ViewLooks.Materials, Front)]
    [InlineData("select", "blueprint", Front)]
    [InlineData("select", "", Space)]
    [InlineData("select", ViewLooks.Materials, Space)]
    public void AWheelIsFlung_WithBothToolsAndInEveryLook(string tool, string look, LevelView view)
    {
        _map.Map.State.Tool = tool;
        if (look.Length > 0)
        {
            _map.Map.Looks!.Choose(_map.Of(view), look);
        }

        _map.Frame();
        Run(1);
        var (revision, steps) = (Level.Revision, _map.Session.History.Undo.Count);
        Flick(view, new(0, 0.7f, 0.5f), new Vector3(-3, 0, 0));
        Assert.Single(Drawn(view).InLevel, line => (line.To - Motion.Hand!.Target.ToVector3()).Length() < 1e-4f);
        Release();
        Run(1);
        _output.WriteLine($"{tool} {look} {view}: {Turns:0.0} turns per minute");
        Assert.InRange(Turns, 25, 50); // 3 m/s at 0.7 m are 41, and it is turned a little by then.
        Assert.Equal((revision, steps, MotionState.Playing), (Level.Revision, _map.Session.History.Undo.Count, Motion.State));
        Assert.Null(Motion.Message);
        Assert.Empty(_map.Selected());
    }

    [Fact]
    public void AMouseThatRestedThrowsNothing()
    {
        Run(1);
        Flick(Front, new(2.25f, -2.75f, 1), new Vector3(0, 5, 0), 12);
        for (var i = 0; i < 30; i++)
        {
            _clock.Go(1 / 60.0);
            _map.Frame();
            Run(2);
        }

        Release();
        Run(1);
        Assert.InRange(Crate.Speed.Length, 0, 0.6);
    }

    [Fact]
    public void TimeGoesOnByItself_AllAlong()
    {
        _runner.Play(Level);
        Press(_map.Of(Front), _map.On(Front, new(0, 0.7f, 0.5f)));
        var before = Motion.Time;
        var way = 0;
        Patient.Until(() => Motion.Time > before + 0.2, () =>
        {
            _map.Input.MouseLocation = _map.On(Front, new Vector3(way++ % 2 * 0.3f, 0.9f, 0.5f));
            _map.Frame();
            Assert.Equal(MotionState.Playing, Motion.State);
        });
        Release();
        Patient.Until(() => Motion.Time > before + 0.3, () => _map.Frame());
        Assert.Equal((MotionState.Playing, null), (Motion.State, Motion.Hand));
    }

    [Fact]
    public void AClickStillSelects_AndAnotherToolKeepsItsClick()
    {
        Run(1);
        _map.Click(Front, new(0.5f, 0.3f, 0.5f));
        Assert.Equal(["wheel"], _map.Selected());
        _map.Session.Selection = LevelSelection.Empty;
        _map.Map.State.Tool = "joint";
        _map.Click(Front, new(0.5f, 0.3f, 0.5f));
        Assert.Equal(MotionState.Playing, Motion.State);
        Assert.Empty(_map.Selected());
        Assert.Contains("throw", _map.Map.Hint);
    }

    [Fact]
    public void WhatAScriptHasMadeIsThrownToo()
    {
        _map.Host.Packet.GetSingleton<IVirtualFileSystem>().Write("scripts/post.script", """
            {"fluint_script":1,"beat":1}
            {"name":"start","box":"start","then":"make"}
            {"name":"make","box":"make-block","set":{"at":[-6,-3,2],"long":0.5,"thick":0.5},"then":"loose"}
            {"name":"loose","box":"set-loose","from":{"block":"make.block"}}
            """u8.ToArray());
        _map.Do("""{"op": "add_script", "objects": ["slab"], "script": "post"}""");
        _map.Session.Selection = LevelSelection.Empty;
        Run(3);
        var thing = Assert.Single(Motion.Things);
        _map.Session.Cameras[_map.Of(Front)] = _map.Session.Cameras[_map.Of(Front)] with { Target = new Vector3(-6, -2, 0), Position = new Vector3(-6, -2, 0) };
        _map.Frame();
        Flick(Front, thing.Pose.Position + new Vector3(0, 0.1f, 0), new Vector3(0, 5, 0));
        Release();
        Run(1);
        _output.WriteLine($"leaves with {Assert.Single(Motion.Things).Speed}");
        Assert.InRange(Assert.Single(Motion.Things).Speed.Y, 4.2f, 5.2f);
        Assert.Equal(MotionState.Playing, Motion.State);
    }

    [Fact]
    public void OneCopyOfARepeatIsThrown()
    {
        _map.Do("""[{"op": "repeat", "objects": ["crate"], "count": 3, "step": [0.75, 0, 0], "name": "row"}]""");
        _map.Session.Selection = LevelSelection.Empty;
        Run(1);
        var copy = Motion.PartOfCopy(Level.FindByName("row").Single(), 1)!;
        Flick(Front, new(3.75f, -2.75f, 1), new Vector3(0, 5, 0));
        Release();
        Run(1);
        Assert.InRange(copy.Speed.Y, 4.2, 5.2);
        Assert.InRange(Crate.Speed.Length, 0, 0.1);
    }

    [Fact]
    public void AWheelWithoutAMotorIsPlayedWithTheButton_AndSpunByHand()
    {
        _map.Do("""[{"op": "set_motor", "joint": "turn"}, {"op": "set_loose", "objects": ["crate"], "loose": false}]""");
        _map.Session.Selection = LevelSelection.Empty;
        _map.Frame();
        Assert.NotEmpty(Drawn(Space).Fills);
        Press(_map.Of(Space), _map.Map.State.Panes[_map.Of(Space)].Position + new Vector2(199, 20));
        Release();
        Assert.Equal(MotionState.Playing, Motion.State);
        Run(10);
        Assert.Equal(0, Turns);
        Flick(Front, new(0, 0.7f, 0.5f), new Vector3(-3, 0, 0));
        Release();
        Run(1);
        Assert.InRange(Turns, 25, 50);
        Assert.Null(Motion.Message);
    }

    [Fact]
    public void MovingAPartInTheLevelStopsTheRun_AndSaysSo()
    {
        Run(1);
        _map.Click(Front, new(0.5f, 0.3f, 0.5f));
        _map.Press(Key.G);
        _map.MoveTo(Front, new(1.5f, 0.3f, 0.5f));
        _map.Frame(2);
        Assert.Equal(MotionState.Stopped, Motion.State);
        Assert.Contains("stopped", _map.Map.Message.Text);
    }
}
