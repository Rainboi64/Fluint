//
// CommandTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Immutable;
using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Machines.Tests;

/// <summary>An agent builds a machine and looks at it with commands only, without a window.</summary>
public class CommandTests
{
    private static CommandResult Ask(MachineHost host, string command, object? arguments = null, bool ok = true)
    {
        var result = host.Packet.GetSingleton<ICommandGateway>().Invoke(CommandCaller.Agent("tester", "1"), command, JsonSerializer.SerializeToElement(arguments ?? new { }));
        Assert.True((result.Status == CommandStatus.Success) == ok, result.Message);
        return result;
    }

    // Two blocks that the agent makes itself: a wheel with a motor, and an arm that a pair of gears turns the other way.
    private static MachineHost Built()
    {
        var host = new MachineHost();
        Ask(host, "level-edit", new
        {
            operations = JsonSerializer.Deserialize<JsonElement>("""
            [
                {"op": "create_box", "name": "wheel", "min": [-0.4, -0.4, 0], "max": [0.4, 0.4, 0.1]},
                {"op": "create_box", "name": "arm", "min": [0.9, -0.1, 0], "max": [1.1, 0.1, 0.1]},
                {"op": "create_joint", "kind": "hinge", "name": "turn", "part": "wheel", "at": [0, 0, 0], "axis": [0, 0, 1], "speed": 60},
                {"op": "create_joint", "kind": "hinge", "name": "swing", "part": "arm", "at": [1, 0, 0], "axis": [0, 0, 1]},
                {"op": "create_joint", "kind": "gears", "name": "teeth", "part": "wheel", "on": "arm", "teeth": 30, "on_teeth": 10}
            ]
            """)
        });
        return host;
    }

    [Fact]
    public void AnAgentTakesAMachineOverAndPressesItsKeys()
    {
        using var host = Built();
        Assert.Contains("No joint has keys", Ask(host, "machine-keys").Message);
        Ask(host, "level-edit", new { operations = JsonSerializer.Deserialize<JsonElement>("""[{"op": "set_motor", "joint": "turn", "speed": 0}, {"op": "set_key", "joints": ["turn"], "key": "W", "speed": 60}]""") });
        Assert.Contains("W: turn runs at 60 rpm", Ask(host, "machine-keys").Message);
        Assert.Contains("nothing_taken", Ask(host, "machine-press", new { keys = new[] { "W" }, @for = 1 }, false).Data!.ToString());
        Assert.Contains("arm is taken over", Ask(host, "machine-take", new { @object = "arm" }).Message);
        Assert.Contains("unknown_key", Ask(host, "machine-press", new { keys = new[] { "Esc" } }, false).Data!.ToString());
        Ask(host, "machine-press", new { keys = new[] { "W" }, @for = 1, after = 0.5 });
        Ask(host, "machine-run", new { to = 3 });
        Assert.Equal(360, host.Machines.Read(host.Level, host.Id("turn")).Value!.Value, 6);
        Ask(host, "machine-press", new { keys = new[] { "w" } });
        Assert.Contains("Held: W", Ask(host, "machine-keys").Message);
        Assert.Contains("Nothing is taken over", Ask(host, "machine-take").Message);
        Assert.Contains("unknown_object", Ask(host, "machine-take", new { @object = "nobody" }, false).Data!.ToString());
        Assert.Contains("no_map_editor", Ask(host, "map-follow", new { @object = "arm" }, false).Data!.ToString());
        host.Workspace.Map.IsOpen = true;
        Assert.Contains("goes along with arm", Ask(host, "map-follow", new { @object = "arm" }).Message);
        Assert.False(host.Workspace.Map.Follow!.TakesKeys);
        Ask(host, "map-follow");
        Assert.Null(host.Workspace.Map.Follow);
    }

    [Fact]
    public void AnAgentFlingsAMachineAndALooseThing()
    {
        using var host = Built();
        Ask(host, "level-edit", new
        {
            operations = JsonSerializer.Deserialize<JsonElement>("""[{"op": "create_box", "name": "crate", "min": [3, 5, 0], "max": [4, 6, 1]}, {"op": "set_loose", "objects": ["crate"]}, {"op": "create_box", "name": "rock", "min": [8, 0, 0], "max": [9, 1, 1]}]""")
        });
        Assert.Contains("stopped", Ask(host, "machine-fling", new { @object = "crate", speed = new[] { 1, 0, 0 } }, false).Data!.ToString());
        Ask(host, "machine-run", new { to = 0 });
        Assert.Contains("as soon as time goes on", Ask(host, "machine-fling", new { @object = "crate", speed = new[] { 3, 0, 0 } }).Message);
        Ask(host, "machine-fling", new { @object = "wheel", speed = new[] { 0, -4, 0 }, at = new[] { 0.4, 0, 0.05 } });
        Ask(host, "machine-run", new { @for = LevelMotion.TimeStep });
        Assert.Equal(3, host.Motion.PartOf(host.Find("crate"))!.Speed.X, 3);
        Assert.InRange(host.Machines.Read(host.Level, host.Id("turn")).Speed!.Value, -96, -94);
        Assert.InRange(host.Machines.Read(host.Level, host.Id("swing")).Speed!.Value, 282, 288);
        Assert.Contains("does_not_move", Ask(host, "machine-fling", new { @object = "rock", speed = new[] { 1, 0, 0 } }, false).Data!.ToString());
        Assert.Contains("not_a_point", Ask(host, "machine-fling", new { @object = "crate", speed = new[] { 1, 0 } }, false).Data!.ToString());
        Assert.Contains("25 m/s", Ask(host, "machine-fling", new { @object = "crate", speed = new[] { 100, 0, 0 } }).Message);
    }

    [Fact]
    public void AnAgentPlaysAndSpinsAWheelWithoutAMotor_ButCannotNameACopy()
    {
        using var host = new MachineHost();
        host.Block("wheel", 0, 0);
        host.Joint("hinge", "turn", "wheel", null, "\"at\": [0, 0, 0], \"axis\": [0, 0, 1]");
        Assert.Contains("fit together", Ask(host, "machine-check").Message);
        Assert.Contains("Playing", Ask(host, "machine-play").Message);
        Ask(host, "machine-fling", new { @object = "wheel", speed = new[] { 0, 1, 0 }, at = new[] { 0.1, 0, 0 } });
        Ask(host, "machine-run", new { @for = 0.1 });
        Assert.True(host.Value("turn") > 40);
        Ask(host, "machine-stop");

        host.Do("""[{"op": "create_box", "name": "a", "min": [3, 2, 0], "max": [4, 3, 1]}, {"op": "repeat", "objects": ["a"], "count": 3, "step": [3, 0, 0], "name": "row"}, {"op": "set_loose", "objects": ["a"]}]""");
        Ask(host, "machine-run", new { to = 0 });
        Assert.Contains("many_parts", Ask(host, "machine-fling", new { @object = "row", speed = new[] { 0, 1, 0 } }, false).Data!.ToString());
        Ask(host, "machine-fling", new { @object = "a", speed = new[] { 0, 1, 0 } });
    }

    [Fact]
    public void TheStatusTellsTheAir()
    {
        using var host = Built();
        Assert.DoesNotContain("There is air", Ask(host, "machine-status").Message);
        host.Do("""{"op": "set_air"}""");
        Assert.Contains("There is air of 1.225 kg/m³.", Ask(host, "machine-status").Message);
        host.Do("""{"op": "set_air", "wind": [4, 0, -2], "gust": 3, "every": 8}""");
        Assert.Contains("There is air of 1.225 kg/m³ with a wind of [4, 0, -2] m/s and gusts of 3 m/s more every 8 s.", Ask(host, "machine-status").Message);
    }

    [Fact]
    public void AnAgentShowsTheAirToThePersonAtTheScreen()
    {
        using var host = Built();
        var state = host.Workspace.Map;
        Assert.Equal("Nothing of the air is shown.", Ask(host, "machine-air").Message);
        Assert.Equal("Shown of the air: arrows, smoke. The level has no air, so there is nothing to see.", Ask(host, "machine-air", new { arrows = true, smoke = true }).Message);
        host.Do("""{"op": "set_air"}""");
        Assert.Equal("Shown of the air: colours, smoke. It can be seen while the level runs.", Ask(host, "machine-air", new { arrows = false, colours = true }).Message);
        Assert.Equal(AirMarks.Colours | AirMarks.Smoke, state.Air);
        Ask(host, "machine-run", new { @for = 0.1 });
        Assert.Equal("Shown of the air: colours, smoke.", Ask(host, "machine-air").Message);
        Ask(host, "machine-air", new { colours = false, smoke = false });
        Assert.Equal(AirMarks.None, state.Air);
    }

    [Fact]
    public void AMachineIsBuiltRunAndRead()
    {
        using var host = Built();
        var status = Ask(host, "machine-status").Message!;
        Assert.Contains("Stopped at 0 s. 2 moving parts, 3 joints, 1 independent movement.", status);
        Assert.Contains("turn: hinge, wheel on the level, at 0°", status);
        Assert.Contains("motor 60 turns/min", status);

        Assert.Contains("Paused at 0.25 s", Ask(host, "machine-run", new { to = 0.25 }).Message);
        var reading = Ask(host, "machine-read", new { joint = "swing" });
        Assert.Contains("at -270°", reading.Message);
        Assert.Equal(-270, ((JsonElement)reading.Data!).GetProperty("joint").GetProperty("value").GetDouble(), 9);
        Ask(host, "machine-run", new { @for = 0.25 });
        Assert.Contains("at 180°", Ask(host, "machine-read", new { joint = "turn" }).Message);

        Ask(host, "machine-speed", new { joint = "turn", speed = 0 });
        Ask(host, "machine-run", new { @for = 1 });
        Assert.Contains("at 180°", Ask(host, "machine-read", new { joint = "turn" }).Message);
        Ask(host, "machine-drive", new { joint = "swing", to = 30 });
        Assert.Equal(-10, host.Value("turn"), 9);

        Ask(host, "machine-play");
        Assert.Equal(MotionState.Playing, host.Motion.State);
        Ask(host, "machine-pause");
        Assert.Equal(MotionState.Paused, host.Motion.State);
        Ask(host, "machine-stop");
        Assert.Equal(MotionState.Stopped, host.Motion.State);
        Assert.Contains("missing_parameter", Ask(host, "machine-run", ok: false).Data!.ToString());
        Assert.Contains("The joints are", Ask(host, "machine-read", new { joint = "nobody" }, false).Message);
    }

    [Fact]
    public void AnAgentJoinsACamWithTheTwoPartsAlone_AndNoCheckCallsWhatRestsOnItLocked()
    {
        using var host = new MachineHost();
        // A stadium: half of it is round about the hinge, so the plate rests on it for half a turn.
        var points = string.Join(", ", Enumerable.Range(0, 33).Select(i => Math.PI * i / 32).Select(angle => FormattableString.Invariant($"[{Math.Round(0.1 * Math.Cos(angle), 7)}, {Math.Round(0.1 * Math.Sin(angle), 7)}, 0]"))
            .Concat(Enumerable.Range(0, 33).Select(i => Math.PI * (1 + i / 32.0)).Select(angle => FormattableString.Invariant($"[{Math.Round(0.1 * Math.Cos(angle), 7)}, {Math.Round(0.1 * Math.Sin(angle) - 0.05, 7)}, 0]"))));
        Ask(host, "level-edit", new
        {
            operations = JsonSerializer.Deserialize<JsonElement>($$"""
            [
                {"op": "create_prism", "name": "egg", "points": [{{points}}], "by": [0, 0, 0.1]},
                {"op": "create_box", "name": "plate", "min": [-0.2, 0.1, 0], "max": [0.2, 0.12, 0.1]},
                {"op": "create_joint", "kind": "hinge", "name": "turn", "part": "egg", "at": [0, 0, 0], "axis": [0, 0, 1], "speed": 60},
                {"op": "create_joint", "kind": "slider", "name": "slide", "part": "plate", "axis": [0, 1, 0]},
                {"op": "create_joint", "kind": "cam", "name": "ride", "part": "plate", "on": "egg"}
            ]
            """)
        });
        Assert.DoesNotContain("problem", Ask(host, "machine-status").Message);
        Assert.Contains("1 independent movement.", Ask(host, "machine-status").Message);
        Assert.Contains("fit together", Ask(host, "machine-check").Message);
        Assert.DoesNotContain("cannot move", Ask(host, "level-check").Message);
        Ask(host, "machine-run", new { to = 0.5 });
        Assert.Equal(0.05, host.Value("slide"), 1e-6);
        Assert.Contains("ride: cam, plate on egg, touches", Ask(host, "machine-read", new { joint = "ride" }).Message);
        Ask(host, "machine-stop");

        // On a weak spring and with a fast motor it lifts off, and that is in the answer too.
        Ask(host, "level-edit", new { operations = JsonSerializer.Deserialize<JsonElement>("""[{"op": "set_joint", "joint": "slide", "stiffness": 1}, {"op": "set_motor", "joint": "turn", "speed": 300}]""") });
        var texts = Enumerable.Range(1, 24).Select(_ => Ask(host, "machine-run", new { @for = LevelMotion.TimeStep }).Message + Ask(host, "machine-read", new { joint = "ride" }).Message).ToList();
        Assert.Contains(texts, text => text.Contains("has lifted off by 0.", StringComparison.Ordinal));
        Assert.Contains(texts, text => text.Contains("touches, pushes with ", StringComparison.Ordinal));
    }

    [Fact]
    public void LooseThingsAreMarkedRunReadAndKept()
    {
        using var host = new MachineHost();
        Ask(host, "level-edit", new
        {
            operations = JsonSerializer.Deserialize<JsonElement>("""
            [
                {"op": "create_box", "name": "floor", "min": [-5, -1, -5], "max": [5, 0, 5]},
                {"op": "create_box", "name": "stone", "min": [0, 4.905, 0], "max": [0.2, 5.105, 0.2]},
                {"op": "set_loose", "objects": ["stone"]}
            ]
            """)
        });
        Assert.Contains("1 loose thing.", Ask(host, "machine-status").Message);
        Assert.Contains("1 loose thing, 1 of them moving", Ask(host, "machine-run", new { to = 0.5 }).Message);
        var read = Ask(host, "machine-read", new { @object = "stone" });
        Assert.Contains("stone: loose, at [0.1, ", read.Message);
        var place = ((JsonElement)read.Data!).GetProperty("object");
        Assert.Equal(-9.81 * 0.5, place.GetProperty("speed")[1].GetDouble(), 0.05);
        Assert.Contains("nothing moves it", Ask(host, "machine-read", new { @object = "floor" }).Message);

        Ask(host, "machine-run", new { to = 5 });
        Assert.Contains("loose, at rest", Ask(host, "machine-read", new { @object = "stone" }).Message);
        Ask(host, "machine-keep");
        Assert.Equal((MotionState.Stopped, null), (host.Motion.State, host.Motion.Message));
        Assert.Equal(0, host.Level.BoundsOf(host.Find("stone"))!.Value.Min.Y, 2);
        Ask(host, "level-history", new { @do = "undo" });
        Assert.Equal(4.905f, host.Level.BoundsOf(host.Find("stone"))!.Value.Min.Y, 4);
        Ask(host, "machine-run", new { to = 0.1 });
        Assert.Contains("nothing_to_keep", Ask(host, "machine-keep", new { objects = new[] { "floor" } }, false).Data!.ToString());
    }

    [Fact]
    public void WhatScriptsMadeOrTookOver_IsReadByItsName()
    {
        using var host = new MachineHost();
        Ask(host, "level-edit", new
        {
            operations = JsonSerializer.Deserialize<JsonElement>("""
            [
                {"op": "create_box", "name": "crate", "min": [0, 0, 0], "max": [1, 1, 1]},
                {"op": "create_box", "name": "stone", "min": [5, 5, 5], "max": [6, 6, 6]},
                {"op": "set_loose", "objects": ["stone"]}
            ]
            """)
        });
        Ask(host, "machine-run", new { to = 0.1 });
        var pose = Pose.At(new Vector3(0, 0, 0));
        ImmutableArray<LevelPiece> box = [new LevelPiece(StableId.None, "", null, pose, pose) { Box = new PieceBox(new Vector3(1, 1, 1), "") }];
        host.Motion.Put(new StageThing(100, null, "make-1", box) { FallsWith = 100 }.Fall(Pose.At(new Vector3(3, 9, 0)), new Vector3(0, -2, 0), default));
        Assert.Contains("make-1: loose, at [3, 9.5, 0]", Ask(host, "machine-read", new { @object = "make-1" }).Message);
        Assert.Contains("2 loose things", Ask(host, "machine-status").Message);
        host.Motion.Cover(host.Find("crate"));
        host.Motion.Put(new StageThing(101, host.Find("crate"), "crate", box).MoveTo(Pose.At(new Vector3(0.5f, 4, 0.5f))));
        Assert.Contains("crate: a script moves it, at [0.5, 4.5, 0.5], moved by [0, 4, 0]", Ask(host, "machine-read", new { @object = "crate" }).Message);
        host.Motion.Take(101);
        Assert.Contains("is gone", Ask(host, "machine-read", new { @object = "crate" }, false).Message);
    }

    [Fact]
    public void ACheckFindsWhatRunsIntoEachOther()
    {
        using var host = Built();
        Assert.Contains("nothing ran into anything", Ask(host, "machine-check", new { seconds = 1 }).Message);
        // Where only a corner of the wheel gets to.
        Ask(host, "level-edit", new { operations = JsonSerializer.Deserialize<JsonElement>("""[{"op": "create_box", "name": "post", "min": [0.45, 0.02, 0], "max": [0.6, 0.12, 0.1]}]""") });
        var found = Ask(host, "machine-check", new { seconds = 1 });
        Assert.Contains("wheel and post are inside each other", found.Message!.Replace("post and wheel", "wheel and post"));
        Assert.Equal(MotionState.Stopped, host.Motion.State);
    }

    [Fact]
    public void ThePictureShowsWhereThePartsAreNow_AndAnExportHasNoJoints()
    {
        using var host = Built();
        var renderer = host.Packet.GetSingleton<ILevelViewRenderer>();
        var options = new LevelViewOptions { View = LevelView.Front, Width = 200, Height = 200 };
        var atRest = renderer.Render(host.Level, options).Pixels;
        host.Runner.RunTo(host.Level, 1.0 / 24); // 15 degrees.
        Assert.NotEqual(atRest, renderer.Render(host.Level, options).Pixels);
        host.Runner.Stop(host.Level);
        Assert.Equal(atRest, renderer.Render(host.Level, options).Pixels);
        Assert.Equal(["arm", "wheel"], host.Packet.GetSingleton<ILevelExport>().BuildScene(host.Level).Nodes.Select(node => node.Name).Order());
    }
}
