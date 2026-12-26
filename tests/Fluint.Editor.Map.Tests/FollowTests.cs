//
// FollowTests.cs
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
using Fluint.Machines.Editor;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>Somebody clicks a machine that runs, drives it with the keyboard, and the view goes along.</summary>
public sealed class FollowTests : IDisposable
{
    private const LevelView Space = LevelView.Perspective;
    private const string Drive = """
        {"fluint_script":1}
        {"name":"step","box":"every-step","then":"left"}
        {"name":"gas","box":"key-axis","set":{"back":"S","forward":"W"}}
        {"name":"turns","box":"times","from":{"a":"gas"},"set":{"b":-120}}
        {"name":"left","box":"set-motor-speed","set":{"joint":"back-1"},"from":{"speed":"turns"},"then":"right"}
        {"name":"right","box":"set-motor-speed","set":{"joint":"back-2"},"from":{"speed":"turns"}}
        """;

    private readonly MapDriver _map;
    private readonly ILevelRunner _runner;
    private readonly string _view;

    // A cart that drives to the east, and a loose crate.
    public FollowTests()
    {
        var host = new Levels.Tests.TestHost(workspace: new LevelWorkspace(Directory.CreateTempSubdirectory("fluint-map-").FullName));
        var packet = host.Packet;
        host.Project.Write("scripts/drive.script", System.Text.Encoding.UTF8.GetBytes(Drive));
        _runner = packet.GetSingleton<ILevelRunner>();
        _map = new MapDriver(host, [new SelectTool(), new BlockTool(), .. MachineToolTests.ToolsOf(host)]);
        IReadOnlyList<IMapOverlay> overlays = [new MachineOverlay(_runner, packet.GetSingleton<ILevelHand>(), scripts: packet.GetSingleton<ILevelScripts>())];
        _map.Map.Overlays = () => overlays;
        (_map.Map.Followed.Keys, _map.Map.Followed.Scripts) = (packet.GetSingleton<ILevelKeys>(), packet.GetSingleton<ILevelScripts>());
        IReadOnlyList<ViewLookEntry> looks = ViewLooks.Among([.. packet.GetInstances(), new MaterialsLook()]);
        _map.Map.Looks = new LookChoice(_map.Map, () => looks);
        _map.Session.Grid = new LevelGrid(0.25f, false); // Otherwise the wheels are not round their axles.
        _map.Do("""
            [{"op": "create_box", "name": "floor", "min": [-40, -1, -20], "max": [60, 0, 20]},
             {"op": "create_box", "name": "bed", "min": [-1, 0.4, -0.5], "max": [1, 0.8, 0.5]},
             {"op": "create_cylinder", "name": "wheel-1", "min": [-1, 0, 0.55], "max": [-0.4, 0.6, 0.75], "axis": "z", "sides": 32},
             {"op": "create_cylinder", "name": "wheel-2", "min": [-1, 0, -0.75], "max": [-0.4, 0.6, -0.55], "axis": "z", "sides": 32},
             {"op": "create_cylinder", "name": "wheel-3", "min": [0.4, 0, 0.55], "max": [1, 0.6, 0.75], "axis": "z", "sides": 32},
             {"op": "create_cylinder", "name": "wheel-4", "min": [0.4, 0, -0.75], "max": [1, 0.6, -0.55], "axis": "z", "sides": 32},
             {"op": "create_joint", "kind": "hinge", "name": "back-1", "part": "wheel-1", "on": "bed", "at": [-0.7, 0.3, 0], "axis": [0, 0, 1], "speed": 0, "strongest": 200},
             {"op": "create_joint", "kind": "hinge", "name": "back-2", "part": "wheel-2", "on": "bed", "at": [-0.7, 0.3, 0], "axis": [0, 0, 1], "speed": 0, "strongest": 200},
             {"op": "create_joint", "kind": "hinge", "name": "front-1", "part": "wheel-3", "on": "bed", "at": [0.7, 0.3, 0], "axis": [0, 0, 1]},
             {"op": "create_joint", "kind": "hinge", "name": "front-2", "part": "wheel-4", "on": "bed", "at": [0.7, 0.3, 0], "axis": [0, 0, 1]},
             {"op": "set_loose", "objects": ["bed"]},
             {"op": "add_script", "objects": ["bed"], "script": "drive"},
             {"op": "create_box", "name": "crate", "min": [0, 6, 4], "max": [1, 7, 5]}, {"op": "set_loose", "objects": ["crate"]}]
            """);
        _map.Session.Selection = LevelSelection.Empty;
        _view = _map.Of(Space);
        _map.Session.Cameras[_view] = new LevelCamera(new Vector3(3, 5, 8), Vector3.Zero, 60) { View = Space };
        _map.Frame();
    }

    private LevelDocument Level => _map.Document;

    private LevelCamera Camera => _map.Session.Cameras[_view];

    private MapFollow? Follow => _map.Map.State.Follow;

    public void Dispose()
    {
        _map.Dispose();
    }

    private Vector3 At(string name)
    {
        var entity = Level.FindByName(name).Single();
        return Level.Motion.PoseOf(entity, Level.PoseOf(entity)).Position;
    }

    // On the clock of the level, whatever the one on the wall says: two steps for a picture.
    private void Go(double seconds)
    {
        for (var i = 0; i < seconds * 60; i++)
        {
            _runner.RunTo(Level, (Level.Motion.Step + 2) * LevelMotion.TimeStep);
            _map.Frame();
        }
    }

    private void Begin()
    {
        Go(0.1);
        _runner.Play(Level);
        _map.Click(Space, new Vector3(0, 0.8f, 0.2f));
        _runner.Pause(Level);
    }

    [Fact]
    public void AClickTakesItOver_TheKeysDriveIt_AndTheViewGoesAlongBehind()
    {
        var before = Camera;
        Begin();
        Assert.True(Follow is { TakesKeys: true, IsOver: false });
        Assert.NotNull(Level.Motion.Taken);
        var from = At("bed");
        _map.Input.Press(Key.W);
        Go(6);
        _map.Input.Release(Key.W);
        var at = At("bed");
        Assert.True(at.X > from.X + 12, $"{at}");
        var away = Camera.Position - at;
        Assert.True(away.X < -2 && Math.Abs(away.Z) < 0.7f && away.Y > 0.5f, $"behind it, but it is at {away}");
        Assert.InRange(away.Length(), 3, 10);

        // Backwards, and the view does not turn around.
        Go(1);
        _map.Input.Press(Key.S);
        Go(10); // It is heavy.
        Assert.True(At("bed").X < at.X - 2, $"{At("bed")} was {at}");
        Assert.True((Camera.Position - At("bed")).X < -2, $"{Camera.Position} {At("bed")}");
        _map.Input.Release(Key.S);

        _runner.Stop(Level);
        _map.Frame();
        Assert.Null(Follow);
        Assert.Equal(before, Camera);
        Assert.False(_map.Map.Keys.IsDriving);
    }

    [Fact]
    public void TheEditorHearsNothingButEscAndCommand()
    {
        Begin();
        var (tool, revision) = (_map.Map.State.Tool, Level.Revision);
        foreach (var key in (Key[])[Key.X, Key.G, Key.B, Key.Tab, Key.Delete, Key.H, Key.GraveAccent, Key.Right, Key.D1])
        {
            _map.Press(key);
        }

        Assert.Equal((tool, revision, false), (_map.Map.State.Tool, Level.Revision, _map.Map.Edit.IsOn));
        Assert.Empty(_map.Map.State.Walks);
        Assert.False(_map.Map.Transform.IsRunning);
        var selected = _map.Session.Selection;

        // With Cmd it is for the editor, and the level does not get the key either.
        var moments = Level.Motion.KeyMoments.Count;
        _map.Input.Press(Key.LeftControl);
        _map.Frame();
        _map.Input.Press(Key.A);
        _map.Frame();
        _map.Input.Release(Key.A, Key.LeftControl);
        _map.Frame();
        Assert.NotEqual(selected, _map.Session.Selection);
        Assert.Equal(moments, Level.Motion.KeyMoments.Count);

        // Esc gives the keys back and does nothing else.
        selected = _map.Session.Selection;
        _map.Press(Key.Escape);
        Assert.True(Follow is { IsOver: true, TakesKeys: false });
        Assert.Null(Level.Motion.Taken);
        Assert.Equal(selected, _map.Session.Selection);
        _map.Press(Key.Tab);
        Assert.False(_map.Map.Keys.IsDriving);
    }

    [Fact]
    public void WhoeverDrivesSeesNoHandles_AndHasThemAgainAfterEsc()
    {
        Begin();
        Go(0.5);
        Assert.NotEmpty(_map.Session.Selection.Objects);
        Assert.Empty(Handles());
        _map.Press(Key.Escape);
        Assert.NotEmpty(_map.Session.Selection.Objects);
        Assert.NotEmpty(Handles());

        List<(Vector3, Vector3)> Handles()
        {
            var paper = new OthersTests.Paper(_map.Map.ViewOf(_view)!);
            new SelectTool().Draw(_map.Map, paper);
            return paper.InLevel;
        }
    }

    [Fact]
    public void AfterEsc_StopPutsTheViewBack_UnlessThePersonHasMovedIt()
    {
        var before = Camera;
        Begin();
        Go(1);
        _map.Press(Key.Escape);
        Assert.NotEqual(before, Camera);
        _runner.Stop(Level);
        _map.Frame();
        Assert.Equal(before, Camera);

        Begin();
        Go(1);
        _map.Press(Key.Escape);
        var own = Camera with { Position = Camera.Position + Vector3.UnitY };
        _map.Session.Cameras[_view] = own;
        _runner.Stop(Level);
        _map.Frame();
        Assert.Equal(own, Camera);
        Assert.Null(Follow);
    }

    [Fact]
    public void WhatHasNoKeysCanBeFollowedToo_AndTheKeysStay()
    {
        _map.Session.Selection = LevelSelection.Of(Level.IdOf(Level.FindByName("crate").Single()));
        _map.Press(Key.F, Key.LeftShift);
        Assert.True(Follow is { TakesKeys: false, Before: null }); // It waits for the level.
        var before = Camera;
        Go(0.8);
        Assert.Equal(At("crate").Y, Camera.Target.Y, 1.2f);
        Assert.True(At("crate").Y < 5);
        Assert.False(_map.Map.Keys.IsDriving);
        Assert.Null(Level.Motion.Taken);
        _runner.Stop(Level);
        _map.Frame();
        Assert.Equal(before, Camera);
    }

    [Fact]
    public void AFlatViewGoesAlongSideways()
    {
        var top = _map.Of(LevelView.Top);
        var before = _map.Session.Cameras[top];
        _runner.RunTo(Level, 0.1);
        _map.Map.State.GoAlong(Level, new MotionId(Level.IdOf(Level.FindByName("bed").Single())), top, true);
        _map.Input.Press(Key.W);
        Go(2);
        var now = _map.Session.Cameras[top];
        Assert.Equal(At("bed").X, now.Position.X - before.Position.X, 0.1f);
        Assert.Equal(before.Zoom, now.Zoom);
        _map.Input.Release(Key.W);
    }

    [Fact]
    public void AWallIsNotBetweenTheCameraAndWhatItFollows()
    {
        _map.Do("""{"op": "create_box", "name": "wall", "min": [-3, 0, -10], "max": [-2.6, 8, 10]}""");
        Begin();
        // Somebody looks from behind, where the wall is.
        _map.Session.Cameras[_view] = Camera with { Position = At("bed") + new Vector3(-6, 1.5f, 0), Target = At("bed") };
        Go(0.5);
        Assert.True(Camera.Position.X > -2.6f, $"{Camera.Position}");
        _map.Input.Press(Key.W);
        Go(3);
        _map.Input.Release(Key.W);
        Assert.True((Camera.Position - At("bed")).Length() > 4.5f, "It goes back when there is space.");
    }

    [Fact]
    public void SomebodyWhoLooksAroundIsLeftInPeace()
    {
        Begin();
        Go(1);
        var distance = (Camera.Position - At("bed")).Length();
        var pane = _map.Map.State.Panes[_view];
        _map.Input.MouseLocation = pane.Position + pane.Size / 2;
        _map.Frame();
        _map.Input.Press(MouseButton.Right);
        _map.Frame();
        for (var i = 0; i < 10; i++)
        {
            _map.Input.MouseLocation += new Vector2(12, 0);
            _map.Frame();
        }

        _map.Input.Release(MouseButton.Right);
        _map.Frame();
        var away = Vector3.Normalize(Camera.Position - At("bed"));
        _map.Input.Press(Key.W);
        Go(1);
        _map.Input.Release(Key.W);
        Assert.True(Vector3.Dot(away, Vector3.Normalize(Camera.Position - At("bed"))) > 0.97f);
        Assert.Equal(distance, (Camera.Position - At("bed")).Length(), 0.6f);
        _map.Wheel(-3);
        Assert.True((Camera.Position - At("bed")).Length() > distance * 1.2f);
        Assert.NotNull(Level.Motion.Taken);
    }

    [Fact]
    public void WhoeverUsesAFingerDrivesToo()
    {
        var fingers = new VisitInput(_map.Map);
        fingers.Follow(_map.Input, true);
        _map.Input.Press(Key.B);
        Assert.False(fingers.IsKeyHeld(Key.B)); // It would change the level.
        _map.Input.Release(Key.B);
        Begin();
        _map.Input.Press(Key.B);
        Assert.True(fingers.IsKeyHeld(Key.B));
        _map.Input.Release(Key.B);
    }

    [Fact]
    public void AnAgentThatTakesSomethingElseEndsIt_AndTheViewStillGoesAlong()
    {
        Begin();
        Go(0.2);
        _map.Map.Followed.Keys!.Take(Level, new MotionId(Level.IdOf(Level.FindByName("crate").Single())));
        _map.Frame();
        Assert.True(Follow is { TakesKeys: false, IsOver: false });
        Assert.False(_map.Map.Keys.IsDriving);
        Assert.Contains("Somebody else", _map.Map.Message.Text);
    }

    private void Script(string name, string on, string text)
    {
        _map.Host.Project.Write($"scripts/{name}.script", System.Text.Encoding.UTF8.GetBytes(text));
        _map.Do($$"""{"op": "add_script", "objects": ["{{on}}"], "script": "{{name}}"}""");
    }

    [Fact]
    public void AScriptTakesItOver_SaysWhereTheCameraIs_AndGivesItBack()
    {
        Script("game", "bed", """
            {"fluint_script":1}
            {"name":"start","box":"start","then":"take"}
            {"name":"itself","box":"own-block"}
            {"name":"take","box":"take-over","from":{"block":"itself"},"then":"camera"}
            {"name":"camera","box":"follow-with-camera","from":{"block":"itself"},"set":{"distance":12,"height":5,"soft":0.1}}
            {"name":"key","box":"key","set":{"key":"F"},"then":{"goes_down":"back"}}
            {"name":"back","box":"give-back"}
            """);
        var before = Camera;
        Go(1);
        Assert.True(Follow is { TakesKeys: true, IsOver: false });
        Assert.True(_map.Map.Keys.IsDriving);
        Assert.Equal(13, (Camera.Position - At("bed")).Length(), 0.3f);
        Assert.Equal(5, Camera.Position.Y - Camera.Target.Y, 0.3f);
        _map.Input.Press(Key.W);
        Go(3);
        _map.Input.Release(Key.W);
        Assert.True(At("bed").X > 2);
        Assert.True((Camera.Position - At("bed")).X < -9, $"{Camera.Position - At("bed")}");

        _map.Input.Press(Key.F);
        Go(0.1);
        _map.Input.Release(Key.F);
        Go(0.1);
        Assert.Null(Level.Motion.Taken);
        Assert.False(_map.Map.Keys.IsDriving);
        Assert.True(Follow is { IsOver: true });
        _runner.Stop(Level);
        _map.Frame();
        Assert.Equal(before, Camera);
    }

    [Fact]
    public void TheCameraGoesBehindTheCopyOfAPrefabThatSomebodyDrives()
    {
        _map.Host.Project.Write("scripts/glide.script", System.Text.Encoding.UTF8.GetBytes("""
            {"fluint_script":1}
            {"name":"step","box":"every-step","then":"move"}
            {"name":"itself","box":"own-block"}
            {"name":"gas","box":"key-axis","set":{"back":"S","forward":"W"}}
            {"name":"way","box":"times","from":{"a":"gas"},"set":{"b":0.05}}
            {"name":"there","box":"go","from":{"from":"itself","right":"way"}}
            {"name":"move","box":"set-property:place","from":{"item":"itself","to":"there"}}
            """));
        _map.Do("""
            [{"op": "create_box", "name": "boat", "min": [-10, 0, -12], "max": [-8, 1, -11]}, {"op": "add_script", "objects": ["boat"], "script": "glide"},
             {"op": "make_prefab", "objects": ["boat"], "prefab": "boat", "name": "first"}, {"op": "place_copy", "prefab": "boat", "name": "second", "position": [-9, 0, -6]}]
            """);
        _map.Session.Selection = LevelSelection.Empty;
        Go(0.1);
        _runner.Play(Level);
        _map.Click(Space, new Vector3(-9, 1, -6));
        _runner.Pause(Level);
        Assert.True(Follow is { TakesKeys: true, IsOver: false });
        Assert.Equal(new MotionId(Level.IdOf(Level.FindByName("second").Single())), Level.Motion.Taken);
        _map.Input.Press(Key.W);
        Go(3);
        _map.Input.Release(Key.W);
        Assert.Null(Level.Motion.Message);
        Assert.Null(Of("first"));
        var at = Of("second")!.Value;
        Assert.Equal(-9 + (3 * 120 * 0.05f), at.X, 0.2f);
        Assert.InRange((Camera.Position - at).Length(), 2, 16); // It is fast, and the camera comes after it softly.
        Assert.True((Camera.Position - at).X < -1, $"behind it, but it is at {Camera.Position - at}");

        // Null while it stands where it stood.
        Vector3? Of(string copy)
        {
            var entity = Level.FindByName(copy).Single();
            return Level.Motion.Things.FirstOrDefault(thing => thing.Owner == entity)?.Pose.Position;
        }
    }

    [Fact]
    public void EscGivesBackWhatAScriptHasTakenOver_AndItIsNotTakenAgain()
    {
        Script("game", "bed", """
            {"fluint_script":1}
            {"name":"start","box":"start","then":"take"}
            {"name":"itself","box":"own-block"}
            {"name":"take","box":"take-over","from":{"block":"itself"},"then":"camera"}
            {"name":"camera","box":"follow-with-camera","from":{"block":"itself"}}
            """);
        Go(0.5);
        Assert.NotNull(Level.Motion.Taken);
        _map.Press(Key.Escape);
        Go(0.5);
        Assert.Null(Level.Motion.Taken);
        Assert.False(_map.Map.Keys.IsDriving);
        Assert.True(Follow is { IsOver: true });
    }

    // What stands still can listen too, such as a switch or somebody who is moved by a script.
    [Fact]
    public void AClickTakesOverWhatNoHandCanMove()
    {
        _map.Do("""{"op": "create_box", "name": "switch", "min": [5, 0, 3], "max": [7, 3, 5]}""");
        Script("listens", "switch", """
            {"fluint_script":1}
            {"variable":"Times","type":"whole"}
            {"name":"key","box":"key","set":{"key":"E"},"then":{"goes_down":"count"}}
            {"name":"count","box":"increase:Times"}
            """);
        _map.Session.Cameras[_view] = new LevelCamera(new Vector3(6, 6, 16), new Vector3(6, 1, 4), 60) { View = Space };
        Go(0.1);
        _runner.Play(Level);
        _map.Click(Space, new Vector3(6, 2, 5));
        _runner.Pause(Level);
        Go(0.1);
        Assert.Equal(Level.IdOf(Level.FindByName("switch").Single()), Level.Motion.Taken?.Object);
        Assert.True(_map.Map.Keys.IsDriving);
        Assert.Contains("E: drive", _map.Map.Followed.Hint);
    }
}
