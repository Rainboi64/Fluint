//
// ForceTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Machines;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Machines.Tests;

/// <summary>Machines that feel their weight. Everything is compared with a formula from a textbook.</summary>
public class ForceTests(ITestOutputHelper output)
{
    private const double Gravity = Mass.Gravity, Step = LevelMotion.TimeStep;

    // A block of MachineHost is a cube of 0.2 m of the usual matter.
    private const double Side = 0.2;
    private static readonly double Weight = Side * Side * Side * MaterialMatter.Usual.Density;

    private static JointReading Read(MachineHost host, string joint)
    {
        return host.Machines.Read(host.Level, host.Id(joint));
    }

    private static void Hinge(MachineHost host, string name, string part, double x, double y, string more = "", string? on = null)
    {
        host.Joint("hinge", name, part, on, FormattableString.Invariant($"\"at\": [{x}, {y}, 0], \"axis\": [0, 0, 1]") + (more.Length > 0 ? ", " + more : ""));
    }

    private static void Slider(MachineHost host, string name, string part, string axis, string more = "")
    {
        host.Joint("slider", name, part, null, $"\"axis\": {axis}" + (more.Length > 0 ? ", " + more : ""));
    }

    private static void Loosen(MachineHost host, params string[] names)
    {
        host.Do($$"""{"op": "set_loose", "objects": ["{{string.Join("\", \"", names)}}"]}""");
    }

    /// <summary>The time from one passage through the lowest point to the next but one.</summary>
    private static double Period(MachineHost host, double lowest)
    {
        var times = new List<double>();
        var before = host.Value("pin") - lowest;
        for (var step = 1; times.Count < 11 && step < 6000; step++)
        {
            host.Runner.RunTo(host.Level, step * Step);
            var now = host.Value("pin") - lowest;
            if (before < 0 != now < 0)
            {
                times.Add((step - 1 + before / (before - now)) * Step);
            }

            before = now;
        }

        return (times[10] - times[0]) / 5;
    }

    [Theory]
    [InlineData(2)]
    [InlineData(90)]
    [InlineData(160)]
    public void APendulumSwingsAsLongAsTheFormulaSays(double degrees)
    {
        using var host = new MachineHost();
        const double length = 1;
        var angle = degrees * Math.PI / 180;
        host.Block("bob", length * Math.Sin(angle), -length * Math.Cos(angle));
        Hinge(host, "pin", "bob", 0, 0);
        Loosen(host, "bob");
        // The block stands upright and not along the rod, but a cube is as hard to turn in every direction.
        var small = Math.Tau * Math.Sqrt((length * length + Side * Side / 6) / (Gravity * length));
        // The complete elliptic integral, by the mean of Gauss.
        var (a, b) = (1.0, Math.Cos(angle / 2));
        while (Math.Abs(a - b) > 1e-14)
        {
            (a, b) = ((a + b) / 2, Math.Sqrt(a * b));
        }

        var measured = Period(host, -degrees);
        output.WriteLine($"{degrees}°: {measured:0.0000000} s, formula {small / a:0.0000000} s");
        Assert.Equal(small / a, measured, 2e-5);
    }

    [Fact]
    public void ADoublePendulumKeepsItsEnergy()
    {
        using var host = new MachineHost();
        host.Block("upper", 1, 0);
        host.Block("lower", 1.8, 0);
        Hinge(host, "pin", "upper", 0, 0);
        Hinge(host, "elbow", "lower", 1, 0, on: "upper");
        Loosen(host, "lower");
        var (worst, swing) = (0.0, 0.0);
        for (var time = 0.0; time <= 60; time += 0.25)
        {
            host.Runner.RunTo(host.Level, time);
            var (pin, elbow) = (Read(host, "pin"), Read(host, "elbow"));
            var (a, b) = (pin.Value!.Value * Math.PI / 180, (pin.Value!.Value + elbow.Value!.Value) * Math.PI / 180);
            var (da, db) = (pin.Speed!.Value * Math.Tau / 60, (pin.Speed!.Value + elbow.Speed!.Value) * Math.Tau / 60);
            var own = Side * Side / 6;
            var kinetic = 0.5 * Weight * (da * da * (1 + own) + db * db * own + da * da + 0.64 * db * db + 2 * 0.8 * da * db * Math.Cos(a - b));
            var height = Weight * Gravity * (2 * Math.Sin(a) + 0.8 * Math.Sin(b));
            (worst, swing) = (Math.Max(worst, Math.Abs(kinetic + height)), Math.Max(swing, kinetic));
        }

        output.WriteLine($"Off by at most {worst:0.000000} J of {swing:0.0} J in 60 s.");
        Assert.True(worst < swing * 1e-3, $"{worst} J of {swing} J");
    }

    [Fact]
    public void AWeightOnACablePullsItsDrumAsFastAsTheInertiaSays()
    {
        using var host = new MachineHost();
        host.Block("drum", 0, 5);
        host.Block("weight", 0.1, 3);
        Hinge(host, "axle", "drum", 0, 5);
        Slider(host, "slide", "weight", "[0, 1, 0]");
        host.Joint("cable", "rope", "drum", "weight", "\"at\": [0.1, 5, 0], \"on_at\": [0.1, 3.1, 0], \"tied\": \"on\"");
        Loosen(host, "weight");
        host.Runner.RunTo(host.Level, 1);
        const double radius = 0.1;
        var inertia = Weight * Side * Side / 6;
        var falls = Weight * Gravity / (Weight + inertia / (radius * radius));
        var rope = Read(host, "rope");
        output.WriteLine($"{host.Value("slide")} m, formula {-falls / 2} m; rope {rope.LoadInNewtons} N");
        // Places and materials have single precision.
        Assert.Equal(-falls / 2, host.Value("slide"), 1e-5);
        Assert.Equal(-falls, Read(host, "slide").Speed!.Value, 1e-5);
        Assert.Equal(Weight * (Gravity - falls), rope.LoadInNewtons!.Value, 1e-4);
        Assert.Equal(host.Value("slide"), -Math.Abs(host.Value("axle")) * Math.PI / 180 * radius, 1e-6);
    }

    [Fact]
    public void AMotorStandsStillWhereTheLoadIsAsStrongAsItIs()
    {
        using var host = new MachineHost();
        host.Block("arm", 0, -1);
        // Half of what it takes to hold the arm out straight, so it comes to 30 degrees.
        var half = Weight * Gravity / 2;
        Hinge(host, "motor", "arm", 0, 0, FormattableString.Invariant($"\"speed\": 1, \"strongest\": {half}"));
        host.Runner.RunTo(host.Level, 3);
        Assert.Equal(1, Read(host, "motor").Speed!.Value, 1e-9);
        // It needs a moment to get going.
        Assert.Equal(18, host.Value("motor"), 0.1);
        Assert.Equal(Weight * Gravity * Math.Sin(host.Value("motor") * Math.PI / 180), Read(host, "motor").MotorForce!.Value, 0.05);
        // Slowly, so that it does not come farther by its own movement.
        host.Machines.SetSpeed(host.Level, host.Id("motor"), 0.05);
        host.Runner.RunTo(host.Level, 60);
        var stalled = Read(host, "motor");
        output.WriteLine($"It stands at {stalled.Value}°, gives {stalled.MotorForce} of {half} N·m, load {stalled.LoadInNewtons} N.");
        Assert.Equal(30, stalled.Value!.Value, 0.15);
        Assert.Equal(0, stalled.Speed!.Value, 1e-9);
        Assert.Equal(half, stalled.MotorForce!.Value, 1e-3);
        Assert.Equal(half, stalled.MostMotorForce!.Value, 1e-3);
        Assert.Equal(Weight * Gravity, stalled.LoadInNewtons!.Value, 1e-3);
        host.Runner.RunTo(host.Level, 90);
        Assert.Equal(stalled.Value!.Value, host.Value("motor"), 1e-12);
    }

    [Theory]
    [InlineData(10, 40)]
    [InlineData(40, 10)]
    public void GearsChangeTheForceByTheirTeeth(int teeth, int onTeeth)
    {
        using var host = new MachineHost();
        host.Block("small", 0, 0);
        host.Block("big", 1, 0);
        host.Block("load", 2, 0);
        Hinge(host, "motor", "small", 0, 0, "\"speed\": 0");
        Hinge(host, "axle", "big", 1, 0);
        host.Joint("fixed", "bolt", "load", "big", "");
        host.Joint("gears", "teeth", "small", "big", $"\"teeth\": {teeth}, \"on_teeth\": {onTeeth}");
        Loosen(host, "load");
        host.Runner.RunTo(host.Level, 0.5);
        var motor = Read(host, "motor");
        output.WriteLine($"{motor.MotorForce} N·m, load of the teeth {Read(host, "teeth").LoadInNewtons} N");
        Assert.Equal(0, host.Value("axle"), 1e-9);
        Assert.Equal(Weight * Gravity * teeth / onTeeth, Math.Abs(motor.MotorForce!.Value), 1e-3);
        // At the edge of the driven gear, whose radius is its part of the metre between them.
        Assert.Equal(Weight * Gravity / (onTeeth / (double)(teeth + onTeeth)), Math.Abs(Read(host, "teeth").LoadInNewtons!.Value), 1e-2);
        Assert.Equal(Weight * Gravity, Read(host, "bolt").LoadInNewtons!.Value, 1e-3);
    }

    [Fact]
    public void TheForceOnACrankFollowsItsAngle()
    {
        const double radius = 0.3, rod = 1;
        using var host = new MachineHost();
        host.Block("crank", 0, 0);
        host.Do("""[{"op": "create_box", "name": "rod", "min": [0.29, 0.4, 0.5], "max": [0.31, 0.5, 0.52]}]""");
        var top = Math.Sqrt(rod * rod - radius * radius);
        host.Block("piston", 0, top, 0);
        Hinge(host, "motor", "crank", 0, 0, "\"speed\": 0.5");
        Hinge(host, "pin", "rod", radius, 0, on: "crank");
        Slider(host, "slide", "piston", "[0, 1, 0]");
        Hinge(host, "wrist", "piston", 0, top, on: "rod");
        Loosen(host, "piston");
        var worst = 0.0;
        for (var degrees = 9; degrees <= 360; degrees += 9)
        {
            host.Runner.RunTo(host.Level, degrees / 3.0);
            var angle = degrees * Math.PI / 180;
            var (sin, cos) = Math.SinCos(angle);
            // How far the piston goes for each radian: the derivative of r sin + root(l² - r² cos²).
            var arm = radius * cos + radius * radius * sin * cos / Math.Sqrt(rod * rod - radius * radius * cos * cos);
            worst = Math.Max(worst, Math.Abs(Weight * Gravity * arm - Read(host, "motor").MotorForce!.Value));
        }

        output.WriteLine($"Off by at most {worst} N·m of {Weight * Gravity * radius}.");
        // The rod weighs a little, and the piston has a little inertia.
        Assert.True(worst < Weight * Gravity * radius * 0.01, $"{worst}");
    }

    [Fact]
    public void FrictionHoldsAndDampingSlowsDown()
    {
        using var host = new MachineHost();
        host.Block("stuck", 0, 0);
        host.Block("sliding", 1, 0);
        host.Block("oiled", 2, 0);
        var force = Weight * Gravity;
        Slider(host, "a", "stuck", "[0, 1, 0]", FormattableString.Invariant($"\"friction\": {force * 1.01}"));
        Slider(host, "b", "sliding", "[0, 1, 0]", FormattableString.Invariant($"\"friction\": {force * 0.75}"));
        Slider(host, "c", "oiled", "[0, 1, 0]", FormattableString.Invariant($"\"damping\": {force / 2}"));
        Loosen(host, "stuck", "sliding", "oiled");
        host.Runner.RunTo(host.Level, 2);
        Assert.Equal(0, host.Value("a"), 1e-12);
        Assert.Equal(-Gravity / 4 * 2, host.Value("b"), 1e-5);
        Assert.Equal(-2, Read(host, "c").Speed!.Value, 1e-3);
    }

    [Fact]
    public void WhatFallsStopsAtTheEndOfItsJoint()
    {
        using var host = new MachineHost();
        host.Block("flap", 1, 0);
        Hinge(host, "pin", "flap", 0, 0, "\"least\": -40");
        Loosen(host, "flap");
        host.Runner.RunTo(host.Level, 3);
        var pin = Read(host, "pin");
        Assert.Equal(-40, pin.Value!.Value, 1e-9);
        Assert.Equal(0, pin.Speed!.Value, 1e-9);
        Assert.Null(host.Motion.Message);
        Assert.Null(pin.MotorForce);
    }

    [Fact]
    public void AMotorWithoutALimitKeepsItsSpeedInAHeavyMachine()
    {
        using var host = new MachineHost();
        host.Block("arm", 1, 0);
        Hinge(host, "motor", "arm", 0, 0, "\"speed\": 7");
        host.Block("bob", 1, -1);
        Hinge(host, "pin", "bob", 1, 0, on: "arm");
        Loosen(host, "bob");
        host.Runner.RunTo(host.Level, 30);
        Assert.Equal(7 * 360 / 2.0, host.Value("motor"), 9);
        Assert.NotEqual(0, host.Value("pin"));
        Assert.True(Read(host, "motor").MotorForce > 0 || Read(host, "motor").MotorForce < 0);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Together with loose things
    // ---------------------------------------------------------------------------------------------------------

    // A plate of 1 m that goes up and down, 0.2 m thick.
    private static MachineHost Lift(string motor, params double[] crates)
    {
        var host = new MachineHost();
        host.Do("""{"op": "create_box", "name": "plate", "min": [-0.5, -0.2, -0.5], "max": [0.5, 0, 0.5]}""");
        Slider(host, "lift", "plate", "[0, 1, 0]", motor);
        for (var i = 0; i < crates.Length; i++)
        {
            host.Block($"crate-{i}", 0, 0.1 + 0.2 * i + crates[i]);
            Loosen(host, $"crate-{i}");
        }

        return host;
    }

    private const double Plate = 200;

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void WhatStandsOnALiftWeighsWhatItShould(int crates)
    {
        using var host = Lift("\"speed\": 0.1, \"strongest\": 5000", new double[crates]);
        host.Runner.RunTo(host.Level, 3);
        var lift = Read(host, "lift");
        output.WriteLine($"{lift.MotorForce} N at {lift.Value} m, formula {(Plate + crates * Weight) * Gravity} N");
        Assert.Equal(0.1, lift.Speed!.Value, 1e-8);
        Assert.Equal((Plate + crates * Weight) * Gravity, lift.MotorForce!.Value, 0.5);
        Assert.Equal(0.1 + lift.Value!.Value, host.Shown("crate-0").Position.Y, 1e-3);
    }

    [Fact]
    public void ALiftThatIsTooWeakStandsStillUntilTheLoadIsGone()
    {
        // Strong enough for the plate and two crates.
        var strongest = (Plate + 2.5 * Weight) * Gravity;
        using var host = Lift(FormattableString.Invariant($"\"speed\": 0.1, \"strongest\": {strongest}"), 0, 0, 0, 0);
        host.Runner.RunTo(host.Level, 2);
        var stalled = Read(host, "lift");
        // The crates come to rest on each other first.
        Assert.Equal(0, stalled.Value!.Value, 1e-4);
        Assert.Equal(0, stalled.Speed!.Value, 1e-9);
        Assert.Equal(strongest, stalled.MotorForce!.Value, 0.01);
        foreach (var crate in (string[])["crate-2", "crate-3"])
        {
            host.Loose.Hold(host.Level, host.Find(crate), host.Shown(crate).Position, new Fluint.Layer.Mathematics.Vector3(3, 2, 0));
            host.Runner.RunTo(host.Level, host.Motion.Time + 2);
            host.Loose.LetGo(host.Level);
        }

        host.Runner.RunTo(host.Level, 8);
        var goes = Read(host, "lift");
        output.WriteLine($"{goes.Value} m, {goes.Speed} m/s, {goes.MotorForce} N");
        Assert.Equal(0.1, goes.Speed!.Value, 1e-4);
        Assert.Equal((Plate + 2 * Weight) * Gravity, goes.MotorForce!.Value, 2);
    }

    [Fact]
    public void APendulumThatHitsAWallOfBricksLosesItsSpeed()
    {
        using var host = new MachineHost();
        host.Do("""[{"op": "create_box", "name": "ground", "min": [-4, -2.4, -2], "max": [6, -2.2, 2]}]""");
        host.Block("bob", -2, 0);
        Hinge(host, "pin", "bob", 0, 0);
        Loosen(host, "bob");
        for (var i = 0; i < 6; i++)
        {
            host.Do(FormattableString.Invariant($$"""{"op": "create_box", "name": "brick-{{i}}", "min": [0.12, {{-2.2 + 0.1 * i}}, -0.2], "max": [0.32, {{-2.1 + 0.1 * i}}, 0.2]}"""));
            Loosen(host, $"brick-{i}");
        }

        // It would go up to 180 degrees without them. It hits two or three bricks that are as heavy as it is, and gives them its speed.
        var highest = 0.0;
        for (var time = 0.1; time < 3; time += 0.05)
        {
            host.Runner.RunTo(host.Level, time);
            highest = Math.Max(highest, host.Value("pin"));
        }

        output.WriteLine($"It comes to {highest}°.");
        Assert.InRange(highest, 92, 97);
        Assert.InRange(host.Shown("brick-1").Position.X, 0.3, 0.7);
    }

    [Fact]
    public void WhatIsCaughtBeforeAWallStopsTheMotor()
    {
        using var host = new MachineHost();
        host.Do("""
                [{"op": "create_box", "name": "ground", "min": [-3, -0.2, -1], "max": [3, 0, 1]}, {"op": "create_box", "name": "wall", "min": [1, 0, -1], "max": [1.2, 1, 1]},
                 {"op": "create_box", "name": "ram", "min": [-0.5, 0.01, -0.1], "max": [-0.3, 0.21, 0.1]}]
                """);
        host.Block("crate", 0.2, 0.1);
        Loosen(host, "crate");
        Slider(host, "push", "ram", "[1, 0, 0]", "\"speed\": 0.5, \"strongest\": 300");
        host.Runner.RunTo(host.Level, 6);
        var push = Read(host, "push");
        output.WriteLine($"{push.Value} m, {push.MotorForce} N, crate at {host.Shown("crate").Position}");
        // From -0.3 to 0.8, with the crate between it and the wall.
        Assert.Equal(1.1, push.Value!.Value, 2e-3);
        Assert.Equal(0, push.Speed!.Value, 1e-6);
        Assert.Equal(300, push.MotorForce!.Value, 0.1);
        Assert.Equal(0.9, host.Shown("crate").Position.X, 2e-3);
        host.Runner.RunTo(host.Level, 30);
        Assert.Equal(push.Value!.Value, host.Value("push"), 1e-3);
    }

    // The sample: the same three crates, and motors of 1000 and 2000 N·m. Each crate has 180 kg and hangs on a drum of 0.2 m, so three need 1150 N·m.
    [Fact]
    public void TheWeakWinchGivesUpAtTheThirdCrate_AndTheStrongOneLiftsAllThree()
    {
        using var host = new MachineHost();
        host.Do(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "two-winches.json")));
        Assert.Empty(host.Machines.Inspect(host.Level).Problems);
        host.Runner.RunTo(host.Level, 4);
        Assert.Equal(12, Read(host, "winch-weak").Speed!.Value, 1e-6);
        Assert.Equal(12, Read(host, "winch-strong").Speed!.Value, 1e-6);
        host.Runner.RunTo(host.Level, 8);

        var (weak, strong) = (Read(host, "winch-weak"), Read(host, "winch-strong"));
        Assert.Equal(0, weak.Speed!.Value, 1e-6);
        Assert.Equal(0, strong.Speed!.Value, 1e-6);
        Assert.Equal(1000, weak.MotorForce!.Value, 1e-6);
        Assert.Equal(2000, strong.MotorForce!.Value, 1e-6);
        // The second crate has just come to the third one, which begins to be carried, and the strong one is at its end.
        Assert.InRange(Read(host, "lift-weak").Value!.Value, 1.18, 1.21);
        Assert.Equal(1.55, Read(host, "lift-strong").Value!.Value, 1e-6);

        // What the motor has too much is what the end holds: 2000 N·m on 0.2 m, without the three crates and the fork of 45 kg. It stays the same however long it stands there.
        var end = Read(host, "lift-strong").LoadInNewtons!.Value;
        Assert.InRange(end, 4200, 4320);
        host.Runner.RunTo(host.Level, 11);
        Assert.Equal(end, Read(host, "lift-strong").LoadInNewtons!.Value, 0.5);
    }

    // Nothing can be right here. But it must not end the run, throw the crate away or say numbers that nobody can read.
    [Fact]
    public void AnExactMotorPressesACrateAgainstAWall()
    {
        using var host = new MachineHost();
        host.Do("""
                [{"op": "create_box", "name": "wall", "min": [2, 0, -1], "max": [2.2, 1, 1]}, {"op": "create_box", "name": "floor", "min": [-1, 0.3, -1], "max": [2, 0.4, 1]}]
                """);
        host.Block("ram", 0, 0.5);
        host.Block("crate", 1, 0.5);
        host.Block("arm", 0, 3);
        host.Joint("slider", "push", "ram", null, "\"at\": [0, 0.5, 0], \"axis\": [1, 0, 0], \"speed\": 0.5");
        host.Joint("hinge", "swing", "arm", "ram", "\"at\": [0, 1, 0], \"axis\": [0, 0, 1], \"friction\": 5");
        host.Do("""{"op": "set_loose", "objects": ["crate", "arm"]}""");
        host.Runner.RunTo(host.Level, 4);
        Assert.Null(host.Motion.Message);
        Assert.Equal(2, Read(host, "push").Value!.Value, 1e-9);
        Assert.InRange(Read(host, "push").MostMotorForce!.Value, 1e4, 1e10);
        var crate = host.Motion.Parts.Single(part => part.Id == host.Id("crate"));
        Assert.InRange(crate.Motion.Shift.Length, 0.8, 1.2);
    }

    // ---------------------------------------------------------------------------------------------------------
    // The run itself
    // ---------------------------------------------------------------------------------------------------------

    // A weak lift with crates, a pendulum that hits them, and a weight on a drum.
    private static MachineHost Yard()
    {
        var host = Lift("\"speed\": 0.1, \"strongest\": 2200", 0, 0, 0);
        host.Block("bob", -1.5, 1.9);
        Hinge(host, "pin", "bob", -0.5, 1.9, "\"friction\": 2");
        Loosen(host, "bob");
        host.Block("drum", 5, 5);
        host.Block("weight", 5.1, 3);
        Hinge(host, "axle", "drum", 5, 5, "\"damping\": 0.02");
        Slider(host, "slide", "weight", "[0, 1, 0]", "\"least\": -2");
        host.Joint("cable", "rope", "drum", "weight", "\"at\": [5.1, 5, 0], \"on_at\": [5.1, 3.1, 0], \"tied\": \"on\"");
        Loosen(host, "weight");
        return host;
    }

    private static string Bytes(MachineHost host)
    {
        return string.Join('\n', host.Motion.Parts.Select(part => $"{part.Motion} {part.Speed} {part.Turning}")) + "\n" + string.Join('\n', host.Motion.Joints.OrderBy(joint => joint.Key).Select(joint => joint.Value));
    }

    [Fact]
    public void TheSameRunGivesTheSameBytes_AndStopPutsEverythingBack()
    {
        using var once = Yard();
        var before = once.State();
        var (revision, content) = (once.Level.Revision, once.Level.ContentRevision);
        once.Runner.RunTo(once.Level, 4);
        using var often = Yard();
        for (var step = 1; step <= 480; step++)
        {
            often.Runner.RunTo(often.Level, step * Step);
        }

        // The ids are others, and nothing else.
        Assert.Equal(Bytes(once), Bytes(often));
        Assert.NotEqual(0, once.Value("pin"));
        Assert.Equal(-2, once.Value("slide"), 1e-9);
        once.Runner.Stop(once.Level);
        Assert.Equal(before, once.State());
        Assert.Equal((revision, content), (once.Level.Revision, once.Level.ContentRevision));
        Assert.Equal(0, once.Value("pin"));
        Assert.Null(Read(once, "pin").LoadInNewtons);
        once.Runner.RunTo(once.Level, 4);
        Assert.Equal(Bytes(once), Bytes(often));
    }

    [Fact]
    public void OtherModulesGoOnInTheMiddle()
    {
        using var same = Yard();
        same.Runner.RunTo(same.Level, 4);
        using var host = Yard();
        host.Runner.RunTo(host.Level, 0.4);
        var before = Read(host, "slide");
        Assert.NotEqual(0, before.Speed);
        using var after = new MachineHost(host);
        Assert.Equal(before.Value!.Value, after.Value("slide"), 12);
        Assert.Equal(before.Speed!.Value, Read(after, "slide").Speed!.Value, 12);
        Assert.Equal(before.LoadInNewtons, Read(after, "slide").LoadInNewtons);
        Assert.Equal(Read(host, "lift").MostMotorForce, Read(after, "lift").MostMotorForce);
        after.Runner.RunTo(after.Level, 4);
        Assert.Equal(same.Value("slide"), after.Value("slide"), 1e-9);
        Assert.Equal(same.Value("lift"), after.Value("lift"), 1e-2);
    }

    [Fact]
    public void AMotorCanGetALimitWhileItRuns()
    {
        using var host = new MachineHost();
        host.Block("arm", 1, 0);
        Hinge(host, "motor", "arm", 0, 0, "\"speed\": 60");
        host.Runner.RunTo(host.Level, 1);
        Assert.Null(Read(host, "motor").MotorForce);
        // It goes on from the speed that it had, and strong enough to keep it.
        host.Do("""{"op": "set_motor", "joint": "motor", "strongest": 1000}""");
        host.Runner.RunTo(host.Level, 2);
        Assert.Equal(720, host.Value("motor"), 1e-3);
        Assert.Equal(1000, Read(host, "motor").Strongest);
        // Without a motor nothing in it has a weight any more.
        host.Do("""{"op": "set_motor", "joint": "motor"}""");
        Assert.Null(Read(host, "motor").LoadInNewtons);
        Assert.False(Read(host, "motor").FeelsWeight);
        Assert.False(host.Motion.Parts[0].FeelsWeight);
        host.Do("""[{"op": "set_motor", "joint": "motor", "speed": 60}, {"op": "set_motor", "joint": "motor", "strongest": 0}]""");
        host.Runner.RunTo(host.Level, 3);
        Assert.Null(Read(host, "motor").MotorForce);
        Assert.Equal(60, Read(host, "motor").Speed!.Value, 1e-9);
    }

    [Fact]
    public void AProgramSetsTheSpeedOfAWeakMotorAndNotItsStrength()
    {
        using var host = Lift("\"speed\": 0, \"strongest\": 2000");
        host.Runner.RunTo(host.Level, 1);
        Assert.Equal(0, host.Value("lift"), 1e-12);
        host.Machines.SetSpeed(host.Level, host.Id("lift"), 0.3);
        // 38 N are left to make 200 kg faster, so it does not jump to its new speed.
        host.Runner.RunTo(host.Level, 2);
        Assert.Equal((2000 - Plate * Gravity) / Plate, Read(host, "lift").Speed!.Value, 1e-6);
        Assert.Equal(2000, Read(host, "lift").MotorForce!.Value, 1e-6);
        host.Runner.RunTo(host.Level, 4);
        Assert.Equal(0.3, Read(host, "lift").Speed!.Value, 1e-9);
        Assert.Equal(Plate * Gravity, Read(host, "lift").MotorForce!.Value, 1e-3);
        host.Machines.SetSpeed(host.Level, host.Id("lift"), null);
        host.Runner.RunTo(host.Level, 5);
        Assert.Equal(0, Read(host, "lift").Speed!.Value, 1e-9);
    }

    [Fact]
    public void AHandStopsWhatSwings()
    {
        using var host = new MachineHost();
        host.Block("bob", 1, 0);
        Hinge(host, "pin", "bob", 0, 0);
        Loosen(host, "bob");
        host.Runner.RunTo(host.Level, 0.3);
        Assert.True(host.Machines.Drive(host.Level, host.Id("pin"), -90).Arrived);
        host.Runner.RunTo(host.Level, 2);
        Assert.Equal(-90, host.Value("pin"), 1e-9);
    }

    [Fact]
    public void AnExactMotorStillPausesAtALimit()
    {
        using var host = new MachineHost();
        host.Block("arm", 1, 0);
        Hinge(host, "motor", "arm", 0, 0, "\"speed\": 10, \"most\": 30");
        Loosen(host, "arm");
        var error = Assert.Throws<LevelEditException>(() => host.Runner.RunTo(host.Level, 1));
        Assert.Contains("motor is at its limit of 30°", error.Message);
        Assert.Equal(30, host.Value("motor"), 0.2);
    }

    [Fact]
    public void OnlyAMarkOrALimitGivesAMachineItsWeight()
    {
        using var host = new MachineHost();
        host.Block("arm", 1, 0);
        host.Block("hand", 2, 0);
        Hinge(host, "shoulder", "arm", 0, 0, "\"speed\": 5");
        Hinge(host, "elbow", "hand", 1, 0, on: "arm");
        host.Runner.RunTo(host.Level, 2);
        Assert.Equal(0, host.Value("elbow"), 1e-9);
        Assert.Null(Read(host, "shoulder").MotorForce);
        host.Runner.Stop(host.Level);
        Loosen(host, "arm");
        host.Runner.RunTo(host.Level, 2);
        Assert.NotEqual(0, host.Value("elbow"), 1e-3);
        Assert.Equal(60, host.Value("shoulder"), 9);
        Assert.NotNull(Read(host, "shoulder").MotorForce);
    }

    [Fact]
    public void WhatHasNoInsideIsNamed()
    {
        using var host = new MachineHost();
        host.Block("open", 1, 0);
        Hinge(host, "pin", "open", 0, 0);
        host.Do("""{"op": "delete_faces", "object": "open", "faces": ["up"]}""");
        Assert.Empty(host.Machines.Inspect(host.Level).Problems);
        Loosen(host, "open");
        Assert.Equal("no_weight", Assert.Single(host.Machines.Inspect(host.Level).Problems).Code);
        host.Runner.RunTo(host.Level, 1);
        Assert.True(double.IsFinite(host.Value("pin")));
    }

    [Fact]
    public void TheMassOfABlockIsWhatItsFacesEnclose()
    {
        using var host = new MachineHost();
        host.Do("""
                [{"op": "create_cylinder", "name": "round", "min": [-0.5, 1, 2], "max": [0.5, 2, 5], "axis": "z", "sides": 32},
                 {"op": "create_wedge", "name": "wedge", "min": [0, 0, 0], "max": [1, 2, 3], "rises": "east"}]
                """);
        var matter = host.Packet.GetSingleton<IMatter>();
        Mass Of(string name)
        {
            return matter.PiecesOf(host.Level, host.Find(name)).Select(matter.MassOf).Aggregate(Mass.None, (sum, piece) => sum + piece);
        }

        // A regular prism with 32 sides and its corners 0.5 m from the axis.
        var round = Of("round");
        var area = 16 * 0.25 * Math.Sin(Math.Tau / 32);
        Assert.Equal(area * 3 * 1000, round.Kilograms, 1e-3);
        Assert.Equal((0, 1.5, 3.5), (Math.Round(round.Middle.X, 6), Math.Round(round.Middle.Y, 6), Math.Round(round.Middle.Z, 6)));
        Assert.Equal(round.Kilograms * 0.25 / 6 * (2 + Math.Cos(Math.Tau / 32)), round.Inertia.ZZ, 1e-2);
        var wedge = Of("wedge");
        Assert.Equal(3000, wedge.Kilograms, 1e-3);
        Assert.Equal(1.5, wedge.Middle.Z, 1e-6);
        Assert.Equal(2 / 3.0, wedge.Middle.Y, 1e-6);
        Assert.Equal(3000 * (4 / 18.0 + 9 / 12.0), wedge.Inertia.XX, 1e-2);
    }

    [Theory]
    [InlineData("""{"op": "create_joint", "kind": "hinge", "part": "a", "at": [0,0,0], "axis": [0,0,1], "strongest": 5}""", "missing_parameter")]
    [InlineData("""{"op": "create_joint", "kind": "fixed", "part": "a", "friction": 5}""", "wrong_kind")]
    [InlineData("""{"op": "set_motor", "joint": "pin", "speed": 5, "strongest": -1}""", "out_of_range")]
    [InlineData("""{"op": "set_motor", "joint": "pin", "strongest": 1}""", "missing_parameter")]
    [InlineData("""{"op": "set_joint", "joint": "pin", "damping": -1}""", "out_of_range")]
    public void AWrongForceSaysWhatIsWrong(string json, string code)
    {
        using var host = new MachineHost();
        host.Block("a", 0, 0);
        Hinge(host, "pin", "a", 0, 0);
        Assert.Equal(code, host.Fail(json).Code);
    }

    [Fact]
    public void AnOldLevelStaysTheSameFile()
    {
        using var host = new MachineHost();
        host.Block("a", 0, 0);
        Hinge(host, "pin", "a", 0, 0, "\"speed\": 5");
        Assert.True(host.Level.Registry.TryGet<Motor>(host.Find("pin"), out var motor));
        Assert.DoesNotContain("trongest", LevelJson.Serialize(motor));
        host.Do("""[{"op": "set_motor", "joint": "pin", "strongest": 7}, {"op": "set_motor", "joint": "pin", "speed": 6}, {"op": "set_joint", "joint": "pin", "friction": 2}]""");
        host.Level.Registry.TryGet(host.Find("pin"), out motor);
        Assert.Equal(new Motor(6, 7), motor);
        host.Do("""{"op": "set_joint", "joint": "pin", "friction": 0}""");
        Assert.False(host.Level.Registry.Has<JointResistance>(host.Find("pin")));
    }
}
