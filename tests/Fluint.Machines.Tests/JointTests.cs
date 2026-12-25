//
// JointTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
using Xunit;

namespace Fluint.Machines.Tests;

/// <summary>Joints in the level: made, changed, copied, undone, saved and deleted like everything else.</summary>
public class JointTests
{
    // A wheel that turns about the origin, with an arm on it that turns about its end.
    private static MachineHost Arm()
    {
        var host = new MachineHost();
        host.Block("wheel", 0, 0);
        host.Block("arm", 1, 0);
        host.Joint("hinge", "turn", "wheel", null, """ "at": [0, 0, 0], "axis": [0, 0, 1], "speed": 60""");
        host.Joint("hinge", "elbow", "arm", "wheel", """ "at": [1, 0, 0], "axis": [0, 0, 1], "speed": -30""");
        return host;
    }

    private static List<string> Problems(MachineHost host)
    {
        return [.. host.Machines.Inspect(host.Level).Problems.Select(problem => $"{problem.Code}: {problem.Message}")];
    }

    [Fact]
    public void AJointIsUndoneAndDoneAgain()
    {
        using var host = Arm();
        var before = host.State();
        host.Do("""{"op": "set_joint", "joint": "turn", "axis": [0, 1, 0], "least": -90, "most": 45}""");
        host.Do("""{"op": "set_motor", "joint": "turn"}""");
        var after = host.State();
        Assert.NotEqual(before, after);
        Assert.True(host.Editor.Undo(host.Session).Ok);
        Assert.True(host.Editor.Undo(host.Session).Ok);
        Assert.Equal(before, host.State());
        Assert.True(host.Editor.Redo(host.Session).Ok);
        Assert.True(host.Editor.Redo(host.Session).Ok);
        Assert.Equal(after, host.State());
        Assert.True(host.Machines.Drive(host.Level, host.Id("turn"), 45).Arrived);
        Assert.False(host.Machines.Drive(host.Level, host.Id("turn"), 46).Arrived);
    }

    [Fact]
    public void WhenBlocksAreJoinedTheirJointsHoldOnToTheNewOne()
    {
        using var host = Arm();
        host.Do("""{"op": "create_box", "name": "hand", "min": [1, -0.1, 0], "max": [3, 0.1, 0.1]}""");
        host.Joint("hinge", "wrist", "hand", "arm", """ "at": [2, 0, 0], "axis": [0, 0, 1]""");
        host.Do("""{"op": "join", "objects": ["hand", "arm"]}""");

        // The elbow was on the arm, which is a part of the hand now. Nothing can turn at the wrist any more.
        Assert.Empty(host.Level.FindByName("wrist"));
        Assert.True(host.Level.Registry.TryGet<Joint>(Assert.Single(host.Level.FindByName("elbow")), out var elbow));
        Assert.Equal(host.Id("hand"), elbow.Part);
        Assert.Empty(Problems(host));
    }

    [Fact]
    public void AMachineIsSavedAtRestAndOpenedAgain()
    {
        using var host = MachineHost.WithEngine();
        var atRest = host.State();
        host.Runner.RunTo(host.Level, 0.4);
        var documents = host.Packet.GetSingleton<ILevelDocuments>();
        documents.Save(host.Level, "engine.level");
        Assert.False(host.Level.IsModified);
        Assert.Equal(0.4, host.Motion.Time, 9);
        var opened = documents.Open("engine.level");
        Assert.Equal(MotionState.Stopped, opened.Motion.State);
        Assert.Equal(atRest, string.Join('\n', opened.Objects().SelectMany(entity => opened.Registry.GetComponents(entity))
            .Select(record => $"{record.EntityId} {record.TypeName} {LevelJson.Serialize(record.Value)}").Order(StringComparer.Ordinal)));
        host.Runner.RunTo(opened, 0.4);
        Assert.Equal(host.Value("piston-slide"), host.Machines.Read(opened, host.Id("piston-slide")).Value!.Value, 12);
    }

    [Fact]
    public void AJointOnTheLevelIsSavedAndOpenedAgain()
    {
        using var host = new MachineHost();
        host.Block("wheel", 0, 0);
        host.Joint("hinge", "turn", "wheel", null, "\"at\": [0, 0, 0], \"axis\": [0, 0, 1]");
        var documents = host.Packet.GetSingleton<ILevelDocuments>();
        documents.Save(host.Level, "wheel.level");
        var opened = documents.Open("wheel.level");
        Assert.True(opened.Registry.TryGet<Joint>(Assert.Single(opened.FindByName("turn")), out var joint));
        Assert.True(joint.On.IsNone);
    }

    [Fact]
    public void ACopyOfAMachineIsAMachineOfItsOwn()
    {
        using var host = MachineHost.WithEngine();
        host.Do("""{"op": "duplicate", "objects": ["machine"], "offset": [0, 0, 10]}""");
        var report = host.Machines.Inspect(host.Level);
        Assert.Empty(report.Problems.Select(problem => problem.Message));
        Assert.Equal((40, 20, 2), (report.Joints.Count, report.Parts, report.Freedom));
        host.Machines.SetSpeed(host.Level, host.Id("crank"), 120);
        host.Runner.RunTo(host.Level, 1.1);
        var pistons = host.Machines.Inspect(host.Level).Joints.Where(joint => joint.Name.StartsWith("piston-slide", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, pistons.Count);
        Assert.NotEqual(pistons[0].Value!.Value, pistons[1].Value!.Value, 3);
    }

    [Theory]
    [InlineData("""{"op": "rotate", "objects": ["machine"], "axis": "x", "degrees": 37, "pivot": [1, 2, 3]}""", 1)]
    [InlineData("""{"op": "translate", "objects": ["machine"], "by": [3, 1, -2]}""", 1)]
    [InlineData("""{"op": "scale", "objects": ["machine"], "factor": [2, 2, 2], "pivot": [0, 0, 0]}""", 2)]
    [InlineData("""{"op": "scale", "objects": ["machine"], "factor": [-1, 1, 1], "pivot": [0, 0, 0]}""", 1)]
    public void AMachineRunsTheSameWhereverItIsPut(string change, double size)
    {
        using var host = MachineHost.WithEngine();
        host.Runner.RunTo(host.Level, 0.7);
        var before = host.Machines.Inspect(host.Level).Joints.Where(joint => joint.Value != null).ToList();
        host.Runner.Stop(host.Level);
        host.Do(change);
        Assert.Empty(Problems(host));
        host.Runner.RunTo(host.Level, 0.7);
        foreach (var joint in before)
        {
            Assert.Equal(joint.Value!.Value * (joint.Kind == JointKind.Slider ? size : 1), host.Value(joint.Name), joint.Kind == JointKind.Slider ? 2e-5 : 2e-3);
        }
    }

    [Fact]
    public void JointsGoWithTheirParts()
    {
        using var host = Arm();
        var before = host.State();
        host.Do("""{"op": "delete", "objects": ["arm"]}""");
        Assert.Empty(host.Level.FindByName("elbow"));
        Assert.True(host.Editor.Undo(host.Session).Ok);
        Assert.Equal(before, host.State());

        // What the arm turned on is gone, so its joint would hold on to nothing.
        var result = host.Do("""{"op": "delete", "objects": ["wheel"]}""");
        Assert.Empty(host.Machines.Inspect(host.Level).Joints);
        Assert.Contains(result.Warnings, warning => warning.Contains("elbow", StringComparison.Ordinal));
        Assert.True(host.Editor.Undo(host.Session).Ok);
        Assert.Equal(before, host.State());
    }

    [Fact]
    public void AGroupThatIsTakenApartIsNoPartAnyMore()
    {
        using var host = Arm();
        host.Do("""{"op": "group", "name": "both", "objects": ["wheel"]}""");
        host.Do("""{"op": "set_joint", "joint": "turn", "part": "both"}""");
        host.Do("""{"op": "set_joint", "joint": "elbow", "on": "both"}""");
        Assert.Empty(Problems(host));
        var before = host.State();
        var result = host.Do("""{"op": "ungroup", "groups": ["both"]}""");
        Assert.Equal(2, result.Warnings.Count);
        Assert.Empty(host.Machines.Inspect(host.Level).Joints);
        Assert.Single(host.Level.FindByName("wheel"));
        Assert.True(host.Editor.Undo(host.Session).Ok);
        Assert.Equal(before, host.State());
    }

    [Fact]
    public void AJointWhosePartIsGoneSaysSo()
    {
        using var host = Arm();
        // Two people can do this in a shared level: one deletes what the other one joins.
        host.Editor.Edit(host.Session, "break", context =>
        {
            context.Document.Registry.TryGet<Joint>(host.Find("elbow"), out var joint);
            context.Set(host.Find("elbow"), joint with { On = new StableId(12345, 678) });
        });
        Assert.Contains(Problems(host), problem => problem.StartsWith("missing_part: elbow joins something that is not there any more: what arm moved on is gone", StringComparison.Ordinal));
        host.Runner.RunTo(host.Level, 0.5);
        Assert.Equal(180, host.Value("turn"), 9);
        host.Do("""{"op": "set_joint", "joint": "elbow", "on": "wheel"}""");
        Assert.Empty(Problems(host));
    }

    [Fact]
    public void RoundEdgesHolesAndRoundEndsAreFound()
    {
        using var host = MachineHost.WithEngine();
        var edges = host.Packet.GetSingleton<IRoundEdges>();
        List<RoundEdge> Of(string name)
        {
            return [.. host.Level.PiecesOf(host.Find(name)).SelectMany(piece => edges.Of(piece.Solid!, piece.Pose))];
        }

        // Both ends of the pin, and the two round ends of the rod on both of its sides.
        Assert.All(Of("crank-pin"), edge => Assert.Equal((true, false), (edge.IsWhole, edge.IsHole)));
        Assert.Equal(2, Of("crank-pin").Count);
        var rod = Of("rod-body");
        Assert.Equal(4, rod.Count);
        Assert.All(rod, edge => Assert.Equal((false, false), (edge.IsWhole, edge.IsHole)));
        Assert.Equal(5.825, rod[0].Center.X, 3);
        Assert.Equal(0.11, rod[0].Radius, 3);
        Assert.Equal(4.6553, rod[^1].Center.X, 3);
        Assert.Empty(Of("piston-crown").Where(edge => edge.Radius < 0.01));
    }

    [Fact]
    public void GearsThatDoNotFitAreNamed()
    {
        using var host = MachineHost.WithEngine();
        host.Do("""{"op": "set_joint", "joint": "pinion-gear", "teeth": 21}""");
        Assert.Contains("gear_teeth: pinion-20 has 20 teeth, but pinion-gear counts with 21.", Problems(host));
        Assert.True(host.Editor.Undo(host.Session).Ok);
        host.Do("""{"op": "translate", "objects": ["crankshaft"], "by": [-0.1, 0, 0]}""");
        Assert.Contains(Problems(host), problem => problem.StartsWith("gears_apart: The middles of pinion-20 and gear-40 are", StringComparison.Ordinal));
    }

    [Fact]
    public void OnlyTheEndOfAGearThatIsMovedMoves()
    {
        using var host = MachineHost.WithEngine();
        GearPair Of()
        {
            Assert.True(host.Level.Registry.TryGet<GearPair>(host.Find("pinion-gear"), out var gears));
            return gears;
        }

        var before = Of();
        host.Do("""{"op": "translate", "objects": ["machine"], "by": [2, 0, 0]}""");
        Assert.Equal(before.Other, Of().Other);
        host.Do("""{"op": "translate", "objects": ["crankshaft"], "by": [-0.1, 0, 0]}""");
        Assert.NotEqual(before.Other, Of().Other);
    }

    [Fact]
    public void ThreeGearsInACircleCannotTurn()
    {
        using var host = new MachineHost();
        foreach (var (name, x, y) in new[] { ("a", 0.0, 0.0), ("b", 1.0, 0.0), ("c", 0.5, 0.8660254) })
        {
            host.Block(name, x, y);
            host.Joint("hinge", $"turn-{name}", name, null, FormattableString.Invariant($"\"at\": [{x}, {y}, 0], \"axis\": [0, 0, 1]"));
        }

        host.Do("""{"op": "set_motor", "joint": "turn-a", "speed": 10}""");
        host.Joint("gears", "ab", "a", "b", "\"teeth\": 20, \"on_teeth\": 20");
        host.Joint("gears", "bc", "b", "c", "\"teeth\": 20, \"on_teeth\": 20");
        Assert.Empty(Problems(host));
        host.Joint("gears", "ca", "c", "a", "\"teeth\": 20, \"on_teeth\": 20");
        var problem = Assert.Single(host.Machines.Inspect(host.Level).Problems);
        Assert.Equal("locked", problem.Code);
        Assert.Contains("cannot move: these 6 joints hold each other", problem.Message);
        var error = Assert.Throws<LevelEditException>(() => host.Runner.Play(host.Level));
        Assert.Equal("locked", error.Code);
        Assert.Equal(MotionState.Stopped, host.Motion.State);
    }

    // A crank of 1 m, a rod of 3 m, and a block that slides along x, with the crank turned to an angle in the level itself.
    private static void Crank(MachineHost host, double degrees, string motor = "", string slider = "", string name = "")
    {
        var (sin, cos) = Math.SinCos(degrees * Math.PI / 180);
        var far = cos + Math.Sqrt(9 - sin * sin);
        host.Block(name + "wheel", 0, 0);
        host.Block(name + "rod", cos, sin);
        host.Block(name + "block", far, 0);
        host.Joint("hinge", name + "turn", name + "wheel", null, $"\"at\": [0, 0, 0], \"axis\": [0, 0, 1]{motor}");
        host.Joint("hinge", name + "big", name + "rod", name + "wheel", FormattableString.Invariant($"\"at\": [{cos}, {sin}, 0], \"axis\": [0, 0, 1]"));
        host.Joint("hinge", name + "small", name + "rod", name + "block", FormattableString.Invariant($"\"at\": [{far}, 0, 0], \"axis\": [0, 0, 1]"));
        host.Joint("slider", name + "slide", name + "block", null, FormattableString.Invariant($"\"at\": [{far}, 0, 0], \"axis\": [1, 0, 0]{slider}"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(180)]
    [InlineData(40)]
    public void AJointAtItsTurningPointIsNotLocked(double degrees)
    {
        using var host = new MachineHost();
        Crank(host, degrees);
        var before = host.State();
        var report = host.Machines.Inspect(host.Level);
        Assert.Empty(report.Problems);
        Assert.Equal(1, report.Freedom);
        Assert.Equal((before, 0, 0), (host.State(), host.Value("turn"), host.Value("slide")));

        // It has no motor and feels no weight, and may play all the same.
        host.Runner.Play(host.Level);
        Assert.Equal(MotionState.Playing, host.Motion.State);
    }

    [Fact]
    public void LookingAtAMachineThatRunsChangesNothing()
    {
        using var looked = new MachineHost();
        using var other = new MachineHost();
        foreach (var host in new[] { looked, other })
        {
            Crank(host, 0, ", \"speed\": 60");
            host.Runner.RunTo(host.Level, 0.5);
        }

        // Half a turn from the start it is at the other turning point.
        Assert.Equal(180, looked.Value("turn"), 6);
        Assert.Empty(looked.Machines.Inspect(looked.Level).Problems);
        foreach (var joint in new[] { "turn", "big", "small", "slide" })
        {
            Assert.Equal(other.Value(joint), looked.Value(joint));
        }

        looked.Runner.RunTo(looked.Level, 2.3);
        other.Runner.RunTo(other.Level, 2.3);
        foreach (var joint in new[] { "turn", "big", "small", "slide" })
        {
            Assert.Equal(other.Value(joint), looked.Value(joint));
        }
    }

    [Fact]
    public void WhatIsReallyHeldIsNamed_AlsoWhereItWouldBeAtATurningPoint()
    {
        using var host = new MachineHost();
        Crank(host, 0);
        host.Joint("fixed", "bolt", "block", null, "");
        var problem = Assert.Single(host.Machines.Inspect(host.Level).Problems);
        Assert.Equal("locked", problem.Code);
        Assert.StartsWith("slide cannot move", problem.Message);
    }

    [Fact]
    public void AMotorOnAJointAtItsTurningPointSaysSo()
    {
        using var host = new MachineHost();
        Crank(host, 0, slider: ", \"speed\": -0.5");
        Assert.Empty(Problems(host));
        var error = Assert.Throws<LevelEditException>(() => host.Runner.Play(host.Level));
        Assert.Equal("stuck", error.Code);
        Assert.Contains("slide is at its turning point", error.Message);
    }

    [Fact]
    public void AMachineWithAHeldPartAndATurningPointNamesOnlyTheHeldPart()
    {
        using var host = new MachineHost();
        Crank(host, 0);
        foreach (var (name, x, y) in new[] { ("a", 0.0, 5.0), ("b", 1.0, 5.0), ("c", 0.5, 5.8660254) })
        {
            host.Block(name, x, y);
            host.Joint("hinge", $"turn-{name}", name, "wheel", FormattableString.Invariant($"\"at\": [{x}, {y}, 0], \"axis\": [0, 0, 1]"));
        }

        host.Joint("gears", "ab", "a", "b", "\"teeth\": 20, \"on_teeth\": 20");
        host.Joint("gears", "bc", "b", "c", "\"teeth\": 20, \"on_teeth\": 20");
        host.Joint("gears", "ca", "c", "a", "\"teeth\": 20, \"on_teeth\": 20");
        var problem = Assert.Single(host.Machines.Inspect(host.Level).Problems);
        Assert.Contains("these 6 joints hold each other", problem.Message);
        Assert.DoesNotContain("slide", problem.Message);
    }

    [Fact]
    public void TheNameOfThePartIsEnough_AndTheAnswerSaysWhatWasFound()
    {
        using var host = new MachineHost();
        host.Do("""[{"op": "create_box", "name": "post", "min": [-0.2, -1, -0.5], "max": [0.2, 0.2, 0]}, {"op": "create_cylinder", "name": "disc", "min": [-0.5, -0.5, 0], "max": [0.5, 0.5, 0.2], "axis": "z", "sides": 32}]""");
        var result = host.Do("""{"op": "create_joint", "part": "disc", "name": "turn", "speed": 30}""");
        Assert.Contains("disc turns on post, at [0, 0, ", Assert.Single(result.Warnings));
        var joint = host.Level.Registry.Get<Joint>(host.Level.FindByName("turn").Single());
        Assert.Equal((JointKind.Hinge, "post"), (joint.Kind, host.Level.Registry.TryGetEntity(joint.On, out var on) ? host.Level.NameOf(on) : ""));
        host.Runner.RunTo(host.Level, 0.5);
        Assert.Equal(90, Math.Abs(host.Value("turn")), 6);

        // It turns already, so a second one has to be said in full.
        host.Runner.Stop(host.Level);
        var again = host.Packet.GetSingleton<ILevelEditor>().ExecuteJson(host.Session, """{"op": "create_joint", "part": "disc"}""");
        Assert.Equal("has_joint", again.Error!.Code);
        Assert.Contains("turn already moves disc", again.Error.Message);
    }

    [Fact]
    public void OnTwoThingsThatMove_ItAsksInsteadOfGuessing()
    {
        using var host = new MachineHost();
        host.Do("""
                [{"op": "create_cylinder", "name": "left", "min": [-0.3, 2.7, 0], "max": [0.3, 3.3, 0.2], "axis": "z", "sides": 32},
                 {"op": "create_cylinder", "name": "right", "min": [1.7, 2.7, 0], "max": [2.3, 3.3, 0.2], "axis": "z", "sides": 32},
                 {"op": "create_box", "name": "rod", "min": [-0.1, 2.9, 0.2], "max": [2.1, 3.1, 0.3]},
                 {"op": "create_joint", "kind": "hinge", "part": "left", "at": [0, 3, 0], "axis": [0, 0, 1]},
                 {"op": "create_joint", "kind": "hinge", "part": "right", "at": [2, 3, 0], "axis": [0, 0, 1]}]
                """);
        var error = host.Fail("""{"op": "create_joint", "part": "rod"}""");
        Assert.Equal("unclear", error.Code);
        Assert.Contains("left", error.Message);
        Assert.Contains("right", error.Message);
        Assert.Equal(2, host.Machines.Inspect(host.Level).Joints.Count);
    }

    [Fact]
    public void TwoMotorsAgainstEachOtherAreNamed()
    {
        using var host = MachineHost.WithEngine();
        host.Do("""{"op": "set_motor", "joint": "gear-shaft-turn", "speed": 60}""");
        var error = Assert.Throws<LevelEditException>(() => host.Runner.Play(host.Level));
        Assert.Contains("crank and gear-shaft-turn work against each other through pinion-gear", error.Message);
        // The right speed is no contradiction, and the machine runs as with one.
        host.Do("""{"op": "set_motor", "joint": "gear-shaft-turn", "speed": -30}""");
        host.Runner.RunTo(host.Level, 1);
        Assert.Equal(-45, host.Value("carrier-turn"), 9);
    }

    [Theory]
    [InlineData("""{"op": "create_joint", "kind": "hinge", "part": "arm", "on": "arm", "at": [0,0,0], "axis": [0,0,1]}""", "same_part")]
    [InlineData("""{"op": "create_joint", "kind": "hinge", "part": "arm", "on": "wheel"}""", "no_axis")]
    [InlineData("""{"op": "create_joint", "kind": "slider", "part": "arm", "on": "wheel"}""", "missing_parameter")]
    [InlineData("""{"op": "create_joint", "kind": "hinge", "part": "turn", "at": [0,0,0], "axis": [0,0,1]}""", "not_a_part")]
    [InlineData("""{"op": "create_joint", "kind": "gears", "part": "arm", "on": "wheel"}""", "missing_parameter")]
    [InlineData("""{"op": "create_joint", "kind": "fixed", "part": "arm", "on": "wheel", "speed": 3}""", "no_motor_here")]
    [InlineData("""{"op": "create_joint", "kind": "hinge", "part": "arm", "at": [0,0,0], "axis": [0,0,0]}""", "invalid_axis")]
    [InlineData("""{"op": "set_joint", "joint": "turn", "least": 5}""", "out_of_range")]
    [InlineData("""{"op": "set_joint", "joint": "turn", "teeth": 5}""", "wrong_kind")]
    [InlineData("""{"op": "set_joint", "joint": "wheel", "least": -5}""", "not_a_joint")]
    public void AWrongRequestSaysWhatIsWrong(string json, string code)
    {
        using var host = Arm();
        var before = host.State();
        Assert.Equal(code, host.Fail(json).Code);
        Assert.Equal(before, host.State());
    }

    [Fact]
    public void AHingeFindsTheHoleAndItsPin()
    {
        using var host = MachineHost.WithEngine();
        host.Do("""{"op": "delete", "objects": ["big-end"]}""");
        host.Do("""{"op": "create_joint", "kind": "hinge", "name": "big-end", "part": "connecting-rod", "on": "crankshaft"}""");
        Assert.Empty(Problems(host));
        host.Runner.RunTo(host.Level, 3.21);
    }
}
