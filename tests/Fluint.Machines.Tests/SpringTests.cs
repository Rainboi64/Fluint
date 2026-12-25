//
// SpringTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Machines;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Machines.Tests;

/// <summary>Springs, motors that let go, and machines that need more than four parts of a step. Everything is compared with a formula from a textbook.</summary>
public class SpringTests(ITestOutputHelper output)
{
    private const double Gravity = Mass.Gravity, Step = LevelMotion.TimeStep;

    private static readonly double Density = MaterialMatter.Usual.Density;

    // A block of MachineHost is a cube of 0.2 m.
    private static readonly double Weight = 0.008 * Density;

    private static JointReading Read(MachineHost host, string joint)
    {
        return host.Machines.Read(host.Level, host.Id(joint));
    }

    private static void Cube(MachineHost host, string name, double side, double x, double y)
    {
        var half = side / 2;
        host.Do(FormattableString.Invariant($$"""{"op": "create_box", "name": "{{name}}", "min": [{{x - half}}, {{y - half}}, {{-half}}], "max": [{{x + half}}, {{y + half}}, {{half}}]}"""));
    }

    private static void Hinge(MachineHost host, string name, string part, double x, double y, string more = "", string? on = null)
    {
        host.Joint("hinge", name, part, on, FormattableString.Invariant($"\"at\": [{x}, {y}, 0], \"axis\": [0, 0, 1]") + (more.Length > 0 ? ", " + more : ""));
    }

    private static void Slider(MachineHost host, string name, string part, string more, string axis = "[0, 1, 0]")
    {
        host.Joint("slider", name, part, null, $"\"axis\": {axis}, {more}");
    }

    /// <summary>The time of one swing, from many of them.</summary>
    private static double Period(MachineHost host, string joint, double middle, int swings)
    {
        var times = new List<double>();
        var (value, speed) = (0.0, 0.0);
        for (var step = 1; times.Count <= swings && step < 12000; step++)
        {
            host.Runner.RunTo(host.Level, step * Step);
            var reading = Read(host, joint);
            var now = (Value: reading.Value!.Value - middle, Speed: reading.Speed!.Value * (reading.Kind == JointKind.Hinge ? 6 : 1));
            if (step > 1 && value < 0 && now.Value >= 0)
            {
                // Between two steps it goes along a curve, which its speeds give too.
                var (low, high) = (0.0, 1.0);
                for (var i = 0; i < 50; i++)
                {
                    var t = (low + high) / 2;
                    var at = value * (1 + 2 * t) * (1 - t) * (1 - t) + speed * Step * t * (1 - t) * (1 - t) + now.Value * t * t * (3 - 2 * t) + now.Speed * Step * t * t * (t - 1);
                    (low, high) = at < 0 ? (t, high) : (low, t);
                }

                times.Add((step - 1 + low) * Step);
            }

            (value, speed) = now;
        }

        return (times[swings] - times[0]) / swings;
    }

    [Fact]
    public void AWeightOnASpringSwingsAsLongAsTheFormulaSays()
    {
        using var host = new MachineHost();
        const double stiffness = 500;
        host.Block("weight", 0, 0);
        Slider(host, "spring", "weight", "\"stiffness\": 500, \"relaxed\": 0.1");
        var (middle, period) = (0.1 - Weight * Gravity / stiffness, Math.Tau * Math.Sqrt(Weight / stiffness));
        var measured = Period(host, "spring", middle, 40);
        output.WriteLine($"{measured:0.0000000} s, formula {period:0.0000000} s, {Read(host, "spring").PartsOfStep} parts");
        Assert.Equal(period, measured, period * 1e-5);
        var now = Read(host, "spring");
        Assert.Equal(stiffness * (0.1 - now.Value!.Value), now.SpringForce!.Value, 1e-3);
        Assert.Equal("N", now.ForceUnit);
        Assert.True(now.FeelsWeight);
        // The weight hangs on nothing but the spring, which is in the joint, so the joint holds what the spring gives.
        Assert.Equal(Math.Abs(now.SpringForce.Value), now.LoadInNewtons!.Value, 1e-3);
    }

    [Fact]
    public void ATurningSpringSwingsAsLongAsTheFormulaSays()
    {
        using var host = new MachineHost();
        host.Block("wheel", 0, 0);
        Hinge(host, "spring", "wheel", 0, 0, "\"stiffness\": 0.05, \"relaxed\": 90");
        var period = Math.Tau * Math.Sqrt(Weight * 0.04 / 6 / (0.05 * 180 / Math.PI));
        var measured = Period(host, "spring", 90, 20);
        output.WriteLine($"{measured:0.0000000} s, formula {period:0.0000000} s, {Read(host, "spring").PartsOfStep} parts");
        Assert.Equal(period, measured, period * 1e-5);
        Assert.Equal("N·m", Read(host, "spring").ForceUnit);
    }

    [Theory]
    [InlineData(0.2, 500, 60)]
    [InlineData(0.05, 50000, 60)]
    public void ASpringKeepsItsEnergy(double side, double stiffness, double seconds)
    {
        using var host = new MachineHost();
        Cube(host, "weight", side, 0, 0);
        Slider(host, "spring", "weight", FormattableString.Invariant($"\"stiffness\": {stiffness}, \"relaxed\": 0.1"), "[1, 0, 0]");
        var mass = side * side * side * Density;
        var all = stiffness * 0.01 / 2;
        host.Runner.RunTo(host.Level, seconds);
        var now = Read(host, "spring");
        var energy = (mass * now.Speed!.Value * now.Speed.Value + stiffness * Math.Pow(now.Value!.Value - 0.1, 2)) / 2;
        output.WriteLine($"{Math.Sqrt(stiffness / mass) / Math.Tau:0.0} swings in a second, {now.PartsOfStep} parts: {energy:0.000000} of {all:0.000000} J after {seconds} s");
        Assert.Equal(all, energy, all * 5e-3);
    }

    [Fact]
    public void AStiffSpringOnALightPartSwingsAsLongAsTheFormulaSays()
    {
        using var host = new MachineHost();
        Cube(host, "light", 0.05, 0, 0);
        Slider(host, "spring", "light", "\"stiffness\": 50000, \"relaxed\": 0.01", "[1, 0, 0]");
        var beat = Math.Sqrt(50000 / (0.05 * 0.05 * 0.05 * Density));
        host.Runner.RunTo(host.Level, 1);
        var now = Read(host, "spring");
        output.WriteLine($"{beat / Math.Tau:0.0} swings in a second, {now.PartsOfStep} parts: {now.Value} m after 1 s, formula {0.01 * (1 - Math.Cos(beat))} m");
        Assert.Equal(0.01 * (1 - Math.Cos(beat)), now.Value!.Value, 1e-5);
        Assert.True(now.PartsOfStep > LevelMotion.PartsOfStep);
    }

    [Fact]
    public void ASpringBeyondALimitPressesThePartAgainstItsEnd()
    {
        using var host = new MachineHost();
        host.Block("flap", 0, 0);
        Slider(host, "spring", "flap", "\"stiffness\": 2000, \"relaxed\": 0.3, \"least\": -0.5, \"most\": 0.1");
        host.Runner.RunTo(host.Level, 3);
        var now = Read(host, "spring");
        Assert.Equal(0.1f, now.Value!.Value, 1e-9);
        Assert.Equal(0, now.Speed!.Value, 1e-9);
        Assert.Equal(400, now.SpringForce!.Value, 1e-3);
        Assert.Null(host.Motion.Message);
    }

    [Fact]
    public void AnExactMotorPullsASpringAndSaysWhatItTakes()
    {
        using var host = new MachineHost();
        host.Block("lever", 0, 0);
        Hinge(host, "motor", "lever", 0, 0, "\"speed\": 10, \"stiffness\": 0.5");
        host.Runner.RunTo(host.Level, 1);
        Assert.Equal(60, host.Value("motor"), 1e-9);
        Assert.Equal(30, Read(host, "motor").MotorForce!.Value, 1e-3);
        Assert.Equal(-30, Read(host, "motor").SpringForce!.Value, 1e-3);
    }

    // ---------------------------------------------------------------------------------------------------------
    // A crank with rod and slider
    // ---------------------------------------------------------------------------------------------------------

    private const double Radius = 0.05, Rod = 0.2;

    private static MachineHost Crank(string motor)
    {
        var host = new MachineHost();
        host.Do("""
                [{"op": "create_box", "name": "crank", "min": [-0.05, -0.05, -0.2], "max": [0.05, 0.05, -0.1]},
                 {"op": "create_box", "name": "rod", "min": [0.049, 0.09, 0], "max": [0.051, 0.092, 0.002]}]
                """);
        var top = Math.Sqrt(Rod * Rod - Radius * Radius);
        Cube(host, "piston", 0.05, 0, top);
        Hinge(host, "motor", "crank", 0, 0, motor);
        Hinge(host, "pin", "rod", Radius, 0, on: "crank");
        Slider(host, "slide", "piston", "\"friction\": 0");
        Hinge(host, "wrist", "piston", 0, top, on: "rod");
        host.Do("""{"op": "set_loose", "objects": ["piston"]}""");
        return host;
    }

    // Where the slider is, how far it goes for each radian, and how that changes: r sin + root(l² - r² cos²).
    private static (double Place, double Arm, double Change) Formula(double angle)
    {
        var (sin, cos) = Math.SinCos(angle);
        var root = Math.Sqrt(Rod * Rod - Radius * Radius * cos * cos);
        var half = Radius * Radius * sin * cos;
        return (Radius * sin + root - Math.Sqrt(Rod * Rod - Radius * Radius), Radius * cos + half / root,
            -Radius * sin + Radius * Radius * (cos * cos - sin * sin) / root - half * half / (root * root * root));
    }

    [Fact]
    public void ACrankAt6000TurnsAMinuteFollowsItsFormula()
    {
        using var host = Crank("\"speed\": 6000");
        const double beat = 6000 * Math.Tau / 60;
        var mass = 0.05 * 0.05 * 0.05 * Density;
        var (place, force, most) = (0.0, 0.0, 0.0);
        for (var step = 1; step <= 240; step++)
        {
            host.Runner.RunTo(host.Level, step * Step);
            var (at, _, change) = Formula(step * Step * beat);
            place = Math.Max(place, Math.Abs(at - host.Value("slide")));
            var inertia = mass * (change * beat * beat + Gravity);
            // The rod is as light as a feather, so the pin at the piston holds what the piston needs along its way, and more for the slant of the rod.
            var cos = Radius * Math.Cos(step * Step * beat) / Rod;
            var pulls = Math.Abs(inertia) / Math.Sqrt(1 - cos * cos);
            (force, most) = (Math.Max(force, Math.Abs(pulls - Read(host, "wrist").LoadInNewtons!.Value)), Math.Max(most, pulls));
        }

        output.WriteLine($"{Read(host, "motor").PartsOfStep} parts; place off by {place} m, force by {force} of {most} N");
        Assert.InRange(6.0 * 6000 / 120 / Read(host, "motor").PartsOfStep!.Value, 1, 2.0001);
        Assert.True(place < 1e-6, $"{place} m");
        Assert.True(force < most * 0.02, $"{force} of {most} N");
    }

    [Fact]
    public void ACrankThatIsLetGoAt6000TurnsAMinuteKeepsItsEnergy()
    {
        using var host = Crank("\"speed\": 6100, \"strongest\": 200, \"lets_go\": 6000");
        host.Runner.RunTo(host.Level, 1);
        Assert.True(Read(host, "motor").HasLetGo);
        var mass = 0.05 * 0.05 * 0.05 * Density;
        var crank = 0.001 * Density * 0.02 / 12;
        var (first, worst, slowest, fastest) = (0.0, 0.0, double.MaxValue, 0.0);
        for (var step = 120; step <= 1320; step++)
        {
            host.Runner.RunTo(host.Level, step * Step);
            var now = Read(host, "motor");
            var (turn, beat) = (now.Value!.Value * Math.PI / 180, now.Speed!.Value * Math.Tau / 60);
            var (place, arm, _) = Formula(turn);
            var energy = (crank + mass * arm * arm) * beat * beat / 2 + mass * Gravity * place;
            first = first == 0 ? energy : first;
            (worst, slowest, fastest) = (Math.Max(worst, Math.Abs(energy - first)), Math.Min(slowest, now.Speed.Value), Math.Max(fastest, now.Speed.Value));
        }

        output.WriteLine($"{slowest:0} to {fastest:0} turns a minute, {Read(host, "motor").PartsOfStep} parts, energy off by {worst} of {first} J in 10 s");
        // The rod weighs next to nothing.
        Assert.True(worst < first * 2e-3, $"{worst} of {first} J");
    }

    // ---------------------------------------------------------------------------------------------------------
    // Letting go
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void AWheelSpinsOnAfterItsMotorHasLetGo()
    {
        using var host = new MachineHost();
        host.Block("wheel", 0, 0);
        var inertia = Weight * 0.04 / 6;
        Hinge(host, "motor", "wheel", 0, 0, "\"speed\": 400, \"strongest\": 1, \"lets_go\": 300, \"friction\": 0.1");
        host.Runner.RunTo(host.Level, 1);
        Assert.False(Read(host, "motor").HasLetGo);
        Assert.Equal(0.9 / inertia, Read(host, "motor").Speed!.Value * Math.Tau / 60, 1e-4);
        // It is there after 300 turns a minute / (0.9 N·m / inertia), and then only the friction is left.
        var until = 300 * Math.Tau / 60 * inertia / 0.9;
        host.Runner.RunTo(host.Level, 10);
        var now = Read(host, "motor");
        var speed = 300 - 0.1 / inertia * (host.Motion.Time - until) * 60 / Math.Tau;
        output.WriteLine($"Let go after {until:0.000} s. {now.Speed} turns a minute after 10 s, formula {speed}");
        Assert.True(now.HasLetGo);
        Assert.Equal(300, now.LetsGo!.Value, 1e-3);
        Assert.Equal(0, now.MotorForce!.Value);
        Assert.Equal(1, now.MostMotorForce!.Value, 1e-6);
        Assert.Equal(speed, now.Speed!.Value, 0.5);

        // It does not take hold when the wheel is slow again.
        host.Runner.RunTo(host.Level, 40);
        Assert.Equal(0, Read(host, "motor").Speed!.Value, 1e-9);
        Assert.True(Read(host, "motor").HasLetGo);
        // The same speed again is not another one, and another one is.
        host.Do("""{"op": "set_motor", "joint": "motor", "speed": 200}""");
        host.Runner.RunTo(host.Level, 43);
        Assert.False(Read(host, "motor").HasLetGo);
        Assert.Equal(200, Read(host, "motor").Speed!.Value, 1e-6);
        host.Runner.Stop(host.Level);
        host.Do("""{"op": "set_motor", "joint": "motor", "speed": 400}""");
        host.Runner.RunTo(host.Level, 0.5);
        Assert.False(Read(host, "motor").HasLetGo);
    }

    [Fact]
    public void AProgramMakesAMotorTakeHoldAgain()
    {
        using var host = new MachineHost();
        host.Block("wheel", 0, 0);
        Hinge(host, "motor", "wheel", 0, 0, "\"speed\": 400, \"strongest\": 5, \"lets_go\": 300");
        host.Runner.RunTo(host.Level, 2);
        Assert.True(Read(host, "motor").HasLetGo);
        host.Machines.SetSpeed(host.Level, host.Id("motor"), 100);
        host.Runner.RunTo(host.Level, 4);
        Assert.False(Read(host, "motor").HasLetGo);
        Assert.Equal(100, Read(host, "motor").Speed!.Value, 1e-6);
    }

    [Fact]
    public void AMotorThatDoesNotLetGoStillBrakes()
    {
        using var host = new MachineHost();
        host.Block("wheel", 0, 0);
        // Unwound by one turn, the spring would make it much faster than the motor.
        Hinge(host, "motor", "wheel", 0, 0, "\"speed\": 30, \"strongest\": 1000, \"stiffness\": 0.1, \"relaxed\": 720");
        host.Runner.RunTo(host.Level, 2);
        Assert.Equal(30, Read(host, "motor").Speed!.Value, 1e-6);
        host.Runner.Stop(host.Level);
        host.Do("""{"op": "set_motor", "joint": "motor", "strongest": 10, "lets_go": 40}""");
        host.Runner.RunTo(host.Level, 1);
        Assert.True(Read(host, "motor").HasLetGo);
    }

    // ---------------------------------------------------------------------------------------------------------
    // More parts of a step
    // ---------------------------------------------------------------------------------------------------------

    private static string Bytes(MachineHost host)
    {
        return string.Join('\n', host.Motion.Parts.Select(part => $"{part.Motion} {part.Speed} {part.Turning}")) + "\n" + string.Join('\n', host.Motion.Joints.OrderBy(joint => joint.Key).Select(joint => joint.Value));
    }

    [Fact]
    public void TheSameFastRunGivesTheSameBytes_AlsoWithOtherModules()
    {
        static MachineHost Build()
        {
            return Crank("\"speed\": 3000, \"strongest\": 30, \"lets_go\": 2500, \"friction\": 0.2");
        }

        using var once = Build();
        once.Runner.RunTo(once.Level, 2);
        Assert.True(Read(once, "motor").HasLetGo);
        using var often = Build();
        for (var step = 1; step <= 240; step++)
        {
            often.Runner.RunTo(often.Level, step * Step);
        }

        Assert.Equal(Bytes(once), Bytes(often));
        using var host = Build();
        host.Runner.RunTo(host.Level, 1);
        using var after = new MachineHost(host);
        Assert.True(Read(after, "motor").HasLetGo);
        after.Runner.RunTo(after.Level, 2);
        Assert.True(Read(after, "motor").HasLetGo);
        output.WriteLine($"{once.Value("motor")} and {after.Value("motor")}");
        Assert.Equal(once.Value("motor"), after.Value("motor"), once.Value("motor") * 1e-9);
    }

    [Fact]
    public void ALooseThingOnAStiffSpringSwingsWithItsPlate()
    {
        using var host = new MachineHost();
        host.Do("""
                [{"op": "create_box", "name": "plate", "min": [-0.3, -0.1, -0.3], "max": [0.3, 0, 0.3]},
                 {"op": "create_box", "name": "crate", "min": [-0.1, 0, -0.1], "max": [0.1, 0.2, 0.1]},
                 {"op": "set_loose", "objects": ["crate"]}]
                """);
        const double stiffness = 1e6;
        var all = 0.036 * Density + Weight;
        Slider(host, "spring", "plate", "\"stiffness\": 1000000");
        // It swings less than its weight takes, so the crate never leaves the plate.
        var deep = all * Gravity / stiffness;
        var beat = Math.Sqrt(stiffness / all);
        var worst = 0.0;
        for (var step = 1; step <= 24; step++)
        {
            host.Runner.RunTo(host.Level, step * Step);
            worst = Math.Max(worst, Math.Abs(host.Value("spring") + deep * (1 - Math.Cos(beat * step * Step))));
        }

        output.WriteLine($"{Read(host, "spring").PartsOfStep} parts, off by {worst} of {deep} m");
        Assert.True(Read(host, "spring").PartsOfStep > 8);
        Assert.True(worst < deep * 0.15, $"{worst} of {deep} m");
        host.Do("""{"op": "set_joint", "joint": "spring", "damping": 5000}""");
        host.Runner.RunTo(host.Level, 3);
        Assert.Equal(-deep, host.Value("spring"), deep * 1e-3);
        Assert.Equal(all * Gravity, Read(host, "spring").SpringForce!.Value, all * Gravity * 1e-3);
        Assert.Equal(-deep, host.Shown("crate").Position.Y - host.Level.PoseOf(host.Find("crate")).Position.Y, 6e-4);
    }

    [Fact]
    public void ABalancedWheelNeedsNoMoreParts()
    {
        using var host = new MachineHost();
        host.Block("wheel", 0, 0);
        host.Block("arm", 2, 1);
        Hinge(host, "motor", "wheel", 0, 0, "\"speed\": 6000, \"strongest\": 100");
        Hinge(host, "other", "arm", 2, 0, "\"speed\": 150");
        host.Do("""{"op": "set_loose", "objects": ["arm"]}""");
        host.Runner.RunTo(host.Level, 2);
        Assert.Equal(6000, Read(host, "motor").Speed!.Value, 1e-6);
        Assert.Equal(LevelMotion.PartsOfStep, Read(host, "motor").PartsOfStep);
        Assert.Equal(LevelMotion.PartsOfStep, Read(host, "other").PartsOfStep);
    }

    [Fact]
    public void WhatIsTooFastOrTooStiffSaysSo()
    {
        using var host = Crank("\"speed\": 60000");
        host.Runner.RunTo(host.Level, 0.1);
        var problem = Assert.Single(host.Machines.Inspect(host.Level).Problems, one => one.Code == "too_fast");
        output.WriteLine(problem.Message);
        Assert.Equal(256, Read(host, "motor").PartsOfStep);
        host.Runner.Stop(host.Level);
        Assert.DoesNotContain(host.Machines.Inspect(host.Level).Problems, one => one.Code == "too_fast");

        using var stiff = new MachineHost();
        Cube(stiff, "light", 0.01, 0, 0);
        Slider(stiff, "spring", "light", "\"stiffness\": 100000000", "[1, 0, 0]");
        var error = Assert.Throws<LevelEditException>(() => stiff.Runner.RunTo(stiff.Level, 1));
        output.WriteLine(error.Message);
        Assert.Contains("The spring in spring is too stiff", error.Message);
        Assert.Equal(0, stiff.Value("spring"));
    }

    // ---------------------------------------------------------------------------------------------------------
    // In the level
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void ASpringComesAndGoesWhileItRuns()
    {
        using var host = new MachineHost();
        host.Block("weight", 0, 0);
        Slider(host, "slide", "weight", "\"damping\": 200");
        Assert.False(Read(host, "slide").FeelsWeight);
        host.Do("""{"op": "set_joint", "joint": "slide", "stiffness": 1000}""");
        host.Runner.RunTo(host.Level, 2);
        Assert.Equal(-Weight * Gravity / 1000, host.Value("slide"), 1e-6);
        host.Do("""{"op": "set_joint", "joint": "slide", "relaxed": 0.2}""");
        host.Runner.RunTo(host.Level, 4);
        Assert.Equal(0.2 - Weight * Gravity / 1000, host.Value("slide"), 1e-6);
        host.Do("""{"op": "set_joint", "joint": "slide", "stiffness": 0}""");
        Assert.False(host.Level.Registry.Has<JointSpring>(host.Find("slide")));
        Assert.False(Read(host, "slide").FeelsWeight);
        Assert.Null(Read(host, "slide").SpringForce);
    }

    [Fact]
    public void ASpringGrowsWithItsSlider_AndAMotorKeepsWhatIsNotSaid()
    {
        using var host = new MachineHost();
        host.Block("a", 0, 0);
        Slider(host, "slide", "a", "\"stiffness\": 100, \"relaxed\": 0.5, \"speed\": 1, \"strongest\": 5, \"lets_go\": 3");
        host.Do("""{"op": "scale", "objects": ["a"], "factor": [2, 2, 2]}""");
        Assert.True(host.Level.Registry.TryGet<JointSpring>(host.Find("slide"), out var spring));
        Assert.Equal(new JointSpring(100, 1), spring);
        host.Do("""{"op": "set_motor", "joint": "slide", "speed": 2}""");
        host.Level.Registry.TryGet<Motor>(host.Find("slide"), out var motor);
        Assert.Equal(new Motor(2, 5, 3), motor);
        Assert.DoesNotContain("lets", LevelJson.Serialize(new Motor(2, 5)));
    }

    [Fact]
    public void TheSampleHangsWhereTheFormulaSays_AndItsStarterLetsGo()
    {
        using var host = new MachineHost();
        host.Do(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "springs-and-flywheel.json")));
        Assert.Empty(host.Machines.Inspect(host.Level).Problems);
        host.Runner.RunTo(host.Level, 12);
        Assert.True(Read(host, "starter").HasLetGo);
        Assert.InRange(Read(host, "starter").Speed!.Value, 20, 100);
        // Eight springs of 7200 N/m, one behind the other. With oil in them they come to rest.
        for (var i = 1; i <= 8; i++)
        {
            host.Do($$"""{"op": "set_joint", "joint": "spring-light-{{i}}", "damping": 2000}""");
        }

        host.Runner.RunTo(host.Level, 20);
        Assert.Equal(-0.027 * Density * Gravity / 7200, host.Value("spring-light-8"), 1e-6);
    }

    [Theory]
    [InlineData("""{"op": "create_joint", "kind": "fixed", "part": "a", "stiffness": 5}""", "wrong_kind")]
    [InlineData("""{"op": "create_joint", "kind": "slider", "part": "a", "axis": [0,1,0], "lets_go": 5}""", "missing_parameter")]
    [InlineData("""{"op": "set_joint", "joint": "pin", "relaxed": 5}""", "missing_parameter")]
    [InlineData("""{"op": "set_joint", "joint": "pin", "stiffness": -5}""", "out_of_range")]
    [InlineData("""{"op": "set_motor", "joint": "pin", "lets_go": 5}""", "missing_parameter")]
    [InlineData("""{"op": "set_motor", "joint": "pin", "speed": 5, "lets_go": 5}""", "missing_parameter")]
    [InlineData("""{"op": "set_motor", "joint": "pin", "speed": 5, "strongest": 5, "lets_go": -5}""", "out_of_range")]
    public void AWrongSpringSaysWhatIsWrong(string json, string code)
    {
        using var host = new MachineHost();
        host.Block("a", 0, 0);
        Hinge(host, "pin", "a", 0, 0);
        Assert.Equal(code, host.Fail(json).Code);
    }
}
