//
// CamShapeTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Globalization;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Machines.Tests;

/// <summary>Cams of any shape, what is wrong with them, and what goes on while they run.</summary>
public class CamShapeTests(ITestOutputHelper output)
{
    private const double Step = LevelMotion.TimeStep;

    // A cam for a roller: a round of 0.2 m, and on half a turn 0.1 m up and down again, evenly.
    private const double Base = 0.2, Roller = 0.05, High = 0.1;

    private static string Text(double value)
    {
        return value.ToString("R", CultureInfo.InvariantCulture);
    }

    private static JointReading Read(MachineHost host, string joint)
    {
        return host.Machines.Read(host.Level, host.Id(joint));
    }

    private static List<string> Problems(MachineHost host)
    {
        return [.. host.Machines.Inspect(host.Level).Problems.Select(problem => problem.Code)];
    }

    // How high the roller is above the round part. The hill is on the lower half, so at rest the roller is in the middle of the round part.
    private static double Hill(double angle)
    {
        var part = (angle / Math.Tau - Math.Floor(angle / Math.Tau)) * 2 - 1;
        if (part <= 0)
        {
            return 0;
        }

        var side = part < 0.5 ? part * 2 : 2 - part * 2;
        return High * (side - Math.Sin(Math.Tau * side) / Math.Tau);
    }

    private static string Prism(string name, IEnumerable<(double X, double Y)> points)
    {
        return $$"""{"op": "create_prism", "name": "{{name}}", "points": [{{string.Join(", ", points.Select(point => $"[{Text(Math.Round(point.X, 7))}, {Text(Math.Round(point.Y, 7))}, -0.05]"))}}], "by": [0, 0, 0.1]}""";
    }

    // The way of the middle of the roller, and then inwards by its radius.
    private static string HillCam(int corners)
    {
        return Prism("cam", Enumerable.Range(0, corners).Select(i =>
        {
            const double little = 1e-5;
            var angle = Math.Tau * i / corners;
            var (here, after, before) = (Way(angle), Way(angle + little), Way(angle - little));
            var (x, y) = (after.X - before.X, after.Y - before.Y);
            var length = Math.Sqrt(x * x + y * y);
            return (here.X - y / length * Roller, here.Y + x / length * Roller);
        }));

        static (double X, double Y) Way(double angle)
        {
            var far = Base + Roller + Hill(angle);
            return (far * Math.Cos(angle), far * Math.Sin(angle));
        }
    }

    private static MachineHost Hilly(string motor = "", string slide = "", int corners = 144)
    {
        var host = new MachineHost();
        host.Do($$"""
                 [{{HillCam(corners)}},
                  {"op": "create_cylinder", "name": "roller", "min": [-0.05, 0.2, -0.05], "max": [0.05, 0.3, 0.05], "axis": "z", "sides": 32},
                  {"op": "create_joint", "kind": "hinge", "name": "shaft", "part": "cam", "at": [0, 0, 0], "axis": [0, 0, 1]{{motor}}},
                  {"op": "create_joint", "kind": "slider", "name": "slide", "part": "roller", "axis": [0, 1, 0]{{slide}}},
                  {"op": "create_joint", "kind": "cam", "name": "ride", "part": "roller", "on": "cam"}]
                 """);
        return host;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Any shape
    // ---------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("", 144)]
    [InlineData(", \"stiffness\": 4000, \"relaxed\": -0.05", 144)]
    [InlineData("", 90)]
    [InlineData("", 500)]
    public void ARollerFollowsADrawnOutlineWithoutRattling(string spring, int corners)
    {
        using var host = Hilly(", \"speed\": 30", spring, corners);
        Assert.Empty(host.Machines.Inspect(host.Level).Problems.Select(problem => problem.Message));
        var (worst, before, last, shakes) = (0.0, 0.0, 0.0, 0.0);
        for (var step = 1; step <= 240; step++)
        {
            host.Runner.RunTo(host.Level, step * Step);
            // The cam turns to the left, so what comes to the top is what was right of it.
            var angle = Math.PI / 2 - Math.PI * step * Step;
            worst = Math.Max(worst, Math.Abs(host.Value("slide") - Hill(angle)));
            // How much its speed jumps from step to step, beside what the formula wants.
            var speed = Read(host, "slide").Speed!.Value;
            var formula = (Hill(angle - 1e-5) - Hill(angle + 1e-5)) / 2e-5 * Math.PI;
            (shakes, before, last) = (Math.Max(shakes, Math.Abs(speed - before - (formula - last))), speed, formula);
        }

        output.WriteLine($"off by {worst} m, its speed jumps by {shakes} m/s more than it should");
        Assert.True(worst < 2e-5, $"{worst} m");
        Assert.True(shakes < 5e-3, $"{shakes} m/s");
    }

    [Fact]
    public void ARealCornerStaysSharp()
    {
        // A square of 0.2 m under a plate that is wide enough: the corner carries it.
        using var host = new MachineHost();
        host.Do("""
                [{"op": "create_box", "name": "cam", "min": [-0.1, -0.1, -0.05], "max": [0.1, 0.1, 0.05]},
                 {"op": "create_box", "name": "plate", "min": [-0.3, 0.1, -0.05], "max": [0.3, 0.12, 0.05]},
                 {"op": "create_joint", "kind": "hinge", "name": "shaft", "part": "cam", "at": [0, 0, 0], "axis": [0, 0, 1], "speed": 20},
                 {"op": "create_joint", "kind": "slider", "name": "slide", "part": "plate", "axis": [0, 1, 0]},
                 {"op": "create_joint", "kind": "cam", "name": "ride", "part": "plate", "on": "cam"}]
                """);
        Assert.Empty(Problems(host));
        for (var step = 1; step <= 360; step++)
        {
            host.Runner.RunTo(host.Level, step * Step);
            var angle = Math.Tau / 3 * step * Step % (Math.PI / 2);
            Assert.Equal(0.1 * (Math.Cos(angle) + Math.Sin(angle)) - 0.1, host.Value("slide"), 1e-7);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData(", \"stiffness\": 5000, \"relaxed\": -0.05")]
    public void AWedgeThatSlidesLiftsWhatRidesOnIt(string spring)
    {
        // It rises by a half of its way, and the round end touches its slope and not its tip.
        using var host = new MachineHost();
        host.Do($$"""
                 [{{Prism("wedge", [(-0.2, 0), (0.6, 0), (0.6, 0.4)])}},
                  {"op": "create_cylinder", "name": "roller", "min": [-0.05, {{Text(0.1 + 0.05 * Math.Sqrt(1.25) - 0.05)}}, -0.05], "max": [0.05, {{Text(0.1 + 0.05 * Math.Sqrt(1.25) + 0.05)}}, 0.05], "axis": "z", "sides": 32},
                  {"op": "create_joint", "kind": "slider", "name": "push", "part": "wedge", "axis": [-1, 0, 0], "speed": 0.2},
                  {"op": "create_joint", "kind": "slider", "name": "slide", "part": "roller", "axis": [0, 1, 0]{{spring}}},
                  {"op": "create_joint", "kind": "cam", "name": "ride", "part": "roller", "on": "wedge"}]
                 """);
        Assert.Empty(host.Machines.Inspect(host.Level).Problems.Select(problem => problem.Message));
        host.Runner.RunTo(host.Level, 2);
        Assert.Equal(0.4, host.Value("push"), 1e-6);
        Assert.Equal(0.2, host.Value("slide"), 1e-6);
    }

    [Fact]
    public void ARockerOnAHingeFollowsItsFormula()
    {
        // A round end at the tip of an arm of 0.4 m, on a round cam with its middle 0.03 m beside the hinge.
        const double arm = 0.4, round = 0.1, beside = 0.03, end = 0.04;
        using var host = new MachineHost();
        var height = Math.Sqrt((round + end) * (round + end) - beside * beside);
        host.Do($$"""
                 [{"op": "create_cylinder", "name": "cam", "min": [{{Text(beside - round)}}, -0.1, -0.05], "max": [{{Text(beside + round)}}, 0.1, 0.05], "axis": "z", "sides": 64},
                  {"op": "create_cylinder", "name": "end", "group": "rocker", "min": [-0.04, {{Text(height - end)}}, -0.05], "max": [0.04, {{Text(height + end)}}, 0.05], "axis": "z", "sides": 32},
                  {"op": "create_box", "name": "arm", "group": "rocker", "min": [-0.4, {{Text(height + 0.03)}}, -0.02], "max": [0, {{Text(height + 0.05)}}, 0.02]},
                  {"op": "create_joint", "kind": "hinge", "name": "shaft", "part": "cam", "at": [0, 0, 0], "axis": [0, 0, 1], "speed": 60},
                  {"op": "create_joint", "kind": "hinge", "name": "rock", "part": "rocker", "at": [-0.4, {{Text(height)}}, 0], "axis": [0, 0, 1], "stiffness": 2, "relaxed": -10},
                  {"op": "create_joint", "kind": "cam", "name": "ride", "part": "end", "on": "cam"}]
                 """);
        Assert.Empty(host.Machines.Inspect(host.Level).Problems.Select(problem => problem.Message));
        for (var step = 1; step <= 180; step++)
        {
            host.Runner.RunTo(host.Level, step * Step);
            // Three sides of a triangle: from the hinge of the arm to the middle of the cam, the arm, and both radii.
            var (sin, cos) = Math.SinCos(Math.Tau * step * Step);
            var (x, y) = (arm + beside * cos, beside * sin - height);
            var far = Math.Sqrt(x * x + y * y);
            var angle = Math.Atan2(y, x) + Math.Acos((far * far + arm * arm - (round + end) * (round + end)) / (2 * far * arm));
            Assert.Equal(angle * 180 / Math.PI, host.Value("rock"), 1e-4);
            Assert.Equal(0, Read(host, "ride").Gap);
        }
    }

    [Fact]
    public void ItLandsAgainAfterItHasLiftedOff()
    {
        using var host = Hilly(", \"speed\": 300", ", \"stiffness\": 100, \"relaxed\": -0.05");
        var (away, back, farthest) = (0, 0, 0.0);
        var isAway = false;
        for (var step = 1; step <= 480; step++)
        {
            host.Runner.RunTo(host.Level, step * Step);
            var now = Read(host, "ride");
            Assert.True(now.Gap >= 0);
            farthest = Math.Max(farthest, now.Gap!.Value);
            if (now.Gap > 0 != isAway)
            {
                isAway = !isAway;
                (away, back) = isAway ? (away + 1, back) : (away, back + 1);
            }

            Assert.True(!isAway || now.LoadInNewtons >= 0);
        }

        output.WriteLine($"{away} times away, {back} times back, {farthest} m at most");
        Assert.True(away > 3 && back > 3);
        Assert.InRange(farthest, 0.01, 1);
    }

    // ---------------------------------------------------------------------------------------------------------
    // The round part is no lock
    // ---------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("")]
    [InlineData(", \"stiffness\": 4000, \"relaxed\": -0.05")]
    public void WhatRestsOnTheRoundPartIsNotLocked(string spring)
    {
        using var host = Hilly("", spring);
        var before = host.State();
        var report = host.Machines.Inspect(host.Level);
        Assert.Empty(report.Problems.Select(problem => problem.Message));
        Assert.Equal((before, 0, 0), (host.State(), host.Value("shaft"), host.Value("slide")));
        host.Runner.Play(host.Level);
        Assert.Equal(MotionState.Playing, host.Motion.State);
        host.Runner.Stop(host.Level);

        // Also while it runs, and there it changes nothing.
        host.Do("""{"op": "set_motor", "joint": "shaft", "speed": 30}""");
        for (var i = 1; i <= 4; i++)
        {
            host.Runner.RunTo(host.Level, i * 0.5);
            var (shaft, slide) = (host.Value("shaft"), host.Value("slide"));
            Assert.Empty(Problems(host));
            Assert.Equal((shaft, slide), (host.Value("shaft"), host.Value("slide")));
        }

        Assert.Equal(360, host.Value("shaft"), 1e-6);
    }

    [Fact]
    public void WhatIsReallyHeldBesideACamIsNamed()
    {
        using var host = Hilly();
        host.Block("a", 3, 0);
        host.Joint("hinge", "turn", "a", "roller", "\"at\": [3, 0, 0], \"axis\": [0, 0, 1]");
        Assert.Empty(Problems(host));
        host.Joint("fixed", "bolt", "roller", null, "");
        var problem = Assert.Single(host.Machines.Inspect(host.Level).Problems);
        Assert.Equal("locked", problem.Code);
        Assert.Contains("slide", problem.Message);
        Assert.DoesNotContain("turn ", problem.Message);
    }

    [Fact]
    public void AMotorOnWhatRestsOnTheRoundPartSaysSo()
    {
        using var host = Hilly("", ", \"speed\": 0.1");
        Assert.Empty(Problems(host));
        Assert.Equal("stuck", Assert.Throws<LevelEditException>(() => host.Runner.Play(host.Level)).Code);
    }

    // ---------------------------------------------------------------------------------------------------------
    // What is wrong
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void WhatHangsBelowAndHasNoSpringDoesNotComeBack()
    {
        using var host = Under("");
        Assert.Contains("cam_returns", Problems(host));
        using var with = Under(", \"stiffness\": 3000, \"relaxed\": 0.05");
        Assert.Empty(with.Machines.Inspect(with.Level).Problems.Select(problem => problem.Message));

        static MachineHost Under(string spring)
        {
            var host = new MachineHost();
            host.Do($$"""
                     [{"op": "create_cylinder", "name": "cam", "min": [-0.08, -0.1, -0.05], "max": [0.12, 0.1, 0.05], "axis": "z", "sides": 64},
                      {"op": "create_box", "name": "plate", "min": [-0.15, -0.12, -0.05], "max": [0.15, -0.1, 0.05]},
                      {"op": "create_joint", "kind": "hinge", "name": "shaft", "part": "cam", "at": [0, 0, 0], "axis": [0, 0, 1], "speed": 30, "strongest": 500},
                      {"op": "create_joint", "kind": "slider", "name": "slide", "part": "plate", "axis": [0, 1, 0]{{spring}}},
                      {"op": "create_joint", "kind": "cam", "name": "ride", "part": "plate", "on": "cam"}]
                     """);
            return host;
        }
    }

    [Fact]
    public void WhatCannotReachTheOutlineSaysSo()
    {
        using var host = Hilly("", ", \"least\": 0, \"most\": 0.2");
        host.Do("""{"op": "translate", "objects": ["roller"], "by": [0, 0.5, 0]}""");
        Assert.Equal(["cam_apart"], Problems(host));
    }

    [Fact]
    public void WhatIsInsideTheOutlineAtRestSaysSo()
    {
        using var host = Hilly();
        host.Do("""{"op": "translate", "objects": ["roller"], "by": [0, -0.02, 0]}""");
        var problem = Assert.Single(host.Machines.Inspect(host.Level).Problems);
        Assert.Equal("cam_inside", problem.Code);
        Assert.Contains("20 mm inside cam", problem.Message);
    }

    [Fact]
    public void WhatIsGoneOrLeavesItsPlaneIsNamed()
    {
        using var gone = Hilly();
        // Somebody else in a shared level has deleted it.
        gone.Editor.Edit(gone.Session, "break", context =>
        {
            context.Document.Registry.TryGet<Joint>(gone.Find("ride"), out var joint);
            context.Set(gone.Find("ride"), joint with { On = new StableId(12345, 678) });
        });
        Assert.Equal(["missing_part"], Problems(gone));
        gone.Do("""{"op": "set_joint", "joint": "ride", "on": "cam"}""");
        Assert.Empty(Problems(gone));

        using var leaning = Hilly();
        leaning.Do("""[{"op": "delete", "objects": ["slide"]}, {"op": "create_joint", "kind": "slider", "name": "slide", "part": "roller", "axis": [0, 1, 1]}]""");
        Assert.Contains("cam_axes", Problems(leaning));
    }

    [Theory]
    [InlineData("""{"op": "create_joint", "kind": "cam", "part": "roller"}""", "missing_parameter")]
    [InlineData("""{"op": "create_joint", "kind": "cam", "part": "loner", "on": "other"}""", "missing_parameter")]
    [InlineData("""{"op": "create_joint", "kind": "cam", "part": "far", "on": "cam"}""", "no_outline")]
    [InlineData("""{"op": "create_joint", "kind": "cam", "part": "roller", "on": "cam", "at": [0, 0, 3]}""", "no_outline")]
    [InlineData("""{"op": "create_joint", "kind": "cam", "part": "roller", "on": "cam", "speed": 3}""", "no_motor_here")]
    [InlineData("""{"op": "create_joint", "kind": "cam", "part": "roller", "on": "cam", "stiffness": 3}""", "wrong_kind")]
    public void AWrongRequestSaysWhatIsWrong(string json, string code)
    {
        using var host = Hilly();
        host.Block("loner", 5, 0);
        host.Block("other", 6, 0);
        host.Block("far", 0, 0, 5);
        host.Joint("slider", "far-slide", "far", null, "\"axis\": [0, 1, 0]");
        var before = host.State();
        Assert.Equal(code, host.Fail(json).Code);
        Assert.Equal(before, host.State());
    }

    // ---------------------------------------------------------------------------------------------------------
    // The machine changes, or the modules do
    // ---------------------------------------------------------------------------------------------------------

    private static string Bytes(MachineHost host)
    {
        return string.Join('\n', host.Motion.Parts.Select(part => $"{part.Motion} {part.Speed} {part.Turning}")) + "\n" + string.Join('\n', host.Motion.Joints.OrderBy(joint => joint.Key).Select(joint => joint.Value));
    }

    [Theory]
    [InlineData(30)]
    [InlineData(300)]
    public void TheSameRunGivesTheSameBytes_AlsoWithOtherModules(double turns)
    {
        MachineHost Build()
        {
            return Hilly($", \"speed\": {Text(turns)}", ", \"stiffness\": 100, \"relaxed\": -0.05");
        }

        using var once = Build();
        once.Runner.RunTo(once.Level, 2);
        using var often = Build();
        for (var step = 1; step <= 240; step++)
        {
            often.Runner.RunTo(often.Level, step * Step);
        }

        Assert.Equal(Bytes(once), Bytes(often));
        // And once more after Stop, which leaves nothing behind.
        often.Runner.RunTo(often.Level, 2.1);
        often.Runner.Stop(often.Level);
        often.Runner.RunTo(often.Level, 0);
        Assert.Equal(0, Read(often, "ride").Gap);
        often.Runner.RunTo(often.Level, 2);
        Assert.Equal(Bytes(once), Bytes(often));
        using var host = Build();
        host.Runner.RunTo(host.Level, 0.95);
        var before = Read(host, "ride");
        using var after = new MachineHost(host);
        Assert.Equal((before.Gap, before.LoadInNewtons), (Read(after, "ride").Gap, Read(after, "ride").LoadInNewtons));
        after.Runner.RunTo(after.Level, 2);
        output.WriteLine($"{once.Value("slide")} and {after.Value("slide")}");
        Assert.Equal(once.Value("slide"), after.Value("slide"), 1e-9);
    }

    [Fact]
    public void TheOutlineIsThatOfTheBlockAlsoAfterItChanges()
    {
        using var host = Hilly(", \"speed\": 30");
        host.Runner.RunTo(host.Level, 1);
        Assert.Equal(High, host.Value("slide"), 1e-5);
        host.Runner.Stop(host.Level);
        // Twice as large, so its round part and its hill are too.
        host.Do("""{"op": "scale", "objects": ["cam"], "factor": [2, 2, 1], "pivot": [0, 0, 0]}""");
        host.Do("""{"op": "translate", "objects": ["roller"], "by": [0, 0.2, 0]}""");
        Assert.Empty(host.Machines.Inspect(host.Level).Problems.Select(problem => problem.Message));
        host.Runner.RunTo(host.Level, 1);
        Assert.Equal(2 * High, host.Value("slide"), 2e-5);
    }

    [Theory]
    [InlineData("""{"op": "rotate", "objects": ["cam", "roller"], "axis": "x", "degrees": 37, "pivot": [1, 2, 3]}""", 1)]
    [InlineData("""{"op": "scale", "objects": ["cam", "roller"], "factor": [2, 2, 2], "pivot": [0, 0, 0]}""", 2)]
    [InlineData("""{"op": "scale", "objects": ["cam", "roller"], "factor": [-1, 1, 1], "pivot": [0, 0, 0]}""", 1)]
    public void ItRunsTheSameWhereverItIsPut(string change, double size)
    {
        using var host = Hilly(", \"speed\": 30");
        host.Do(change);
        Assert.Empty(host.Machines.Inspect(host.Level).Problems.Select(problem => problem.Message));
        host.Runner.RunTo(host.Level, 0.8);
        Assert.Equal(Hill(Math.PI / 2 - Math.PI * 0.8) * size, host.Value("slide"), 2e-5 * size);
    }

    [Fact]
    public void ACopyRidesOnItsOwnCam()
    {
        using var host = Hilly(", \"speed\": 30");
        host.Do("""{"op": "duplicate", "objects": ["cam", "roller"], "offset": [0, 0, 5]}""");
        var report = host.Machines.Inspect(host.Level);
        Assert.Empty(report.Problems.Select(problem => problem.Message));
        Assert.Equal(6, report.Joints.Count);
        host.Runner.RunTo(host.Level, 1);
        Assert.All(host.Machines.Inspect(host.Level).Joints.Where(joint => joint.Kind == JointKind.Slider), joint => Assert.Equal(High, joint.Value!.Value, 1e-5));
    }

    [Fact]
    public void AWeakMotorStandsStillBeforeTheHill()
    {
        // To push the roller up against its spring takes about 40 N·m.
        using var host = Hilly(", \"speed\": 30, \"strongest\": 5", ", \"stiffness\": 8000, \"relaxed\": -0.1");
        host.Runner.RunTo(host.Level, 5);
        Assert.InRange(host.Value("shaft"), 90, 180);
        Assert.InRange(host.Value("slide"), 0, 0.05);
        host.Do("""{"op": "set_motor", "joint": "shaft", "speed": 30, "strongest": 500}""");
        host.Runner.RunTo(host.Level, 9);
        Assert.True(host.Value("shaft") > 400);
    }

    [Fact]
    public void TheFollowerAtItsEndLetsTheCamTurnAwayFromIt()
    {
        // It cannot come down as far as the round part, so it is in the air there.
        using var host = Hilly(", \"speed\": 30", ", \"stiffness\": 4000, \"relaxed\": -0.05, \"least\": -0.02");
        host.Do("""{"op": "translate", "objects": ["roller"], "by": [0, 0.05, 0]}""");
        host.Runner.RunTo(host.Level, 0);
        Assert.Equal(0.05, Read(host, "ride").Gap!.Value, 1e-6);
        host.Runner.RunTo(host.Level, 2);
        Assert.Equal(-0.02, host.Value("slide"), 1e-6);
        Assert.Equal(0.03, Read(host, "ride").Gap!.Value, 1e-5);
        host.Runner.RunTo(host.Level, 3);
        Assert.Equal(High - 0.05, host.Value("slide"), 2e-5);
        Assert.Equal(0, Read(host, "ride").Gap);
    }

    [Fact]
    public void ACheckKnowsTouchingFromSinkingIn()
    {
        using var host = Hilly(", \"speed\": 30");
        for (var i = 1; i <= 8; i++)
        {
            host.Runner.RunTo(host.Level, i * 0.25);
            Assert.Empty(host.Machines.Overlaps(host.Level));
        }

        // The same without the cam: now the hill runs into it.
        host.Do("""{"op": "delete", "objects": ["ride"]}""");
        host.Runner.RunTo(host.Level, 3);
        Assert.NotEmpty(host.Machines.Overlaps(host.Level));
    }

    [Theory]
    [InlineData("")]
    [InlineData(", \"strongest\": 500")]
    public void AGrooveHoldsItsPinFromBothSides(string strongest)
    {
        // A round groove with its middle 0.02 m beside the hinge. The pin hangs in it, so its weight would let it fall and the outer side carries it.
        using var host = new MachineHost();
        host.Do($$"""
                 [{"op": "create_cylinder", "name": "wheel", "min": [-0.18, -0.2, -0.05], "max": [0.22, 0.2, 0.05], "axis": "z", "sides": 64},
                  {"op": "create_cylinder", "name": "hole", "min": [-0.12, -0.14, -0.1], "max": [0.16, 0.14, 0.1], "axis": "z", "sides": 64},
                  {"op": "subtract", "with": ["hole"], "objects": ["wheel"]},
                  {"op": "create_cylinder", "name": "core", "min": [-0.0795, -0.0995, -0.05], "max": [0.1195, 0.0995, 0.05], "axis": "z", "sides": 64},
                  {"op": "group", "objects": ["wheel", "core"], "name": "grooved"},
                  {"op": "create_cylinder", "name": "pin", "min": [-0.02, {{Text(-0.02 - Lowest(0))}}, -0.05], "max": [0.02, {{Text(0.02 - Lowest(0))}}, 0.05], "axis": "z", "sides": 32},
                  {"op": "create_joint", "kind": "hinge", "name": "shaft", "part": "grooved", "at": [0, 0, 0], "axis": [0, 0, 1], "speed": 60{{strongest}}},
                  {"op": "create_joint", "kind": "slider", "name": "slide", "part": "pin", "axis": [0, 1, 0]},
                  {"op": "create_joint", "kind": "cam", "name": "ride", "part": "pin", "on": "grooved"}]
                 """);
        Assert.Empty(host.Machines.Inspect(host.Level).Problems.Select(problem => problem.Message));
        for (var step = 1; step <= 240; step++)
        {
            host.Runner.RunTo(host.Level, step * Step);
            // Half a millimetre of room is between the pin and the core.
            Assert.Equal(Lowest(0) - Lowest(Math.Tau * step * Step), host.Value("slide"), 6e-4);
        }

        // How far the pin is under the hinge when it lies on the outer side.
        static double Lowest(double angle)
        {
            return Math.Sqrt(0.12 * 0.12 - Math.Pow(0.02 * Math.Cos(angle), 2)) - 0.02 * Math.Sin(angle);
        }
    }

    [Fact]
    public void AHandLiftsAFollowerFromItsCam_ButDoesNotPressItInside()
    {
        using var host = Hilly("", ", \"stiffness\": 100, \"relaxed\": -0.05, \"damping\": 5");
        host.Runner.RunTo(host.Level, 0.1);
        var held = new Vector3(0, 0.25f, 0);
        Pull(0.1f);
        Assert.InRange(Read(host, "ride").Gap!.Value, 0.03, 0.12);
        Pull(-0.2f);
        Assert.Equal(0, Read(host, "ride").Gap);
        Assert.InRange(host.Value("slide"), -1e-6, 1e-6);
        host.Hand.LetGo(host.Level, Vector3.Zero);
        host.Runner.RunTo(host.Level, 3);
        Assert.Equal(0, host.Value("slide"), 1e-6);

        void Pull(float up)
        {
            for (var i = 0; i < 60; i++)
            {
                Assert.True(host.Hand.Hold(host.Level, host.Mover("roller"), held, held + new Vector3(0, up, 0)));
                host.Runner.RunTo(host.Level, host.Motion.Time + 1 / 60.0);
            }
        }
    }

    [Fact]
    public void AFollowerThatIsMovedToAPlaceTurnsAnExactCam()
    {
        using var host = Hilly();
        // It turns from the round part, so the cam has to be on its hill first.
        Assert.True(host.Machines.Drive(host.Level, host.Id("shaft"), 135).Arrived);
        Assert.Equal(Hill(Math.PI / 2 - Math.PI * 0.75), host.Value("slide"), 2e-5);
        Assert.True(host.Machines.Drive(host.Level, host.Id("slide"), 0.03).Arrived);
        Assert.Equal(0.03, Hill(Math.PI / 2 - host.Value("shaft") * Math.PI / 180), 2e-5);
        // Higher than the hill it cannot go.
        Assert.False(host.Machines.Drive(host.Level, host.Id("slide"), 0.2).Arrived);
    }
}
