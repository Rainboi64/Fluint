//
// EngineTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Machines;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Machines.Tests;

/// <summary>The engine of the brief: a crank and a piston, a pair of gears, a planetary gear, a drum and a weight on a cable. Everything is compared with numbers from a formula.</summary>
public class EngineTests(ITestOutputHelper output)
{
    private const double Radius = 0.35, Rod = 1.2;

    // Places in a level have single precision, about 0.0005 mm this far out, so the crank and the rod are not built to the last digit either.
    private const double AsBuilt = 2e-6;

    // How far the piston has gone when the crank has turned this far from the 50 degrees where it is built.
    private static double Piston(double degrees)
    {
        return At(50 + degrees) - At(50);

        static double At(double angle)
        {
            var (sin, cos) = Math.SinCos(angle * Math.PI / 180);
            return Radius * cos - Math.Sqrt(Rod * Rod - Radius * Radius * sin * sin);
        }
    }

    [Fact]
    public void NothingIsWrongWithIt()
    {
        using var host = MachineHost.WithEngine();
        var report = host.Machines.Inspect(host.Level);
        Assert.Empty(report.Problems.Select(problem => problem.Message));
        Assert.Equal(1, report.Freedom);
        Assert.Equal(20, report.Joints.Count);
        Assert.Equal(10, report.Parts);
    }

    [Fact]
    public void ThePistonFollowsTheFormulaAndTheGearsTheirTeeth()
    {
        using var host = MachineHost.WithEngine();
        var worst = 0.0;
        for (var i = 1; i <= 720; i++)
        {
            var angle = i * 1.5;
            Assert.True(host.Machines.Drive(host.Level, host.Id("crank"), angle).Arrived);
            worst = Math.Max(worst, Math.Abs(host.Value("piston-slide") - Piston(angle)));
            Assert.Equal(-angle / 2, host.Value("gear-shaft-turn"), 9);
            Assert.Equal(-angle / 8, host.Value("carrier-turn"), 9);
            // A planet turns on its pin by (sun - carrier) * 18 / 18 the other way.
            Assert.Equal(-(-angle / 2 + angle / 8), host.Value("planet-turn-2"), 9);
        }

        output.WriteLine($"The piston is off by at most {worst * 1000:0.0000000} mm.");
        Assert.True(worst < AsBuilt, $"{worst} m");
    }

    [Fact]
    public void TheWeightRisesAsFarAsTheDrumTakesUp()
    {
        using var host = MachineHost.WithEngine();
        // Tied lower down, because otherwise the weight would be in the pulley after 2.08 m.
        host.Do("""
                [{"op": "set_joint", "joint": "weight-slide", "unlimited": true}, {"op": "delete", "objects": ["cable-weight"]},
                 {"op": "create_joint", "kind": "cable", "name": "cable-weight", "part": "pulley", "on": "weight", "at": [10.21, 3.95, 1.03], "on_at": [10.21, 1.3, 1.03], "tied": "on"}]
                """);
        host.Machines.RunTo(host.Level, 10.19);
        var turns = host.Value("crank") / 360;
        var lift = host.Value("weight-slide");
        output.WriteLine($"{turns} turns lift it by {lift} m.");
        // Steps of 1/120 s: 10.19 s are 1223 steps.
        Assert.Equal(1223 / 120.0, turns, 12);
        Assert.Equal(turns / 8 * Math.Tau * 0.30, lift, AsBuilt);
        Assert.InRange(lift, 2.39, 2.41);
        Assert.Equal(1.87 + lift, host.Shown("weight-neck", new(10.21f, 1.87f, 1.03f)).Y, 5);
        Assert.Equal(-host.Value("carrier-turn") * 0.30 / 0.25, host.Value("pulley-turn"), 0.001);
    }

    [Fact]
    public void ItStopsAtTheLimit()
    {
        using var host = MachineHost.WithEngine();
        var error = Assert.Throws<Fluint.Layer.Levels.LevelEditException>(() => host.Machines.RunTo(host.Level, 20));
        Assert.Equal("stuck", error.Code);
        Assert.Contains("weight-slide is at its limit of 2 m", error.Message);
        Assert.Equal(2, host.Value("weight-slide"), 3);
        Assert.Equal(MotionState.Paused, host.Motion.State);
        Assert.True(host.Machines.Drive(host.Level, host.Id("crank"), 0).Arrived);
        Assert.Equal(0, host.Value("weight-slide"), 9);
    }

    [Fact]
    public void AfterTenThousandTurnsNothingHasMovedAway()
    {
        using var host = MachineHost.WithEngine();
        host.Do("""[{"op": "delete", "objects": ["cable-weight", "weight-slide"]}, {"op": "set_motor", "joint": "crank", "speed": 1200}]""");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        // 10 010 turns less a sixth, so that the crank is not where it began.
        host.Machines.RunTo(host.Level, 500.5 - 1.0 / 120);
        output.WriteLine($"{clock.Elapsed.TotalSeconds:0.0} s for {host.Value("crank") / 360} turns.");
        var angle = host.Value("crank");
        Assert.True(angle >= 3_600_000);
        var piston = Math.Abs(host.Value("piston-slide") - Piston(angle));
        output.WriteLine($"Piston {piston * 1000} mm, gear {host.Value("gear-shaft-turn") + angle / 2}, carrier {host.Value("carrier-turn") + angle / 8} degrees off.");
        Assert.True(piston < AsBuilt, $"{piston} m");
        Assert.Equal(-angle / 2, host.Value("gear-shaft-turn"), 6);
        Assert.Equal(-angle / 8, host.Value("carrier-turn"), 6);

        // And where things really are, not only what the joints say: the pins are in their holes.
        var pin = host.Shown("crank-pin", new(5.824976f, 2.018116f, 1.63f));
        Assert.True((pin - host.Shown("rod-body", new(5.824976f, 2.018116f, 1.63f))).Length() < 2e-6f);
        Assert.Equal(0.35, Math.Sqrt(Math.Pow(pin.X - 5.6, 2) + Math.Pow(pin.Y - 1.75, 2)), 5);
    }

    [Fact]
    public void NoToothRunsIntoAnother()
    {
        using var host = MachineHost.WithEngine();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        // One tooth of the pinion is 18 degrees. The steps in between are odd, so that the teeth are looked at in many positions.
        for (var i = 0; i < 12; i++)
        {
            Assert.True(host.Machines.Drive(host.Level, host.Id("crank"), i * (18 / 12.0 + 36)).Arrived);
            Assert.Empty(host.Machines.Overlaps(host.Level).Select(one => $"{i}: {one}"));
            output.WriteLine($"{i}: {clock.Elapsed.TotalSeconds:0.0} s");
        }
    }
}
