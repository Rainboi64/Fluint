//
// CamTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Globalization;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Machines;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Machines.Tests;

/// <summary>Parts that ride on the outline of others. A round cam that turns about a point beside its middle lifts by a sine, and everything else follows from that.</summary>
public class CamTests(ITestOutputHelper output)
{
    private const double Gravity = Mass.Gravity, Step = LevelMotion.TimeStep;

    // The cam has a radius of 0.1 m, and turns about a point that is 0.02 m beside its middle.
    private const double Round = 0.1, Beside = 0.02, Roller = 0.03;

    private static readonly double Density = MaterialMatter.Usual.Density;

    // Of the flat follower: a plate of 0.3 x 0.02 x 0.1 m.
    private static readonly double Plate = 0.3 * 0.02 * 0.1 * Density;

    private static JointReading Read(MachineHost host, string joint)
    {
        return host.Machines.Read(host.Level, host.Id(joint));
    }

    private static string Text(double value)
    {
        return value.ToString("R", CultureInfo.InvariantCulture);
    }

    private static MachineHost Flat(string motor, string slide, int sides = 64, double middle = Beside)
    {
        var host = new MachineHost();
        host.Do($$"""
                 [{"op": "create_cylinder", "name": "cam", "min": [{{Text(middle - Round)}}, -0.1, -0.05], "max": [{{Text(middle + Round)}}, 0.1, 0.05], "axis": "z", "sides": {{sides}}},
                  {"op": "create_box", "name": "plate", "min": [-0.15, 0.1, -0.05], "max": [0.15, 0.12, 0.05]},
                  {"op": "create_joint", "kind": "hinge", "name": "shaft", "part": "cam", "at": [0, 0, 0], "axis": [0, 0, 1]{{motor}}},
                  {"op": "create_joint", "kind": "slider", "name": "slide", "part": "plate", "axis": [0, 1, 0]{{slide}}},
                  {"op": "create_joint", "kind": "cam", "name": "ride", "part": "plate", "on": "cam"}]
                 """);
        return host;
    }

    private static MachineHost Rolling(string motor, string slide)
    {
        var host = new MachineHost();
        // At rest its middle is right above the hinge.
        var height = Math.Sqrt((Round + Roller) * (Round + Roller) - Beside * Beside);
        host.Do($$"""
                 [{"op": "create_cylinder", "name": "cam", "min": [{{Text(Beside - Round)}}, -0.1, -0.05], "max": [{{Text(Beside + Round)}}, 0.1, 0.05], "axis": "z", "sides": 64},
                  {"op": "create_cylinder", "name": "roller", "min": [-0.03, {{Text(height - Roller)}}, -0.05], "max": [0.03, {{Text(height + Roller)}}, 0.05], "axis": "z", "sides": 32},
                  {"op": "create_joint", "kind": "hinge", "name": "shaft", "part": "cam", "at": [0, 0, 0], "axis": [0, 0, 1]{{motor}}},
                  {"op": "create_joint", "kind": "slider", "name": "slide", "part": "roller", "axis": [0, 1, 0]{{slide}}},
                  {"op": "create_joint", "kind": "cam", "name": "ride", "part": "roller", "on": "cam"}]
                 """);
        return host;
    }

    private static double RollerLift(double angle)
    {
        var all = Round + Roller;
        return Beside * Math.Sin(angle) + Math.Sqrt(all * all - Math.Pow(Beside * Math.Cos(angle), 2)) - Math.Sqrt(all * all - Beside * Beside);
    }

    [Theory]
    [InlineData(16)]
    [InlineData(64)]
    [InlineData(128)]
    public void WithoutForcesAFlatEndFollowsASine(int sides)
    {
        using var host = Flat(", \"speed\": 50", "", sides);
        Assert.Empty(host.Machines.Inspect(host.Level).Problems);
        var worst = 0.0;
        for (var step = 1; step <= 240; step++)
        {
            host.Runner.RunTo(host.Level, step * Step);
            worst = Math.Max(worst, Math.Abs(host.Value("slide") - Beside * Math.Sin(50 * Math.Tau / 60 * step * Step)));
        }

        output.WriteLine($"{sides} sides: off by {worst} m");
        Assert.True(worst < 1e-6, $"{worst}");
        Assert.Equal(0, Read(host, "ride").Gap);
        Assert.Null(Read(host, "ride").LoadInNewtons);
    }

    [Fact]
    public void WithoutForcesARollerFollowsItsFormula()
    {
        using var host = Rolling(", \"speed\": 50", "");
        var worst = 0.0;
        for (var step = 1; step <= 240; step++)
        {
            host.Runner.RunTo(host.Level, step * Step);
            worst = Math.Max(worst, Math.Abs(host.Value("slide") - RollerLift(50 * Math.Tau / 60 * step * Step)));
        }

        output.WriteLine($"off by {worst} m");
        Assert.True(worst < 1e-6, $"{worst}");
    }

    [Theory]
    [InlineData(30, 2000)]
    [InlineData(600, 20000)]
    [InlineData(3000, 400000)]
    public void WithForcesTheLiftIsASineAndThePushIsWhatTheFormulaSays(double turns, double stiffness)
    {
        using var host = Flat($", \"speed\": {Text(turns)}", $", \"stiffness\": {Text(stiffness)}, \"relaxed\": -0.03");
        var beat = turns * Math.Tau / 60;
        var (lift, push, most) = (0.0, 0.0, 0.0);
        for (var step = 1; step <= 240; step++)
        {
            host.Runner.RunTo(host.Level, step * Step);
            var (now, sine) = (Read(host, "ride"), Beside * Math.Sin(beat * step * Step));
            lift = Math.Max(lift, Math.Abs(host.Value("slide") - sine));
            Assert.Equal(0, now.Gap);
            // The push is that of the whole step, so it is the middle of the formula over the step.
            var (from, to) = (beat * (step - 1) * Step, beat * step * Step);
            var middle = Beside * (Math.Cos(from) - Math.Cos(to)) / (to - from);
            var formula = Plate * Gravity + stiffness * (0.03 + middle) - Plate * beat * beat * middle;
            most = Math.Max(most, formula);
            push = step == 1 ? 0 : Math.Max(push, Math.Abs(now.LoadInNewtons!.Value - formula));
        }

        output.WriteLine($"{turns} turns/min, {Read(host, "shaft").PartsOfStep} parts: lift off by {lift} m, push off by {push} N of {most} N");
        Assert.True(lift < 1e-6, $"{lift}");
        Assert.True(push < most * 2e-3, $"{push} of {most}");
    }

    [Theory]
    [InlineData(500)]
    [InlineData(20000)]
    public void ItLiftsOffAtTheSpeedThatTheFormulaSays(double stiffness)
    {
        // At the top nothing is left of the push when the plate would have to fall faster than its weight and its spring make it.
        var beat = Math.Sqrt((Plate * Gravity + stiffness * (0.01 + Beside)) / (Plate * Beside));
        var turns = beat * 60 / Math.Tau;
        Assert.Equal(0, Farthest(0.99));
        var above = Farthest(1.01);
        output.WriteLine($"at {turns:0.0} turns/min; one hundredth faster it lifts off by {above} m");
        Assert.True(above > 1e-6);

        double Farthest(double part)
        {
            using var host = Flat($", \"speed\": {Text(turns * part)}", $", \"stiffness\": {Text(stiffness)}, \"relaxed\": -0.01");
            var farthest = 0.0;
            for (var step = 1; step <= 360; step++)
            {
                host.Runner.RunTo(host.Level, step * Step);
                farthest = Math.Max(farthest, Read(host, "ride").Gap!.Value);
            }

            return farthest;
        }
    }

    [Fact]
    public void WhatTurnsFreelyAndCarriesAFollowerKeepsItsEnergy()
    {
        using var host = Flat("", ", \"stiffness\": 2000, \"relaxed\": -0.03");
        // As many sides as the block has: its mass and how hard it is to turn about the hinge.
        const int sides = 64;
        var area = sides / 2.0 * Round * Round * Math.Sin(Math.Tau / sides);
        var heavy = area * 0.1 * Density;
        var cam = heavy * Round * Round / 6 * (2 + Math.Cos(Math.Tau / sides)) + heavy * Beside * Beside;
        double Energy()
        {
            var (shaft, slide) = (Read(host, "shaft"), Read(host, "slide"));
            var (beat, angle) = (shaft.Speed!.Value * Math.Tau / 60, shaft.Value!.Value * Math.PI / 180);
            return (cam * beat * beat + Plate * slide.Speed!.Value * slide.Speed.Value + 2000 * Math.Pow(slide.Value!.Value + 0.03, 2)) / 2
                   + Plate * Gravity * slide.Value.Value + heavy * Gravity * Beside * Math.Sin(angle);
        }

        var before = Energy();
        var (worst, fastest) = (0.0, 0.0);
        for (var step = 1; step <= 60 * 120; step++)
        {
            host.Runner.RunTo(host.Level, step * Step);
            Assert.Equal(0, Read(host, "ride").Gap);
            worst = Math.Max(worst, Math.Abs(Energy() - before));
            fastest = Math.Max(fastest, Math.Abs(Read(host, "shaft").Speed!.Value));
        }

        // From the top to the bottom.
        var swing = 2000 * (0.05 * 0.05 - 0.01 * 0.01) / 2 + (Plate + heavy) * Gravity * 2 * Beside;
        output.WriteLine($"{fastest} turns/min at most, off by {worst} J of {swing} J after a minute");
        Assert.True(worst < swing * 5e-3, $"{worst} of {swing}");
    }

    [Fact]
    public void InTheSampleOnlyTheOneWithTheWeakSpringLiftsOff_AtItsSpeed()
    {
        using var host = new MachineHost();
        host.Do(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "cam-shaft.json")));
        Assert.Empty(host.Machines.Inspect(host.Level).Problems.Select(problem => problem.Message));
        // A plate with its stem, on a spring of 60 N/m that is pulled out by 0.2 m at the top, 0.1 m beside the middle.
        var mass = (0.48 * 0.05 * 0.24 + 0.1 * 0.8 * 0.1) * Density;
        var turns = Math.Sqrt((Gravity + 60 * 0.2 / mass) / 0.1) * 60 / Math.Tau;
        var (lifts, farthest) = (0.0, 0.0);
        for (var step = 1; step <= 12 * 120; step++)
        {
            host.Runner.RunTo(host.Level, step * Step);
            Assert.Equal(0, Read(host, "ride-one").Gap);
            Assert.Equal(0, Read(host, "ride-three").Gap);
            var gap = Read(host, "ride-two").Gap!.Value;
            lifts = lifts == 0 && gap > 0 ? Read(host, "shaft-turn").Speed!.Value : lifts;
            farthest = Math.Max(farthest, gap);
        }

        output.WriteLine($"lifts off at {lifts} turns/min, formula {turns}; then by {farthest} m");
        // It only comes to the top once in each turn, and the shaft grows faster meanwhile.
        Assert.InRange(lifts, turns, turns + 10);
        Assert.InRange(farthest, 0.03, 0.08);
        Assert.Empty(host.Machines.Overlaps(host.Level));
    }

    [Fact]
    public void InTheEngineAllEightValvesStayOnTheirCams_AndWhereTheSearchBeganDoesNotMatter()
    {
        var sample = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "four-pistons.json"));
        using var host = new MachineHost();
        host.Do(sample);
        Assert.Empty(host.Machines.Inspect(host.Level).Problems.Select(problem => problem.Message));
        // One turn of the cams is two turns of the crank, which is one second.
        for (var step = 1; step <= 130; step++)
        {
            host.Runner.RunTo(host.Level, step * Step);
            foreach (var ride in host.Machines.Inspect(host.Level).Joints.Where(joint => joint.Kind == JointKind.Cam))
            {
                Assert.True(ride.Gap == 0, $"{ride.Name} is {ride.Gap} m away after {step} steps");
            }
        }

        Assert.Empty(host.Machines.Overlaps(host.Level));

        // Each cam remembers where it touched last. That only makes it faster: from the other end of a turn it comes to the same digits.
        host.Runner.RunTo(host.Level, 0.4);
        using var fresh = new MachineHost();
        fresh.Do(sample);
        fresh.Runner.RunTo(fresh.Level, 0.4);
        Assert.Equal(Digits(fresh), Digits(host));

        static string Digits(MachineHost host)
        {
            return string.Join(' ', host.Machines.Inspect(host.Level).Joints.Select(joint => $"{joint.Name} {Text(joint.Value ?? 0)} {Text(joint.Speed ?? 0)}"));
        }
    }
}
