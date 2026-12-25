//
// MachineViewTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Rendering;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;
using Fluint.Layer.UI;
using Fluint.Layer.VirtualFileSystem;
using Fluint.Machines.Editor;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>A person joins parts with the mouse and lets them run.</summary>
public sealed class MachineViewTests : IDisposable
{
    private const LevelView Front = LevelView.Front;

    private readonly MapDriver _map;
    private readonly HandClock _clock = new();
    private readonly IMachines _machines;
    private readonly ILevelRunner _runner;

    // A wheel of 1 m around the origin, which lies on a slab, and a small one beside it. All axes point at the viewer.
    public MachineViewTests()
    {
        var host = new Levels.Tests.TestHost(workspace: new LevelWorkspace(Directory.CreateTempSubdirectory("fluint-map-").FullName));
        _machines = host.Packet.GetSingleton<IMachines>();
        _runner = host.Packet.GetSingleton<ILevelRunner>();
        var edges = host.Packet.GetSingleton<IRoundEdges>();
        _map = new MapDriver(host, [new SelectTool(), new JointTool(_machines, edges)]);
        IReadOnlyList<IMapOverlay> overlays = [new MachineOverlay(_runner, host.Packet.GetSingleton<ILevelHand>(), clock: _clock)];
        _map.Map.Overlays = () => overlays;
        _map.Session.Grid = new LevelGrid(0.25f, false);
        _map.Box("slab", new(-4, -3, -1), new(4, 3, 0));
        Do("""{"op": "create_cylinder", "name": "wheel", "min": [-1, -1, 0], "max": [1, 1, 0.5], "axis": "z", "sides": 32}""");
        Do("""{"op": "create_cylinder", "name": "small", "min": [1.9, -0.5, 0], "max": [2.9, 0.5, 0.5], "axis": "z", "sides": 32}""");
        _map.Session.Selection = LevelSelection.Empty;
    }

    private LevelMotion Motion => _map.Document.Motion;

    public void Dispose()
    {
        _map.Dispose();
    }

    private void Do(string json)
    {
        var result = _map.Host.Editor.ExecuteJson(_map.Session, json);
        Assert.True(result.Ok, result.Error?.Message);
        _map.Frame();
    }

    private Joint JointOf(string name, out Pose pose)
    {
        var entity = Assert.Single(_map.Document.FindByName(name));
        Assert.True(_map.Document.Registry.TryGet<Joint>(entity, out var joint));
        pose = _map.Document.PoseOf(entity);
        return joint;
    }

    private StableId Id(string name)
    {
        return _map.Document.IdOf(Assert.Single(_map.Document.FindByName(name)));
    }

    // The wheel on the slab, with a motor.
    private void Hinge(string more = "")
    {
        Do($$"""{"op": "create_joint", "kind": "hinge", "name": "turn", "part": "wheel", "on": "slab", "at": [0, 0, 0], "axis": [0, 0, 1]{{more}}}""");
        _map.Session.Selection = LevelSelection.Empty;
    }

    [Fact]
    public void TwoClicksJoinTwoParts()
    {
        _map.Press(Key.J);
        Assert.Contains("round edge", _map.Map.Hint);
        _map.Click(Front, new(1, 0, 0.5f)); // The edge of the wheel.
        Assert.Contains("wheel on", _map.Map.Hint);
        Assert.Empty(_map.Document.Objects().Where(entity => _map.Document.KindOf(entity) == LevelObjectKind.Joint));
        _map.Click(Front, new(-3, 2, 0)); // The slab.
        var joint = JointOf("hinge-1", out var pose);
        Assert.Equal((JointKind.Hinge, Id("wheel"), Id("slab")), (joint.Kind, joint.Part, joint.On));
        MapDriver.Near(new Vector3(0, 0, pose.Position.Z), pose.Position);
        MapDriver.Near(new Vector3(0, 0, 1), pose.DirectionToWorld(new(0, 1, 0)).ToVector3());
        Assert.Equal(["hinge-1"], _map.Selected());
        Assert.True(_map.Host.Editor.Undo(_map.Session).Ok);
        Assert.Empty(_map.Document.FindByName("hinge-1"));
    }

    [Fact]
    public void ThePartSwingsToShowWhichWayItWillGo()
    {
        _map.Press(Key.J);
        _map.Click(Front, new(1, 0, 0.5f));
        var before = Drawn();
        Assert.NotEmpty(before);
        _map.Frame(36); // 0.6 seconds, when it is as far as it goes: 0.35 radians, 1 m from the middle.
        var after = Drawn();
        Assert.Equal(before.Count, after.Count);
        Assert.InRange(before.Zip(after, (one, other) => (one.From - other.From).Length()).Max(), 0.25f, 0.5f);

        List<(Vector3 From, Vector3 To)> Drawn()
        {
            var paper = new OthersTests.Paper(_map.Map.ViewOf(_map.Of(Front))!);
            _map.Map.ActiveTool!.Draw(_map.Map, paper);
            return paper.InLevel;
        }
    }

    [Fact]
    public void EmptySpaceIsTheLevel_AndEscGivesUp()
    {
        _map.Press(Key.J);
        _map.Click(Front, new(1, 0, 0.5f));
        _map.Press(Key.Escape);
        Assert.Contains("round edge", _map.Map.Hint);
        _map.Click(Front, new(1, 0, 0.5f));
        _map.Click(Front, new(4.6f, 3.4f, 0));
        var joint = JointOf("hinge-1", out _);
        Assert.Equal((Id("wheel"), StableId.None), (joint.Part, joint.On));
        _map.Press(Key.Escape);
        Assert.Equal("select", _map.Map.State.Tool);
    }

    [Fact]
    public void TheSettingsSayWhichJointAndHowFast()
    {
        _map.Press(Key.J);
        var settings = Assert.IsAssignableFrom<IToolSettings>(_map.Map.ActiveTool);
        Assert.Equal(["kind", "motor"], settings.SettingsOf(_map.Map).Select(setting => setting.Info.Name));
        Assert.Null(settings.Set(_map.Map, "motor", "30"));
        Assert.NotNull(settings.Set(_map.Map, "kind", "\"screw\""));
        _map.Click(Front, new(1, 0, 0.5f));
        _map.Click(Front, new(-3, 2, 0));
        Assert.True(_map.Document.Registry.TryGet<Motor>(_map.Document.FindByName("hinge-1").Single(), out var motor));
        Assert.Equal(30, motor.Speed);

        // A cable from the upper side of one wheel to the upper side of the other. The small one has to turn on something first.
        Do("""{"op": "create_joint", "kind": "hinge", "name": "other", "part": "small", "on": "slab", "at": [2.4, 0, 0], "axis": [0, 0, 1]}""");
        Assert.Null(settings.Set(_map.Map, "kind", "\"cable\""));
        Assert.Equal(["kind"], settings.SettingsOf(_map.Map).Select(setting => setting.Info.Name));
        _map.Click(Front, new(0, 1, 0.5f));
        _map.Click(Front, new(2.4f, 0.5f, 0.5f));
        Assert.True(_map.Document.Registry.TryGet<Cable>(_map.Document.FindByName("cable-1").Single(), out var cable), _map.Map.Message.Text);
        Assert.Equal((1, 0.5), (Math.Abs(cable.Radius), Math.Abs(cable.OnRadius)), new PairComparer());
        Assert.Equal(Math.Sign(cable.Radius), Math.Sign(cable.OnRadius));
        Assert.True(_machines.Drive(_map.Document, Id("hinge-1"), 90).Arrived);
        Assert.Equal(180, _machines.Read(_map.Document, Id("other")).Value!.Value, 2);
    }

    [Fact]
    public void APartIsMovedByHand_AndStopPutsItBack()
    {
        Hinge();
        var revision = _map.Document.Revision;
        var steps = _map.Session.History.Undo.Count;
        _map.Press(Key.J);
        _map.Drag(Front, new(0.6f, 0, 0.5f), new(0, 0.6f, 0.5f));
        Assert.Equal(MotionState.Paused, Motion.State);
        Assert.Equal(90, _machines.Read(_map.Document, Id("turn")).Value!.Value, 0);
        Assert.Contains("by hand", _map.Map.Hint);
        Assert.Equal((revision, steps), (_map.Document.Revision, _map.Session.History.Undo.Count));

        // It is taken where it is now, not where it is in the level.
        _map.Drag(Front, new(0, 0.6f, 0.5f), new(-0.6f, 0, 0.5f));
        Assert.Equal(180, _machines.Read(_map.Document, Id("turn")).Value!.Value, 0);
        _runner.Stop(_map.Document);
        _map.Frame();
        Assert.Contains("round edge", _map.Map.Hint);
    }

    [Fact]
    public void TheButtonsAreInTheViewOnlyWhenThereIsAJoint()
    {
        var bar = _map.Map.State.Panes[LevelView.Perspective.Id()].Position + new Vector2(199, 20);
        void ClickBar(float x)
        {
            _map.Input.MouseLocation = bar + new Vector2(x, 0);
            _map.Frame();
            _map.Input.Press(MouseButton.Left);
            _map.Frame();
            _map.Input.Release(MouseButton.Left);
            _map.Frame();
        }

        ClickBar(0);
        Assert.Equal(MotionState.Stopped, Motion.State);
        Assert.Empty(Drawn(LevelView.Perspective).Fills);

        Hinge(", \"speed\": 60");
        Assert.NotEmpty(Drawn(LevelView.Perspective).Fills);
        Assert.Empty(Drawn(Front).Fills);

        // The window empties the list of views before it draws them, and a view is in it only from its own turn on.
        var panes = _map.Map.State.Panes;
        var perspective = panes[LevelView.Perspective.Id()];
        panes.Remove(LevelView.Perspective.Id());
        Assert.All(panes.Keys, view => Assert.Empty(Drawn(_map.Map.State.DirectionOf(view)).Fills));
        panes[LevelView.Perspective.Id()] = perspective;

        ClickBar(0);
        Assert.Equal(MotionState.Playing, Motion.State);
        Patient.Until(() => Motion.Time > 0.03, () => _map.Frame());
        Assert.Contains(Drawn(LevelView.Perspective).Texts, text => text.EndsWith(" s", StringComparison.Ordinal));
        ClickBar(-44); // Now it is wider, and pause is on the left.
        Assert.Equal(MotionState.Paused, Motion.State);
        ClickBar(-18);
        Assert.Equal(MotionState.Stopped, Motion.State);
    }

    [Fact]
    public void ASpringIsDrawnToTheNearestThing_AndGetsLongerWithIt()
    {
        Do("""{"op": "create_box", "name": "weight", "min": [2, 1.5, 2], "max": [2.5, 2, 2.5]}""");
        Do("""{"op": "create_box", "name": "ceiling", "min": [1.5, 3, 1.5], "max": [3, 3.2, 3]}""");
        Do("""{"op": "create_joint", "kind": "slider", "name": "hang", "part": "weight", "at": [2.25, 2, 2.25], "axis": [0, 1, 0]}""");
        Do("""{"op": "set_joint", "joint": "hang", "stiffness": 5000}""");
        _map.Session.Selection = LevelSelection.Empty;
        var view = _map.Map.ViewOf(_map.Of(Front))!;
        var atRest = Spring();
        Assert.True(Vector2.Distance(view.ToScreen(new(2.25f, 3, 2.25f)), atRest[0].From) < 0.01f);
        Assert.True(Vector2.Distance(view.ToScreen(new(2.25f, 2, 2.25f)), atRest[^1].To) < 0.01f);

        // As many lines as before, only farther apart.
        Assert.True(_machines.Drive(_map.Document, Id("hang"), -1).Arrived);
        _map.Frame();
        var longer = Spring();
        Assert.Equal((atRest.Count, atRest[0].From), (longer.Count, longer[0].From));
        Assert.True(Vector2.Distance(view.ToScreen(new(2.25f, 1, 2.25f)), longer[^1].To) < 0.01f);

        List<(Vector2 From, Vector2 To)> Spring()
        {
            // Behind it comes the small diamond at the part.
            return Drawn(Front).OnScreen[..^4];
        }
    }

    [Fact]
    public void TheMarkOfACamShowsWhetherItTouches()
    {
        Do("""{"op": "create_box", "name": "plate", "min": [-1, 1, 0], "max": [1, 1.2, 0.5]}""");
        Do("""{"op": "create_joint", "kind": "hinge", "name": "shaft", "part": "wheel", "at": [-0.2, 0, 0], "axis": [0, 0, 1], "speed": 100}""");
        Do("""{"op": "create_joint", "kind": "slider", "name": "slide", "part": "plate", "axis": [0, 1, 0], "stiffness": 10}""");
        _map.Session.Selection = LevelSelection.Empty;
        var without = Drawn(Front).OnScreen.Count;
        Do("""{"op": "create_joint", "kind": "cam", "name": "ride", "part": "plate", "on": "wheel"}""");
        _map.Session.Selection = LevelSelection.Empty;
        Assert.Equal(15, Drawn(Front).OnScreen.Count - without);
        var touching = Height();
        _runner.RunTo(_map.Document, 0.4);
        _map.Frame();
        Assert.True(_machines.Read(_map.Document, Id("ride")).Gap > 0);
        Assert.True(Height() > touching * 1.5f);

        // It is drawn first. From the middle of its ring to the bar that lies on it.
        float Height()
        {
            var mark = Drawn(Front).OnScreen[..15];
            return mark[..14].Average(line => line.From.Y) - mark[14].From.Y;
        }
    }

    [Theory]
    [InlineData(0, 2.5)]
    [InlineData(360, 3.5)]
    [InlineData(-360, 1.5)]
    public void ASpringInAHingeIsASpiralThatIsWoundUp(double degrees, double around)
    {
        Hinge();
        var without = Drawn(Front).OnScreen.Count;
        Do("""{"op": "set_joint", "joint": "turn", "stiffness": 5}""");
        _map.Session.Selection = LevelSelection.Empty;
        _machines.Drive(_map.Document, Id("turn"), degrees);
        _map.Frame();
        Assert.Equal((int)Math.Ceiling(around * 20 - 1e-6), Drawn(Front).OnScreen.Count - without);
    }

    [Fact]
    public void WithScriptsTheButtonsAreThere_AndKeepSaysWhatItKeeps()
    {
        var packet = _map.Host.Packet;
        IReadOnlyList<IMapOverlay> overlays = [new MachineOverlay(_runner, packet.GetSingleton<ILevelHand>(), scripts: packet.GetSingleton<ILevelScripts>())];
        _map.Map.Overlays = () => overlays;
        _map.Frame();
        Assert.Empty(Drawn(LevelView.Perspective).Fills);

        packet.GetSingleton<IVirtualFileSystem>().Write("scripts/post.script", """
            {"fluint_script":1,"beat":1}
            {"variable":"Made","type":"whole","of":"level"}
            {"name":"start","box":"start","then":"post"}
            {"name":"post","box":"make-block","set":{"at":[9,0,9]},"then":"other"}
            {"name":"other","box":"make-block","set":{"at":[7,0,9]},"then":"count"}
            {"name":"count","box":"increase:Made"}
            """u8.ToArray());
        Do("""{"op": "add_script", "objects": ["slab"], "script": "post"}""");
        _map.Session.Selection = LevelSelection.Empty;
        Assert.NotEmpty(Drawn(LevelView.Perspective).Fills);

        _runner.RunTo(_map.Document, 0.1);
        _map.Input.MouseLocation = _map.Map.State.Panes[LevelView.Perspective.Id()].Position + new Vector2(199, 20);
        _map.Frame();
        var paper = new OthersTests.Paper(_map.Map.ViewOf(LevelView.Perspective.Id())!) { Pointer = _map.Map.Pointer };
        _map.Map.Draw(paper);
        Assert.Contains("Keep it like this: 2 things, 1 value", paper.Texts);

        var steps = _map.Session.History.Undo.Count;
        _map.Input.Press(MouseButton.Left);
        _map.Frame();
        _map.Input.Release(MouseButton.Left);
        _map.Frame();
        Assert.Equal((MotionState.Stopped, steps + 1), (Motion.State, _map.Session.History.Undo.Count));
        Assert.Equal(2, _map.Document.MembersOf(Assert.Single(_map.Document.FindByName("post"))).Count());
    }

    [Fact]
    public void AClickOnAMarkSelectsTheJoint()
    {
        Hinge();
        _map.Click(Front, new(0, 0, 0));
        Assert.Equal(["turn"], _map.Selected());
        _map.Click(Front, new(0.5f, 0.3f, 0));
        Assert.Equal(["wheel"], _map.Selected());
    }

    [Fact]
    public void ALooseThingIsDraggedWhileItRuns_AndAClickSelectsIt()
    {
        Do("""[{"op": "create_box", "name": "floor", "min": [1, -1, 0], "max": [4, -0.5, 1]}, {"op": "set_loose", "objects": ["small"]}]""");
        _map.Session.Selection = LevelSelection.Empty;
        // Without a joint the buttons are there all the same.
        Assert.NotEmpty(Drawn(LevelView.Perspective).Fills);
        var steps = _map.Session.History.Undo.Count;
        _runner.Play(_map.Document);
        _map.Input.MouseLocation = _map.On(Front, new(2.4f, 0, 0.5f));
        _map.Frame();
        _map.Input.Press(MouseButton.Left);
        _map.Frame();
        for (var i = 0; i < 40; i++)
        {
            _map.Input.MouseLocation = _map.On(Front, new(2.4f, Math.Min(2, i * 0.1f), 0.5f));
            Run(1);
            _map.Frame();
        }

        var small = Assert.Single(_map.Document.FindByName("small"));
        var part = Motion.PartOf(small)!;
        var center = part.Motion.Moved(new Fluint.Layer.Levels.Geometry.Double3(2.4, 0, 0.25));
        Assert.InRange(center.Y, 1, 2.5);
        Assert.Equal(steps, _map.Session.History.Undo.Count);
        Assert.Empty(_map.Selected());
        _map.Input.Release(MouseButton.Left);
        _map.Frame();
        Run(20);
        Assert.True(part.Speed.Y < -0.5, $"{part.Speed}");
        Assert.Equal(MotionState.Playing, Motion.State);

        // The wheel is not loose, so a click is what it always is.
        _map.Click(Front, new(0.5f, 0.3f, 0));
        Assert.Equal(["wheel"], _map.Selected());
        _runner.Stop(_map.Document);

        // At least so many steps, whatever the clock says. While it plays, a frame does more of them when time has passed.
        void Run(int count)
        {
            _runner.RunTo(_map.Document, (Motion.Step + count) * LevelMotion.TimeStep);
            _runner.Play(_map.Document);
        }
    }

    [Fact]
    public void WhatLiesStillIsNotSentAgain()
    {
        Do("""[{"op": "create_box", "name": "floor", "min": [10, -1, 0], "max": [20, 0, 10]}, {"op": "create_box", "name": "lies", "min": [11, 0, 1], "max": [12, 1, 2]}, {"op": "set_loose", "objects": ["lies"]}]""");
        _runner.RunTo(_map.Document, 3);
        _map.Map.Scene.Update(_map.Document);
        var motions = _map.Map.Scene.Motions;
        _runner.RunTo(_map.Document, 4);
        _map.Map.Scene.Update(_map.Document);
        Assert.Equal(motions, _map.Map.Scene.Motions);
    }

    [Fact]
    public void AMachineThatRunsSendsOnlyWhereItsPartsAre()
    {
        Hinge(", \"speed\": 15");
        var scene = _map.Map.Scene;
        using var renderer = new MapRenderer(new ThemeTests.FakeGraphics().Factory, _map.Host.Packet.GetSingleton<IMaterialPalette>(), new Palette(new ThemeValues()));
        var palette = new Palette(new ThemeValues());
        var wheel = scene.Find(Id("wheel"))!;
        void Show()
        {
            scene.Update(_map.Document);
            renderer.Update(scene, palette, [], [], StableId.None);
        }

        Show();
        var atRest = wheel.Bounds;
        _runner.RunTo(_map.Document, 1 / 60.0);
        Show();
        var (uploads, shapes, moves) = (renderer.Geometry.Uploads, renderer.Geometry.Shapes.Boxes.Uploads, renderer.Geometry.Moves);
        for (var i = 2; i <= 30; i++)
        {
            _runner.RunTo(_map.Document, i / 60.0);
            Show();
        }

        Assert.Equal((uploads, shapes, moves + 29), (renderer.Geometry.Uploads, renderer.Geometry.Shapes.Boxes.Uploads, renderer.Geometry.Moves));
        Assert.Equal(45, 2 * 180 / Math.PI * Math.Atan2(wheel.Pose.Rotation.Z, wheel.Pose.Rotation.W), 3);

        // A click hits it where it is now, and the box around it is exact.
        Assert.InRange(wheel.Bounds.Max.X, 0.99f, 1.001f);
        _runner.Stop(_map.Document);
        Show();
        MapDriver.Near(atRest, wheel.Bounds);
        Assert.Equal(0, renderer.Geometry.Things.Count);
    }

    private OthersTests.Paper Drawn(LevelView view)
    {
        var paper = new OthersTests.Paper(_map.Map.ViewOf(_map.Of(view))!);
        _map.Map.Draw(paper);
        return paper;
    }

    private sealed class PairComparer : IEqualityComparer<(double, double)>
    {
        public bool Equals((double, double) x, (double, double) y)
        {
            return Math.Abs(x.Item1 - y.Item1) < 1e-3 && Math.Abs(x.Item2 - y.Item2) < 1e-3;
        }

        public int GetHashCode((double, double) pair)
        {
            return 0;
        }
    }
}
