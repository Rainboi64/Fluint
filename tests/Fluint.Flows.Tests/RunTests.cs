//
// RunTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using System.Runtime.CompilerServices;
using Fluint.Layer;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Threading;
using Fluint.Tasks.Base;
using Xunit;

namespace Fluint.Flows.Tests;

/// <summary>What a run does to the level, and what happens when something goes wrong.</summary>
public class RunTests
{
    private const string Walk = """
        {"fluint_flow":1,"beat":0.01}
        {"name":"all","box":"find","to":{"out":["go"]}}
        {"name":"go","box":"forward","to":{"out":["move"]}}
        {"name":"move","box":"move"}
        {"name":"clock","box":"clock","set":{"seconds":0.03},"to":{"out":["cell.when"]}}
        {"name":"cell","box":"pattern","to":{"out":["put"]}}
        {"name":"put","box":"place","set":{"up":5,"needs_room":false,"material":"glass"}}
        """;

    private static readonly string WalkOnGrid = Walk.Replace("0.01}", """0.01,"grid":{"size":[4,1,4],"layers":{"a":"small"}}}""");

    [Fact]
    public void AWholeRunIsOneUndoStep()
    {
        using var host = new FlowHost();
        DeterminismTests.Fill(host, 25);
        var before = host.State();
        var steps = host.Session.History.Undo.Count;
        host.Start(WalkOnGrid);
        var status = host.Step(7);
        Assert.Equal((3, 0), (status.Made, status.Removed));
        Assert.Equal(before, host.State()); // Without a main loop nobody would see a preview.
        host.Runner.Stop(host.Level);
        var after = host.State();
        Assert.NotEqual(before, after);
        Assert.Equal(steps + 1, host.Session.History.Undo.Count);
        Assert.Equal("Flow test", host.Session.History.Undo[^1].Label);

        // What was made is in a group with the name of the flow.
        var group = Assert.Single(host.Level.FindByName("test"));
        Assert.Equal(3, host.Level.MembersOf(group).Count);

        host.Editor.Undo(host.Session);
        Assert.Equal(before, host.State());
        host.Editor.Redo(host.Session);
        Assert.Equal(after, host.State());
    }

    [Fact]
    public void StopWithoutKeepingLeavesNoTrace()
    {
        using var host = new FlowHost();
        DeterminismTests.Fill(host, 9);
        var (before, steps) = (host.State(), host.Session.History.Undo.Count);
        host.Start(WalkOnGrid);
        host.Step(5);
        Assert.Equal(FlowState.Stopped, host.Runner.Stop(host.Level, false).State);
        Assert.Equal((before, steps), (host.State(), host.Session.History.Undo.Count));
        Assert.Single(host.Level.Sessions);
    }

    [Fact]
    public void WithAMainLoop_TheLevelShowsWhatHappens_AndTheEndIsStillOneStep()
    {
        var dispatcher = new MainThreadDispatcher();
        using var host = new FlowHost(services => services.AddInstance<IMainThreadDispatcher>(dispatcher));
        DeterminismTests.Fill(host, 100);
        host.Do("""{"op":"rotate","objects":["b3","b7"],"degrees":30,"axis":"y"}""");
        var (before, steps) = (host.State(), host.Session.History.Undo.Count);
        var original = host.Level.PoseOf(Assert.Single(host.Level.FindByName("b1")));
        using var pump = dispatcher.BindToCurrentThread(exception => Assert.Fail(exception.ToString()));
        var flow = WalkOnGrid + "\n" + """{"name":"some","box":"chance","set":{"of":0.01},"to":{"yes":["die"]}}""" + "\n" + """{"name":"die","box":"remove"}""";
        flow = flow.Replace("""{"out":["go"]}""", """{"out":["go","some"]}""");
        host.Runner.Start(host.Session, new FlowStart { Path = "flows/test.flow", Flow = host.Read(flow), Seed = 1, Speed = 1, Ticks = 60 });
        var seen = new HashSet<string>();
        PumpUntil(pump, () => host.Runner.GetStatus(host.Level)!.State == FlowState.Paused, () => seen.Add(host.State()));
        Assert.True(seen.Count > 3, $"The level was seen in {seen.Count} states.");
        Assert.Equal(steps, host.Session.History.Undo.Count);

        // Somebody else moves a block that the flow has moved too. It stays where they put it.
        var other = host.Level.OpenSession("other", LevelUserKind.Person);
        var b1 = Assert.Single(host.Level.FindByName("b1"));
        PumpUntil(pump, () => Math.Abs(host.Level.PoseOf(b1).Position.Z - (original.Position.Z - 60)) < 0.01f);
        var shown = host.Level.PoseOf(b1);
        host.Editor.Edit(other, "theirs", edit => edit.Set(edit.Find("b1"), Pose.At(new Vector3(500, 0, 500))));
        host.Runner.Stop(host.Level);
        var status = host.Runner.GetStatus(host.Level)!;
        Assert.Equal(FlowState.Stopped, status.State);
        Assert.Contains("b1", Assert.Single(status.Notes));
        Assert.Equal(500, host.Level.PoseOf(b1).Position.X);
        Assert.Equal(steps + 1, host.Session.History.Undo.Count);

        // Their undo gives back what they saw, which is where the flow had shown the block. The flow's own step leaves it alone.
        host.Editor.Undo(other);
        Assert.Equal(shown.Position.Z, host.Level.PoseOf(b1).Position.Z);
        host.Editor.Undo(host.Session);
        host.Editor.Edit(other, "back", edit => edit.Set(edit.Find("b1"), original));
        Assert.Equal(before, host.State());
        host.Editor.Undo(other);

        // Without a window the same comes out.
        using var alone = new FlowHost();
        DeterminismTests.Fill(alone, 100);
        alone.Do("""{"op":"rotate","objects":["b3","b7"],"degrees":30,"axis":"y"}""");
        alone.Start(flow);
        Assert.Equal(alone.Step(60).Fingerprint, status.Fingerprint);
        alone.Runner.Stop(alone.Level);
        host.Editor.Redo(host.Session);
        Assert.Equal(alone.State(), host.State());
    }

    [Fact]
    public void InASharedLevel_AFlowMayDoWhatItsStarterMay_AndLeavesAloneWhatSomebodyHolds()
    {
        var dispatcher = new MainThreadDispatcher();
        using var host = new FlowHost(services => services.AddInstance<IMainThreadDispatcher>(dispatcher));
        using var pump = dispatcher.BindToCurrentThread(exception => Assert.Fail(exception.ToString()));
        DeterminismTests.Fill(host, 9);
        var sharing = new LevelSharing(LevelSharingState.Hosting, 1);
        var me = new LevelPerson { Number = 1, Name = "Me", Color = "#000000", Access = LevelAccess.Build, AgentAccess = LevelAccess.Look };
        sharing.SetPeople([me], false);
        host.Level.Sharing = sharing;
        Assert.Contains("only look", Assert.Throws<LevelEditException>(() => host.Start(WalkOnGrid)).Message);

        sharing.SetPeople([me with { AgentAccess = LevelAccess.Build }], false);
        var held = Assert.Single(host.Level.FindByName("b4"));
        var place = host.Level.PoseOf(held);
        var free = Assert.Single(host.Level.FindByName("b0"));
        var from = host.Level.PoseOf(free).Position.Z;
        sharing.Hold(new LevelHold(host.Level.IdOf(held), 2, false, 1));
        host.Runner.Start(host.Session, new FlowStart { Path = "flows/test.flow", Flow = host.Read(WalkOnGrid), Speed = 0, Ticks = 10 });
        PumpUntil(pump, () => Math.Abs(host.Level.PoseOf(free).Position.Z - (from - 10)) < 0.01f);
        Assert.Equal(from - 10, host.Level.PoseOf(free).Position.Z, 0.01f);
        Assert.Equal(place, host.Level.PoseOf(held));

        host.Runner.Stop(host.Level);
        Assert.Contains("b4", Assert.Single(host.Runner.GetStatus(host.Level)!.Notes));
        Assert.Equal(place, host.Level.PoseOf(held));
        Assert.Equal(from - 10, host.Level.PoseOf(free).Position.Z, 0.01f);
    }

    [Fact]
    public void AFlowThatFinishesByItselfBringsTheLevelUpToDate()
    {
        var dispatcher = new MainThreadDispatcher();
        using var host = new FlowHost(services => services.AddInstance<IMainThreadDispatcher>(dispatcher));
        using var pump = dispatcher.BindToCurrentThread();
        host.Runner.Start(host.Session, new FlowStart
        {
            Path = "flows/once.flow", Flow = host.Read("""
                {"fluint_flow":1,"grid":{"size":[9,1,9],"layers":{"a":"small"}}}
                {"name":"cell","box":"pattern","set":{"rows":"###"},"to":{"out":["put"]}}
                {"name":"put","box":"place"}
                """)
        });
        PumpUntil(pump, () => host.Runner.GetStatus(host.Level)!.HasEnded);
        var status = host.Runner.GetStatus(host.Level)!;
        Assert.Equal((FlowState.Finished, 1L, 3), (status.State, status.Ticks, status.Made));
        Assert.Equal(4, host.Level.Objects().Count);
        Assert.Single(host.Session.History.Undo);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABoxThatThrowsEndsTheRunWithItsName(bool keep)
    {
        using var host = new FlowHost(services => services.AddModule(typeof(Broken)));
        DeterminismTests.Fill(host, 9);
        var before = host.State();
        host.Start(WalkOnGrid.Replace("""{"out":["go"]}""", """{"out":["go","bad"]}""") + "\n" + """{"name":"bad","box":"test-broken"}""", keepOnError: keep);
        var status = host.Step(10);
        Assert.Equal((FlowState.Failed, 4L), (status.State, status.Ticks));
        Assert.Equal("bad", status.Problem!.Box);
        Assert.Contains("InvalidOperationException: on purpose", status.Problem.Message);
        Assert.Equal(!keep, before == host.State());
    }

    [Fact]
    public void ABoxThatHangsIsGivenUpOn()
    {
        using var host = new FlowHost(services => services.AddModule(typeof(Hanging)));
        Hanging.Began = 0;
        const string flow = """
            {"fluint_flow":1}
            {"name":"stuck","box":"test-hanging"}
            """;
        host.Runner.Start(host.Session, new FlowStart { Path = "flows/test.flow", Flow = host.Read(flow), Limits = new FlowLimits { SecondsPerTick = 1.5 } });
        var status = host.Wait();
        Assert.Equal((FlowState.Failed, "stuck"), (status.State, status.Problem!.Box));
        Assert.Contains("1.5 seconds", status.Problem.Message);
        Assert.Contains("did not stop", Assert.Single(status.Notes));

        // By hand it takes a moment only, and the next run is not disturbed.
        host.Runner.Start(host.Session, new FlowStart { Path = "flows/test.flow", Flow = host.Read(flow) });
        Patient.Until(() => Hanging.Began == 2);
        Assert.Equal(FlowState.Stopped, host.Runner.Stop(host.Level).State); // It still hangs, so nobody has waited for it.
        host.Start(WalkOnGrid);
        Assert.Equal(5, host.Step(5).Ticks);
        Hanging.IsOver = true;
    }

    [Theory]
    [InlineData("""{"name":"put","box":"place","set":{"needs_room":false}}""", "put", "objects")]
    [InlineData("""{"name":"put","box":"wait","set":{"seconds":1000}}""", "put", "wait")]
    [InlineData("""{"name":"put","box":"test-flood"}""", "put", "things")]
    public void LimitsEndTheRun(string box, string name, string says)
    {
        using var host = new FlowHost(services => services.AddModule(typeof(Flood)));
        var before = host.State();
        host.Start("""
            {"fluint_flow":1,"grid":{"size":[50,1,50],"layers":{"a":"small"}}}
            {"name":"all","box":"cells","to":{"out":["put"]}}
            """ + "\n" + box, limits: new FlowLimits { SecondsPerTick = 10_000, MadeObjects = 6000, WaitingThings = 6000, ThingsPerWire = 100_000 });
        var status = host.Step(10);
        Assert.Equal(FlowState.Failed, status.State);
        Assert.Equal(name, status.Problem!.Box);
        Assert.Contains(says, status.Problem.Message);
        Assert.Equal(before, host.State());
    }

    [Fact]
    public void AFlowThatIsTooLargeOrInsideOfItselfDoesNotStart()
    {
        using var host = new FlowHost();
        var grid = host.Read("""
            {"fluint_flow":1,"grid":{"size":[100000,100,100000],"layers":{"a":"small"}}}
            {"name":"all","box":"cells"}
            """);
        Assert.Contains("cells", Assert.Single(host.Runner.Check(grid)).Message);

        host.Write("flows/a.flow", """
            {"fluint_flow":1}
            {"name":"b","box":"flows/b.flow"}
            """);
        host.Write("flows/b.flow", """
            {"fluint_flow":1}
            {"name":"a","box":"flows/a.flow"}
            """);
        Assert.Contains("inside of itself: flows/a.flow → flows/b.flow → flows/a.flow", Assert.Single(host.Runner.Check("flows/a.flow")).Message);
        for (var i = 0; i < 20; i++)
        {
            host.Write($"flows/deep{i}.flow", $"{{\"fluint_flow\":1}}\n{{\"name\":\"x\",\"box\":\"flows/deep{i + 1}.flow\"}}");
        }

        Assert.Contains("deep", Assert.Single(host.Runner.Check("flows/deep0.flow")).Message);
    }

    [Fact]
    public void AFlowInABoxIsLikeAnyOtherBox()
    {
        using var host = new FlowHost();
        host.Write("flows/spread.flow", """
            {"fluint_flow":1,"about":"Some spread.","settings":{"by":2}}
            {"name":"cells","box":"input","to":{"out":["double"]}}
            {"name":"double","box":"calculate","set":{"do":"multiply","by":"$by"},"to":{"out":["result"]}}
            {"name":"result","box":"output"}
            """);
        const string flow = """
            {"fluint_flow":1,"grid":{"size":[4,1,1],"layers":{"a":"number"}}}
            {"name":"one","box":"pattern","set":{"rows":"1234"},"to":{"out":["inner.cells"]}}
            {"name":"inner","box":"flows/spread.flow","set":{"by":SET},"to":{"result":["write"]}}
            {"name":"write","box":"write-cells","set":{"layer":"a","own":true}}
            """;
        host.Start(flow.Replace("SET", "10"));
        var status = host.Step(1);
        Assert.Equal([10, 20, 30, 40], host.Runner.ReadGrid(host.Level, "a"));
        Assert.Contains(status.Wires, wire => wire is { From: "inner/double.out", To: "inner/result.in", Last: 4, Total: 4 });
        host.Runner.Stop(host.Level);
        Assert.Contains("cannot be", Assert.Throws<LevelEditException>(() => host.Start(flow.Replace("SET", "true"))).Message);

        var node = host.Runner.GetNodes().Single(node => node.IsFlow);
        Assert.Equal(("flows/spread.flow", "Some spread.", "cells", "result", "by"), (node.Name, node.Description, node.Inputs.Single().Name, node.Outputs.Single().Name, node.Settings.Single().Name));
    }

    [Fact]
    public void ThingsThatMeetInAMomentSeeTheOldState_AndTheSeedSharesTheRoom()
    {
        // Two blocks face each other over one free place. Both want it, one gets it.
        var winners = new HashSet<string>();
        for (var seed = 0; seed < 12; seed++)
        {
            using var host = new FlowHost();
            host.Do("""[{"op":"create_box","name":"south","min":[0,0,2],"max":[1,1,3]},{"op":"create_box","name":"north","min":[0,0,0],"max":[1,1,1]},{"op":"rotate","objects":["north"],"degrees":180,"axis":"y"}]""");
            host.Start("""
                {"fluint_flow":1}
                {"name":"all","box":"find","to":{"out":["go"]}}
                {"name":"go","box":"forward","to":{"out":["move"]}}
                {"name":"move","box":"move","set":{"needs_room":true}}
                """, seed);
            host.Step(1);
            host.Runner.Stop(host.Level);
            var inTheMiddle = host.Level.Objects().Where(entity => Math.Abs(host.Level.BoundsOf(entity)!.Value.Center.Z - 1.5f) < 0.01f).ToList();
            winners.Add(host.Level.NameOf(Assert.Single(inTheMiddle)));
        }

        Assert.Equal(["north", "south"], winners.Order());
    }

    [Fact]
    public void ABoxThatLooksFurtherThanItSays_OrChangesWithoutSayingSo_IsStopped()
    {
        using var host = new FlowHost(services => { services.AddModule(typeof(FarSighted)); services.AddModule(typeof(Sneaky)); });
        DeterminismTests.Fill(host, 4);
        foreach (var (box, says) in new[] { ("test-far", "looks 5 far"), ("test-sneaky", "does not say so") })
        {
            host.Start($$$"""
                {"fluint_flow":1}
                {"name":"all","box":"find","to":{"out":["bad"]}}
                {"name":"bad","box":"{{{box}}}"}
                """);
            Assert.Contains(says, host.Step(1).Problem!.Message);
        }
    }

    [Fact]
    public void ThePaceIsKept_AndPauseAndSpeedWork()
    {
        using var host = new FlowHost();
        var clock = Stopwatch.StartNew();
        host.Runner.Start(host.Session, new FlowStart { Path = "flows/test.flow", Flow = host.Read(WalkOnGrid.Replace("\"beat\":0.01", "\"beat\":0.05")), Speed = 1, Until = 0.5 });
        var status = host.Wait();
        Assert.Equal(FlowState.Finished, status.State);
        Assert.True(clock.Elapsed.TotalSeconds >= 0.45, $"{clock.Elapsed}"); // Never ahead of the clock.
        Measured.Under(1500, clock.Elapsed.TotalMilliseconds, "half a second of the flow");
        Assert.Equal(0.5, status.Time, 6);

        host.Runner.Start(host.Session, new FlowStart { Path = "flows/test.flow", Flow = host.Read(WalkOnGrid), Speed = 0.00001 });
        using (var quick = new FlowHost())
        {
            // While another one goes through many ticks, this one waits for its second.
            quick.Runner.Start(quick.Session, new FlowStart { Path = "flows/test.flow", Flow = quick.Read(WalkOnGrid), Speed = 0 });
            Patient.Until(() => quick.Runner.GetStatus(quick.Level)!.Ticks > 50);
            Patient.Until(() => host.Runner.GetStatus(host.Level)!.Ticks > 0);
        }

        host.Runner.Pause(host.Level);
        Assert.InRange(host.Wait().Ticks, 1, 2);
        host.Runner.Play(host.Level, 0);
        Patient.Until(() => host.Runner.GetStatus(host.Level)!.Ticks > 20);
        Assert.Equal(FlowState.Paused, host.Runner.Pause(host.Level).State);
        Assert.True(host.Wait().Ticks > 20);
    }

    private static void PumpUntil(IMainThreadPump pump, Func<bool> isDone, Action? eachFrame = null, [CallerArgumentExpression(nameof(isDone))] string what = "")
    {
        Patient.Until(isDone, () =>
        {
            pump.RunPending();
            eachFrame?.Invoke();
        }, what: what);

        pump.RunPending();
    }

    [FlowNode("test-broken", "Fails after a while.")]
    [In<Thing>("in")]
    public sealed class Broken : IFlowNode
    {
        public void Run(IFlow flow)
        {
            if (flow.Time > 0.035)
            {
                throw new InvalidOperationException("on purpose");
            }
        }
    }

    [FlowNode("test-hanging", "Never comes back.")]
    public sealed class Hanging : IFlowNode
    {
        public static volatile int Began;

        public static volatile bool IsOver;

        public void Run(IFlow flow)
        {
            Began++;
            while (!IsOver)
            {
                Thread.Sleep(1);
            }
        }
    }

    [FlowNode("test-flood", "Sends without end.")]
    [In<Thing>("in")]
    [Out<Number>("out")]
    public sealed class Flood : IFlowNode
    {
        public void Run(IFlow flow)
        {
            while (true)
            {
                flow.Send("out", new Number(1));
            }
        }
    }

    [FlowNode("test-far", "Looks 5 metres far and says 1.")]
    [Reach(1)]
    [In<Block>("in")]
    public sealed class FarSighted : IFlowNode
    {
        public void Run(IFlow flow)
        {
            foreach (var block in flow.Read<Block>("in"))
            {
                _ = block.Around(5).IsEmpty;
            }
        }
    }

    [FlowNode("test-sneaky", "Changes the level and does not say so.")]
    [In<Block>("in")]
    public sealed class Sneaky : IFlowNode
    {
        public void Run(IFlow flow)
        {
            flow.Change.Remove(0);
        }
    }
}
