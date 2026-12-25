//
// RunningTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using System.Reflection;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;
using Xunit;

namespace Fluint.Machines.Tests;

/// <summary>What running does to the level, which is nothing, and what somebody who works on the level does to a machine that runs.</summary>
public class RunningTests
{
    private static List<(double, double)> Values(MachineHost host)
    {
        return [.. host.Machines.Inspect(host.Level).Joints.Select(joint => (joint.Value ?? 0, joint.Speed ?? 0))];
    }

    [Fact]
    public void RunningChangesNothingInTheLevel()
    {
        using var host = MachineHost.WithEngine();
        var (state, revision, content, steps) = (host.State(), host.Level.Revision, host.Level.ContentRevision, host.Session.History.Undo.Count);
        host.Runner.RunTo(host.Level, 1);
        host.Machines.Drive(host.Level, host.Id("crank"), 100);
        host.Machines.SetSpeed(host.Level, host.Id("crank"), 7);
        Assert.NotEqual(host.Level.PoseOf(host.Find("piston-crown")), host.Shown("piston-crown"));
        Assert.Equal((state, revision, content, steps), (host.State(), host.Level.Revision, host.Level.ContentRevision, host.Session.History.Undo.Count));
        host.Runner.Stop(host.Level);
        Assert.Equal((MotionState.Stopped, 0, 0), (host.Motion.State, host.Motion.Parts.Count, host.Motion.Joints.Count));
        Assert.Equal(host.Level.PoseOf(host.Find("piston-crown")), host.Shown("piston-crown"));
        Assert.Equal((state, revision), (host.State(), host.Level.Revision));
    }

    [Fact]
    public void TheSameRunGivesTheSameToTheLastDigit()
    {
        using var first = MachineHost.WithEngine();
        first.Runner.RunTo(first.Level, 2.5);
        using var second = MachineHost.WithEngine();
        foreach (var time in new[] { 0.3, 0.31, 1.7, 2.5 })
        {
            second.Runner.RunTo(second.Level, time);
        }

        Assert.Equal(Values(first), Values(second));

        // Going back begins from the start.
        second.Runner.RunTo(second.Level, 3);
        second.Runner.RunTo(second.Level, 2.5);
        Assert.Equal(Values(first), Values(second));
    }

    [Fact]
    public void AStepThatIsMuchTooLongLeavesTheWindowTimeForItself()
    {
        var slow = DispatchProxy.Create<ILevelScripts, SlowScripts>();
        var steps = (SlowScripts)(object)slow;
        using var host = new MachineHost(add: modules => modules.AddInstance(slow));
        host.Runner.Play(host.Level);
        var (held, began) = (TimeSpan.Zero, Stopwatch.GetTimestamp());
        while (steps.Count < 5)
        {
            var (before, at) = (steps.Count, Stopwatch.GetTimestamp());
            host.Runner.Follow(host.Level);
            // Never two of them for one picture.
            Assert.InRange(steps.Count - before, 0, 1);
            held += steps.Count > before ? Stopwatch.GetElapsedTime(at) : TimeSpan.Zero;
            Thread.Sleep(1);
        }

        // There are four breaks between five steps. A step may take 8 ms, and what was beyond that the window gets back.
        var free = Stopwatch.GetElapsedTime(began) - held;
        Assert.True(free > TimeSpan.FromMilliseconds(4 * (SlowScripts.Milliseconds - 8)), $"The window had {free.TotalMilliseconds} ms.");
    }

    /// <summary>Scripts of which each step takes much too long.</summary>
    public class SlowScripts : DispatchProxy
    {
        public const int Milliseconds = 50;

        public int Count
        {
            get;
            private set;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? arguments)
        {
            switch (method?.Name)
            {
                case nameof(IMover.Begin):
                    return Array.Empty<MovingPart>();
                case nameof(IMover.CanMove):
                    return true;
                case nameof(IMover.Step):
                    Thread.Sleep(Milliseconds);
                    Count++;
                    return null;
                default:
                    return null;
            }
        }
    }

    [Fact]
    public void InTimeWithTheClockItGoesThroughTheSameSteps()
    {
        using var host = MachineHost.WithEngine();
        host.Runner.Play(host.Level);
        while (host.Motion.Step < 60)
        {
            Thread.Sleep(7);
            host.Runner.Follow(host.Level);
        }

        host.Runner.Pause(host.Level);
        var (step, values) = (host.Motion.Step, Values(host));
        host.Runner.Follow(host.Level);
        Assert.Equal(step, host.Motion.Step);
        host.Runner.Stop(host.Level);
        host.Runner.RunTo(host.Level, step * LevelMotion.TimeStep);
        Assert.Equal((step, values), (host.Motion.Step, Values(host)), (a, b) => a.Item1 == b.Item1 && a.Item2.SequenceEqual(b.Item2));
    }

    [Fact]
    public void AMachineGoesOnWhenTheModulesAreReplaced()
    {
        using var host = MachineHost.WithEngine();
        host.Runner.RunTo(host.Level, 1.4);
        host.Machines.SetSpeed(host.Level, host.Id("crank"), 90);
        using var after = new MachineHost(host);
        after.Runner.RunTo(after.Level, 2.5);
        var values = Values(after);
        after.Runner.Stop(after.Level);

        after.Runner.RunTo(after.Level, 1.4);
        after.Machines.SetSpeed(after.Level, after.Id("crank"), 90);
        after.Runner.RunTo(after.Level, 2.5);
        Assert.All(values.Zip(Values(after)), pair => Assert.Equal(pair.First.Item1, pair.Second.Item1, 9));
        Assert.Equal(90, after.Machines.Read(after.Level, after.Id("crank")).Speed!.Value, 9);
    }

    [Fact]
    public void AMotorThatIsChangedWhileItRunsCountsAtOnce()
    {
        using var host = MachineHost.WithEngine();
        host.Runner.RunTo(host.Level, 1);
        host.Do("""{"op": "set_motor", "joint": "crank", "speed": -60}""");
        host.Do("""{"op": "create_box", "name": "far away", "min": [50, 0, 0], "max": [51, 1, 1]}""");
        host.Runner.RunTo(host.Level, 1.5);
        Assert.Equal(180, host.Value("crank"), 9);
        Assert.Null(host.Motion.Message);
    }

    [Fact]
    public void APartThatIsChangedWhileItRunsStopsTheMachineAndKeepsTheChange()
    {
        using var host = MachineHost.WithEngine();
        host.Runner.Play(host.Level);
        host.Do("""{"op": "translate", "objects": ["weight"], "by": [0, -0.05, 0]}""");
        host.Runner.Follow(host.Level);
        Assert.Equal(MotionState.Stopped, host.Motion.State);
        Assert.Contains("one of its parts or joints was changed", host.Motion.Message);
        Assert.Equal(1.2f, host.Level.BoundsOf(host.Find("weight-body"))!.Value.Min.Y, 5);
        host.Runner.RunTo(host.Level, 0.5);
        Assert.Null(host.Motion.Message);
    }

    [Fact]
    public void ASpeedFromOutsideIsForgottenByStop()
    {
        using var host = MachineHost.WithEngine();
        host.Runner.RunTo(host.Level, 0.5);
        host.Machines.SetSpeed(host.Level, host.Id("crank"), 120);
        host.Runner.RunTo(host.Level, 1);
        Assert.Equal(180 + 360, host.Value("crank"), 9);
        host.Machines.SetSpeed(host.Level, host.Id("crank"), null);
        host.Runner.RunTo(host.Level, 1.5);
        Assert.Equal(180 + 360 + 180, host.Value("crank"), 9);
        host.Machines.SetSpeed(host.Level, host.Id("crank"), 0);
        host.Runner.Stop(host.Level);
        host.Runner.RunTo(host.Level, 1);
        Assert.Equal(360, host.Value("crank"), 9);
    }

    [Fact]
    public void AHandPullsEverythingAlong()
    {
        using var host = MachineHost.WithEngine();
        var pin = new Vector3(5.824976f, 2.018116f, 1.63f);
        // A quarter of a turn, in small pieces as a mouse does it, and too far out because no hand is exact.
        for (var i = 1; i <= 90; i++)
        {
            var angle = (50 + i) * Math.PI / 180;
            host.Machines.Drag(host.Level, host.Find("crank-pin"), host.Shown("crank-pin", pin), new Vector3((float)(5.6 + 0.4 * Math.Cos(angle)), (float)(1.75 + 0.4 * Math.Sin(angle)), 1.63f));
        }

        Assert.Equal(90, host.Value("crank"), 2);
        Assert.Equal(-90 / 8.0, host.Value("carrier-turn"), 2);
        Assert.Equal(MotionState.Paused, host.Motion.State);

        var refused = host.Machines.Drag(host.Level, host.Find("ring-gear"), default, new Vector3(1, 0, 0));
        Assert.False(refused.Arrived);
        Assert.Contains("does not move, because no joint moves it", refused.Reason);
    }

    [Fact]
    public void APistonGoesOnlyAsFarAsItsCrank()
    {
        using var host = MachineHost.WithEngine();
        var result = host.Machines.Drive(host.Level, host.Id("piston-slide"), 1);
        Assert.False(result.Arrived);
        Assert.Contains("piston-slide cannot go further than", result.Reason);
        // The machine is whole and still moves.
        Assert.True(host.Machines.Drive(host.Level, host.Id("crank"), 30).Arrived);
        Assert.True(host.Machines.Drive(host.Level, host.Id("piston-slide"), 0).Arrived);
    }

    [Fact]
    public void WithoutAMotorItWaitsForAHand_AndWhereNothingCanMoveItSaysSo()
    {
        using var host = new MachineHost();
        Assert.Equal("nothing_moves", Assert.Throws<LevelEditException>(() => host.Runner.Play(host.Level)).Code);
        host.Block("post", 5, 0);
        host.Joint("fixed", "glue", "post", null, "");
        Assert.Contains("leave nothing free", Assert.Throws<LevelEditException>(() => host.Runner.Play(host.Level)).Message);
        Assert.Equal(MotionState.Stopped, host.Motion.State);
        host.Block("wheel", 0, 0);
        host.Joint("hinge", "turn", "wheel", null, "\"at\": [0, 0, 0], \"axis\": [0, 0, 1]");
        host.Runner.Play(host.Level);
        Assert.Equal(MotionState.Playing, host.Motion.State);
        host.Runner.RunTo(host.Level, 2);
        Assert.Equal(0, host.Value("turn"));
        Assert.True(host.Hand.Fling(host.Level, host.Mover("wheel"), new Vector3(0.1f, 0, 0), new Vector3(0, 0.5f, 0)));
        host.Runner.RunTo(host.Level, 2.1);
        Assert.InRange(host.Value("turn"), 25, 29);
        host.Runner.Stop(host.Level);
        // A program can drive it all the same.
        host.Machines.SetSpeed(host.Level, host.Id("turn"), 60);
        host.Runner.RunTo(host.Level, 0.5);
        Assert.Equal(180, host.Value("turn"), 9);
    }
}
