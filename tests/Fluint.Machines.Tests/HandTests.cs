//
// HandTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Machines.Tests;

/// <summary>A hand takes, pulls and throws what runs, and time goes on meanwhile.</summary>
public sealed class HandTests(ITestOutputHelper output)
{
    private const double Picture = 1 / 60.0;

    private static MachineHost Ground(string more = "")
    {
        var host = new MachineHost();
        host.Do($$"""[{"op": "create_box", "name": "ground", "min": [-50, -1, -50], "max": [50, 0, 50]}{{more}}]""");
        return host;
    }

    private static void Crate(MachineHost host)
    {
        host.Do("""[{"op": "create_box", "name": "crate", "min": [-0.25, 0, -0.25], "max": [0.25, 0.5, 0.25]}, {"op": "set_loose", "objects": ["crate"]}]""");
        host.Runner.RunTo(host.Level, 0.5);
    }

    // A wheel of 1 m around the origin that turns about z.
    private static MachineHost Wheel(string more = "", string also = "")
    {
        var host = new MachineHost();
        host.Do($$"""
            [{"op": "create_cylinder", "name": "wheel", "min": [-1, -1, 0], "max": [1, 1, 0.2], "axis": "z", "sides": 32},
             {"op": "create_joint", "kind": "hinge", "name": "turn", "part": "wheel", "at": [0, 0, 0], "axis": [0, 0, 1]{{more}}},
             {"op": "create_box", "name": "far", "min": [40, 0, 40], "max": [41, 1, 41]}, {"op": "set_loose", "objects": ["far"]}{{also}}]
            """);
        return host;
    }

    private static MovingPart Part(MachineHost host, string name)
    {
        return host.Motion.PartOf(host.Find(name))!;
    }

    private static double SpeedOf(MachineHost host, string joint)
    {
        return host.Machines.Read(host.Level, host.Id(joint)).Speed!.Value;
    }

    private static void Step(MachineHost host, double seconds)
    {
        host.Runner.RunTo(host.Level, host.Motion.Time + seconds);
    }

    private static void Flick(MachineHost host, string name, Vector3 from, Vector3 speed, int pictures)
    {
        for (var i = 1; i <= pictures; i++)
        {
            Assert.True(host.Hand.Hold(host.Level, host.Mover(name), from, from + speed * (float)(i * Picture)));
            Step(host, Picture);
        }

        host.Hand.LetGo(host.Level, speed);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Loose things
    // ---------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(10)]
    public void AThingLeavesAsFastAsTheHand(double speed)
    {
        foreach (var pictures in (int[])[5, 9])
        {
            using var host = Ground();
            Crate(host);
            var way = new Vector3((float)(speed / Math.Sqrt(2)), (float)(speed / Math.Sqrt(2)), 0);
            Flick(host, "crate", new Vector3(0, 0.25f, 0), way, pictures);
            var before = Part(host, "crate").Speed.Length;
            Step(host, LevelMotion.TimeStep);
            var part = Part(host, "crate");
            output.WriteLine($"mouse {speed} m/s for {pictures * 1000 / 60} ms: {before:0.00} m/s while it is held, leaves with {part.Speed.Length:0.00} m/s, turning {part.Turning.Length:0.00} rad/s");
            Assert.Equal(speed, part.Speed.Length, speed * 0.02 + 0.06); // Its weight has worked for one step.
        }
    }

    [Fact]
    public void AHandThatRestedThrowsNothing()
    {
        using var host = Ground();
        Crate(host);
        var (from, to) = (new Vector3(0, 0.25f, 0), new Vector3(0, 1.5f, 0));
        for (var i = 0; i < 60; i++)
        {
            host.Hand.Hold(host.Level, host.Mover("crate"), from, to);
            Step(host, Picture);
        }

        host.Hand.LetGo(host.Level, Vector3.Zero);
        Step(host, LevelMotion.TimeStep);
        Assert.InRange(Part(host, "crate").Speed.Length, 0, 0.1);
        Step(host, 2);
        Assert.InRange(Math.Abs(Part(host, "crate").Middle.X), 0, 0.05);
    }

    [Fact]
    public void OffTheMiddleItSpins_AndThePointHasTheSpeed()
    {
        using var host = Ground();
        host.Do("""[{"op": "create_box", "name": "plank", "min": [-1, 3, -0.1], "max": [1, 3.1, 0.1]}, {"op": "set_loose", "objects": ["plank"]}]""");
        host.Runner.RunTo(host.Level, 0);
        Assert.True(host.Hand.Fling(host.Level, host.Mover("plank"), new Vector3(0.9f, 3.05f, 0), new Vector3(0, 6, 0)));
        Step(host, LevelMotion.TimeStep);
        var part = Part(host, "plank");
        output.WriteLine($"{part.Speed.Y:0.00} m/s, {part.Turning.Length:0.00} rad/s");
        Assert.Equal(6, part.SpeedOf(part.Motion.Moved(new Double3(0.9, 3.05, 0))).Y, 0.15);
        // A thin rod that is hit at 0.9 of its half gets 1 / (1 + 3 · 0.81) of the speed in its middle.
        Assert.Equal(6 / (1 + 3 * 0.81), part.Speed.Y, 0.15);
    }

    [Theory]
    [InlineData(0.1)]
    [InlineData(0.5)]
    public void NothingGoesThroughAThinWall(double size)
    {
        using var host = Ground(""", {"op": "create_box", "name": "wall", "min": [3, 0, -5], "max": [3.05, 6, 5]}""");
        var half = size / 2;
        host.Do(FormattableString.Invariant($$"""[{"op": "create_box", "name": "stone", "min": [{{-half}}, 1, {{-half}}], "max": [{{half}}, {{1 + size}}, {{half}}]}, {"op": "set_loose", "objects": ["stone"]}]"""));
        host.Runner.RunTo(host.Level, 0);
        host.Hand.Fling(host.Level, host.Mover("stone"), new Vector3(0, (float)(1 + half), 0), new Vector3(1000, 0, 0));
        Step(host, LevelMotion.TimeStep);
        Assert.Equal(HandFeel.Fastest, Part(host, "stone").Speed.Length, 0.1);
        for (var i = 0; i < 60; i++)
        {
            Step(host, Picture);
            Assert.True(Part(host, "stone").Middle.X < 3);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Machines without weight
    // ---------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(10)]
    public void AWheelSpinsAsFastAsTheHand_AndComesToRest(double speed)
    {
        using var host = Wheel();
        host.Runner.RunTo(host.Level, 0.1);
        Flick(host, "wheel", new Vector3(0, 0.8f, 0.2f), new Vector3((float)-speed, 0, 0), 5);
        var before = SpeedOf(host, "turn");
        Step(host, LevelMotion.TimeStep);
        var turns = SpeedOf(host, "turn") * Math.Tau / 60;
        // It is turned a little by the time it is let go, so only a part of the speed goes along the rim.
        var way = Math.Atan2(-Part(host, "wheel").Motion.Turned(new Double3(0, 1, 0)).X, Part(host, "wheel").Motion.Turned(new Double3(0, 1, 0)).Y);
        output.WriteLine($"mouse {speed} m/s: the point goes {turns * 0.8:0.00} m/s ({before * Math.Tau / 60 * 0.8:0.00} while it is held), turned by {way * 180 / Math.PI:0}°");
        Assert.InRange(turns * 0.8, speed * Math.Cos(way) * 0.93, speed * 1.001);
        Step(host, 1);
        Assert.InRange(SpeedOf(host, "turn") * Math.Tau / 60, turns * 0.45, turns * 0.56);
        Step(host, 14);
        Assert.Equal(0, SpeedOf(host, "turn"));
        var angle = host.Value("turn");
        Step(host, 1);
        Assert.Equal(angle, host.Value("turn"));
    }

    [Fact]
    public void AMotorLetsGo_AndHasItsSpeedBackAfterASecond()
    {
        using var host = Wheel(""", "speed": 30""");
        host.Runner.RunTo(host.Level, 0.5);
        Assert.Equal(90, host.Value("turn"), 9);
        var held = host.Shown("wheel", new Vector3(0.8f, 0, 0.2f));
        for (var i = 0; i < 60; i++)
        {
            host.Hand.Hold(host.Level, host.Mover("wheel"), held, held);
            Step(host, Picture);
        }

        Assert.Equal(90, host.Value("turn"), 1);
        host.Hand.LetGo(host.Level, new Vector3(6.4f, 0, 0)); // Backwards, with 8 radians per second.
        Step(host, LevelMotion.TimeStep);
        Assert.Equal(-8 * 60 / Math.Tau, SpeedOf(host, "turn"), 0.5);
        var (before, jump) = (SpeedOf(host, "turn"), 0.0);
        for (var i = 0; i < 122; i++)
        {
            Step(host, LevelMotion.TimeStep);
            jump = Math.Max(jump, Math.Abs(SpeedOf(host, "turn") - before));
            before = SpeedOf(host, "turn");
        }

        output.WriteLine($"the largest change in one step is {jump:0.00} turns per minute");
        Assert.InRange(jump, 0, 2);
        Assert.Equal(30, SpeedOf(host, "turn"), 9);
        // From here on it is exact again: nothing adds up.
        var (time, angle) = (host.Motion.Time, host.Value("turn"));
        Step(host, 100);
        Assert.Equal(angle + (host.Motion.Time - time) * 180, host.Value("turn"), 6);
        Assert.Null(host.Motion.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData(""", "speed": -0.1""")]
    public void ASliderStopsAtItsLimit_AndTimeGoesOn(string motor)
    {
        using var host = Wheel();
        host.Block("drawer", 5, 0);
        host.Joint("slider", "rail", "drawer", null, "\"axis\": [1, 0, 0], \"least\": -0.5, \"most\": 1" + motor);
        host.Runner.RunTo(host.Level, 0.1);
        host.Hand.Fling(host.Level, host.Mover("drawer"), host.Shown("drawer").Position, new Vector3(8, 0, 0));
        Step(host, LevelMotion.TimeStep);
        Assert.Equal(8, SpeedOf(host, "rail"), motor.Length > 0 ? 0.1 : 0.05);
        Step(host, 0.4);
        Assert.InRange(host.Value("rail"), 0.95, 1 + 1e-9);
        Step(host, 1);
        Assert.Equal((MotionState.Paused, null), (host.Motion.State, host.Motion.Message));
        Assert.Equal(motor.Length > 0 ? -0.1 : 0, SpeedOf(host, "rail"), 1e-6);
    }

    [Fact]
    public void AnEngineIsGrabbedAndFlung_AndAllOfItGoesAlong()
    {
        using var host = MachineHost.WithEngine();
        var state = host.State();
        host.Runner.RunTo(host.Level, 1);
        var joints = host.Machines.Inspect(host.Level).Joints;
        var motor = joints.First(joint => joint.Motor != null);
        var pin = new Vector3(6, 1.75f, 1.63f);
        var at = host.Shown("crank-pin", pin);
        for (var i = 1; i <= 12; i++)
        {
            Assert.True(host.Hand.Hold(host.Level, host.Mover("crank-pin"), at, at + new Vector3(0.03f * i, 0.03f * i, 0)));
            Step(host, Picture);
            Assert.Equal(1 + i * Picture, host.Motion.Time, 6);
        }

        host.Hand.LetGo(host.Level, new Vector3(4, 4, 0));
        Step(host, LevelMotion.TimeStep);
        output.WriteLine($"{motor.Name}: {SpeedOf(host, motor.Name):0.0} instead of {motor.Motor} turns per minute");
        Assert.NotEqual(motor.Speed!.Value, SpeedOf(host, motor.Name), 1.0);
        for (var i = 0; i < 90; i++)
        {
            Step(host, Picture);
            foreach (var joint in host.Machines.Inspect(host.Level).Joints)
            {
                Assert.True(joint.Value is null or (> -1e6 and < 1e6));
            }
        }

        Assert.Null(host.Motion.Message);
        Assert.Equal(motor.Speed!.Value, SpeedOf(host, motor.Name), 6);
        Assert.Empty(host.Machines.Inspect(host.Level).Problems);
        host.Runner.Stop(host.Level);
        Assert.Equal(state, host.State());
    }

    [Fact]
    public void NearTheAxisAWheelDoesNotTurnFasterThanTenTurns()
    {
        using var host = Wheel();
        host.Runner.RunTo(host.Level, 0.1);
        host.Hand.Fling(host.Level, host.Mover("wheel"), new Vector3(0, 0.01f, 0), new Vector3(20, 0, 0));
        Step(host, LevelMotion.TimeStep);
        Assert.InRange(Math.Abs(SpeedOf(host, "turn")), 590, 600.001);
        // On the axis itself there is nothing to push.
        Assert.True(host.Hand.Fling(host.Level, host.Mover("wheel"), new Vector3(0, 0, 0), new Vector3(20, 0, 0)));
        Step(host, 0.1);
        Assert.Null(host.Motion.Message);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Machines that feel their weight
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void APendulumIsHeldUp_AndThrown()
    {
        using var host = new MachineHost();
        host.Block("bob", 0, -1);
        host.Joint("hinge", "pin", "bob", null, "\"at\": [0, 0, 0], \"axis\": [0, 0, 1]");
        host.Do("""{"op": "set_loose", "objects": ["bob"]}""");
        host.Runner.RunTo(host.Level, 0.1);
        for (var i = 0; i < 120; i++)
        {
            host.Hand.Hold(host.Level, host.Mover("bob"), new Vector3(0, -1, 0), new Vector3(1, 0, 0));
            Step(host, Picture);
        }

        // It hangs a little below the hand, as from a spring.
        Assert.InRange(host.Value("pin"), 88.5, 90);
        Assert.InRange(Math.Abs(SpeedOf(host, "pin")), 0, 0.01);
        host.Hand.LetGo(host.Level, new Vector3(0, 3, 0));
        Step(host, LevelMotion.TimeStep);
        Assert.Equal(3, SpeedOf(host, "pin") * Math.Tau / 60, 0.1);
        // As high as its speed lifts it: v² / 2g, a bit more than an ideal point because a block also turns.
        var most = 0.0;
        for (var i = 0; i < 60; i++)
        {
            Step(host, LevelMotion.TimeStep);
            most = Math.Max(most, host.Shown("bob").Position.Y);
        }

        Assert.Equal(9 / (2 * Mass.Gravity), most, 0.03);
    }

    [Fact]
    public void AnExactMotorWithWeightLetsGoToo_AndComesBack()
    {
        using var host = Wheel(""", "speed": 30""", """, {"op": "set_loose", "objects": ["wheel"]}""");
        host.Runner.RunTo(host.Level, 0.5);
        Assert.True(host.Machines.Read(host.Level, host.Id("turn")).FeelsWeight);
        var held = host.Shown("wheel", new Vector3(0.8f, 0, 0.2f));
        for (var i = 0; i < 30; i++)
        {
            host.Hand.Hold(host.Level, host.Mover("wheel"), held, held);
            Step(host, Picture);
        }

        Assert.InRange(Math.Abs(SpeedOf(host, "turn")), 0, 0.5);
        host.Hand.LetGo(host.Level, new Vector3(4, 0, 0));
        Step(host, LevelMotion.TimeStep);
        Assert.Equal(-5 * 60 / Math.Tau, SpeedOf(host, "turn"), 1);
        Step(host, 1.1);
        Assert.Equal(30, SpeedOf(host, "turn"), 6);
        Assert.Null(host.Motion.Message);
    }

    [Fact]
    public void AWeakMotorIsPulledBackwardsByAHand_AndGoesOn()
    {
        using var host = Wheel(""", "speed": 30, "strongest": 300""");
        host.Runner.RunTo(host.Level, 2);
        host.Hand.Fling(host.Level, host.Mover("wheel"), host.Shown("wheel", new Vector3(0, 0.8f, 0)), -host.Shown("wheel", new Vector3(0.8f, 0, 0)) + 2 * host.Shown("wheel", new Vector3(0, 0, 0)));
        host.Hand.LetGo(host.Level);
        var before = SpeedOf(host, "turn");
        Flick(host, "wheel", host.Shown("wheel", new Vector3(0, 0.8f, 0)), Vector3.Zero, 20);
        Assert.InRange(Math.Abs(SpeedOf(host, "turn")), 0, before / 2);
        Step(host, 6);
        Assert.Equal(30, SpeedOf(host, "turn"), 6);
    }

    [Fact]
    public void ALooseCrateHoldsBackWhatIsPulledAgainstIt()
    {
        // A ram that a hand pulls, a crate, and a wall behind it: the crate is not pressed into the wall.
        using var host = Ground(""", {"op": "create_box", "name": "wall", "min": [2, 0, -1], "max": [3, 2, 1]}""");
        host.Block("ram", 0, 0.12);
        host.Block("crate", 1.4, 0.1);
        host.Joint("slider", "rail", "ram", null, "\"axis\": [1, 0, 0]");
        host.Do("""{"op": "set_loose", "objects": ["ram", "crate"]}""");
        host.Runner.RunTo(host.Level, 0.2);
        for (var i = 0; i < 120; i++)
        {
            host.Hand.Hold(host.Level, host.Mover("ram"), new Vector3(0, 0.12f, 0), new Vector3(4, 0.12f, 0));
            Step(host, Picture);
        }

        var crate = Part(host, "crate").Motion.Moved(new Double3(1.4, 0.1, 0));
        output.WriteLine($"ram at {host.Value("rail"):0.0000} m, crate at {crate.X:0.0000}");
        Assert.InRange(crate.X, 1.88, 1.91);
        Assert.InRange(host.Value("rail"), 1.65, 1.71);
        Assert.Null(host.Motion.Message);
    }

    [Fact]
    public void AMachineWithoutWeightThatIsFlungHitsWhatLiesThere()
    {
        using var host = Ground();
        host.Block("ram", 0, 0.12);
        host.Block("crate", 1.4, 0.1);
        host.Joint("slider", "rail", "ram", null, "\"axis\": [1, 0, 0]");
        host.Do("""{"op": "set_loose", "objects": ["crate"]}""");
        host.Runner.RunTo(host.Level, 0.4);
        host.Hand.Fling(host.Level, host.Mover("ram"), new Vector3(0, 0.12f, 0), new Vector3(8, 0, 0));
        Step(host, 0.25);
        output.WriteLine($"ram at {host.Value("rail"):0.000} m, crate at {Part(host, "crate").Middle.X:0.000} with {Part(host, "crate").Speed.X:0.00} m/s");
        Assert.True(Part(host, "crate").Middle.X > host.Value("rail") + 0.19);
        Assert.True(Part(host, "crate").Speed.X > 5);
    }

    // ---------------------------------------------------------------------------------------------------------
    // What must not change
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void AHandChangesNothingInTheLevel_AndIsGoneAfterStop()
    {
        using var host = Wheel(""", "speed": 30""");
        var (state, revision, steps) = (host.State(), host.Level.Revision, host.Session.History.Undo.Count);
        host.Runner.RunTo(host.Level, 0.2);
        Flick(host, "wheel", new Vector3(0, 0.8f, 0.2f), new Vector3(3, 0, 0), 4);
        Step(host, 0.2);
        host.Hand.Hold(host.Level, host.Mover("wheel"), new Vector3(0, 0.8f, 0.2f), Vector3.Zero);
        host.Runner.Stop(host.Level);
        Assert.Equal((state, revision, steps), (host.State(), host.Level.Revision, host.Session.History.Undo.Count));
        Assert.Null(host.Motion.Hand);
        Assert.False(host.Hand.Hold(host.Level, new MotionId(host.Id("wheel")), default, default));

        // And the next run knows nothing of it.
        host.Runner.RunTo(host.Level, 0.5);
        Assert.Equal(90, host.Value("turn"), 9);
    }

    [Fact]
    public void AnotherVersionOfTheModulesHoldsOn_AndGoesOnWithTheThrow()
    {
        using var host = Wheel(""", "speed": 30""");
        host.Runner.RunTo(host.Level, 0.5);
        var held = host.Shown("wheel", new Vector3(0.8f, 0, 0.2f));
        host.Hand.Hold(host.Level, host.Mover("wheel"), held, held);
        Step(host, 0.5);
        using var next = new MachineHost(host);
        Step(next, 0.5);
        Assert.Equal(90, next.Value("turn"), 1);
        next.Hand.LetGo(next.Level, new Vector3(6.4f, 0, 0));
        Step(next, 0.25);
        var before = SpeedOf(next, "turn");
        using var last = new MachineHost(next);
        Step(last, LevelMotion.TimeStep);
        Assert.InRange(SpeedOf(last, "turn") - before, 0, 2);
        Step(last, 1);
        Assert.Equal(30, SpeedOf(last, "turn"), 9);
    }

    [Fact]
    public void AnotherSpeedOfTheMotorCountsWhileItComesBack()
    {
        using var host = Wheel(""", "speed": 30""");
        host.Runner.RunTo(host.Level, 0.5);
        host.Hand.Fling(host.Level, host.Mover("wheel"), new Vector3(-0.8f, 0, 0), new Vector3(0, 4, 0));
        Step(host, 0.3);
        host.Machines.SetSpeed(host.Level, host.Id("turn"), 60);
        Step(host, 1.1);
        Assert.Equal(60, SpeedOf(host, "turn"), 9);
        host.Do("""{"op": "set_motor", "joint": "turn", "speed": 12}""");
        host.Machines.SetSpeed(host.Level, host.Id("turn"), null);
        Step(host, 1.1);
        Assert.Equal(12, SpeedOf(host, "turn"), 9);
    }
}
