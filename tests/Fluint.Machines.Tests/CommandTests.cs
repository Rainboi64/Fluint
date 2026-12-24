//
// CommandTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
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
        host.Machines.RunTo(host.Level, 1.0 / 24); // 15 degrees.
        Assert.NotEqual(atRest, renderer.Render(host.Level, options).Pixels);
        host.Machines.Stop(host.Level);
        Assert.Equal(atRest, renderer.Render(host.Level, options).Pixels);
        Assert.Equal(["arm", "wheel"], host.Packet.GetSingleton<ILevelExport>().BuildScene(host.Level).Nodes.Select(node => node.Name).Order());
    }
}
