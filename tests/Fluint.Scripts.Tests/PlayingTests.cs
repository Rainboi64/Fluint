//
// PlayingTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using System.Runtime.CompilerServices;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Threading;
using Fluint.Tasks.Base;
using Xunit;

namespace Fluint.Scripts.Tests;

/// <summary>What a script does to a level that somebody looks at, works in, or shares, and how it keeps its pace.</summary>
public class PlayingTests
{
    /// <summary>All blocks walk to the north, and now and then there is a new one.</summary>
    private const string Walk = """
        {"fluint_script":1,"beat":0.01}
        {"name":"all","box":"every-block","then":"move"}
        {"name":"ahead","box":"go","set":{"ahead":1},"from":{"from":"all"}}
        {"name":"move","box":"move-block","from":{"to":"ahead"}}
        {"name":"now and then","box":"beat","set":{"every":0.03},"then":"put"}
        {"name":"put","box":"make-block","set":{"at":[0.5,5,0.5],"thick":1,"material":"glass"}}
        """;

    [Fact]
    public void AWholeRunIsOneUndoStep()
    {
        using var host = new ScriptHost();
        Fill(host, 25);
        var before = host.State();
        var steps = host.Session.History.Undo.Count;
        host.Start(Walk);
        var status = host.Step(7);
        Assert.Equal((2, 0), (status.Made, status.Removed));
        Assert.Equal(before, host.State()); // Without a main loop nobody would see a preview.
        host.Player.Stop(host.Level);
        var after = host.State();
        Assert.NotEqual(before, after);
        Assert.Equal(steps + 1, host.Session.History.Undo.Count);
        Assert.Equal("Script test", host.Session.History.Undo[^1].Label);

        // What was made is in a group with the name of the script.
        var group = Assert.Single(host.Level.FindByName("test"));
        Assert.Equal(2, host.Level.MembersOf(group).Count);

        host.Editor.Undo(host.Session);
        Assert.Equal(before, host.State());
        host.Editor.Redo(host.Session);
        Assert.Equal(after, host.State());
    }

    [Fact]
    public void StopWithoutKeepingLeavesNoTrace()
    {
        using var host = new ScriptHost();
        Fill(host, 9);
        var (before, steps) = (host.State(), host.Session.History.Undo.Count);
        host.Start(Walk);
        host.Step(5);
        Assert.Equal(FlowState.Stopped, host.Player.Stop(host.Level, false).State);
        Assert.Equal((before, steps), (host.State(), host.Session.History.Undo.Count));
        Assert.Single(host.Level.Sessions);
    }

    [Fact]
    public void WithAMainLoop_TheLevelShowsWhatHappens_AndTheEndIsStillOneStep()
    {
        var dispatcher = new MainThreadDispatcher();
        using var host = new ScriptHost(services => services.AddInstance<IMainThreadDispatcher>(dispatcher));
        Fill(host, 100);
        host.Do("""{"op":"rotate","objects":["b3","b7"],"degrees":30,"axis":"y"}""");
        var (before, steps) = (host.State(), host.Session.History.Undo.Count);
        var original = host.Level.PoseOf(Assert.Single(host.Level.FindByName("b1")));
        using var pump = dispatcher.BindToCurrentThread(exception => Assert.Fail(exception.ToString()));
        var script = Walk.Replace("""{"to":"ahead"}""", """{"to":"ahead"},"then":"some" """) + "\n" + """
            {"name":"some","box":"if","from":{"is":"now and then one"},"then":{"yes":"die"}}
            {"name":"now and then one","box":"chance","set":{"of":0.01}}
            {"name":"die","box":"remove-block"}
            """;
        host.Runner.Start(host.Session, new FlowStart { Path = "scripts/test.script", Seed = 1, Speed = 1, Ticks = 60 }, host.Read(script));
        var seen = new HashSet<string>();
        PumpUntil(pump, () => host.Player.GetStatus(host.Level)!.State == FlowState.Paused, () => seen.Add(host.State()));
        Assert.True(seen.Count > 3, $"The level was seen in {seen.Count} states.");
        Assert.Equal(steps, host.Session.History.Undo.Count);

        // Somebody else moves a block that the script has moved too. It stays where they put it.
        var other = host.Level.OpenSession("other", LevelUserKind.Person);
        var b1 = Assert.Single(host.Level.FindByName("b1"));
        PumpUntil(pump, () => Math.Abs(host.Level.PoseOf(b1).Position.Z - (original.Position.Z - 60)) < 0.01f);
        var shown = host.Level.PoseOf(b1);
        host.Editor.Edit(other, "theirs", edit => edit.Set(edit.Find("b1"), Pose.At(new Vector3(500, 0, 500))));
        host.Player.Stop(host.Level);
        var status = host.Player.GetStatus(host.Level)!;
        Assert.Equal(FlowState.Stopped, status.State);
        Assert.Contains("b1", Assert.Single(status.Notes));
        Assert.Equal(500, host.Level.PoseOf(b1).Position.X);
        Assert.Equal(steps + 1, host.Session.History.Undo.Count);

        // Their undo gives back what they saw, which is where the script had shown the block. The script's own step leaves it alone.
        host.Editor.Undo(other);
        Assert.Equal(shown.Position.Z, host.Level.PoseOf(b1).Position.Z);
        host.Editor.Undo(host.Session);
        host.Editor.Edit(other, "back", edit => edit.Set(edit.Find("b1"), original));
        Assert.Equal(before, host.State());
        host.Editor.Undo(other);

        // Without a window the same comes out.
        using var alone = new ScriptHost();
        Fill(alone, 100);
        alone.Do("""{"op":"rotate","objects":["b3","b7"],"degrees":30,"axis":"y"}""");
        alone.Start(script);
        Assert.Equal(alone.Step(60).Fingerprint, status.Fingerprint);
        alone.Player.Stop(alone.Level);
        host.Editor.Redo(host.Session);
        Assert.Equal(alone.State(), host.State());
    }

    [Fact]
    public void InASharedLevel_AScriptMayDoWhatItsStarterMay_AndLeavesAloneWhatSomebodyHolds()
    {
        var dispatcher = new MainThreadDispatcher();
        using var host = new ScriptHost(services => services.AddInstance<IMainThreadDispatcher>(dispatcher));
        using var pump = dispatcher.BindToCurrentThread(exception => Assert.Fail(exception.ToString()));
        Fill(host, 9);
        var sharing = new LevelSharing(LevelSharingState.Hosting, 1);
        var me = new LevelPerson { Number = 1, Name = "Me", Color = "#000000", Access = LevelAccess.Build, AgentAccess = LevelAccess.Look };
        sharing.SetPeople([me], false);
        host.Level.Sharing = sharing;
        Assert.Contains("only look", Assert.Throws<LevelEditException>(() => host.Start(Walk)).Message);

        sharing.SetPeople([me with { AgentAccess = LevelAccess.Build }], false);
        var held = Assert.Single(host.Level.FindByName("b4"));
        var place = host.Level.PoseOf(held);
        var free = Assert.Single(host.Level.FindByName("b0"));
        var from = host.Level.PoseOf(free).Position.Z;
        sharing.Hold(new LevelHold(host.Level.IdOf(held), 2, false, 1));
        host.Runner.Start(host.Session, new FlowStart { Path = "scripts/test.script", Speed = 0, Ticks = 10 }, host.Read(Walk));
        PumpUntil(pump, () => Math.Abs(host.Level.PoseOf(free).Position.Z - (from - 10)) < 0.01f);
        Assert.Equal(from - 10, host.Level.PoseOf(free).Position.Z, 0.01f);
        Assert.Equal(place, host.Level.PoseOf(held));

        host.Player.Stop(host.Level);
        Assert.Contains("b4", Assert.Single(host.Player.GetStatus(host.Level)!.Notes));
        Assert.Equal(place, host.Level.PoseOf(held));
        Assert.Equal(from - 10, host.Level.PoseOf(free).Position.Z, 0.01f);
    }

    [Fact]
    public void AScriptThatFinishesByItselfBringsTheLevelUpToDate()
    {
        var dispatcher = new MainThreadDispatcher();
        using var host = new ScriptHost(services => services.AddInstance<IMainThreadDispatcher>(dispatcher));
        using var pump = dispatcher.BindToCurrentThread();
        host.Runner.Start(host.Session, new FlowStart { Path = "scripts/once.script" }, host.Read("""
            {"name":"start","box":"start","then":"three"}
            {"name":"three","box":"repeat","set":{"times":3},"then":{"each":"put"}}
            {"name":"where","box":"place","from":{"east":"three.number"}}
            {"name":"put","box":"make-block","from":{"at":"where"}}
            """));
        PumpUntil(pump, () => host.Player.GetStatus(host.Level)!.HasEnded);
        var status = host.Player.GetStatus(host.Level)!;
        Assert.Equal((FlowState.Finished, 1L, 3), (status.State, status.Ticks, status.Made));
        Assert.Equal(4, host.Level.Objects().Count);
        Assert.Single(host.Session.History.Undo);
    }

    [Fact]
    public void ThePaceIsKept_AndPauseAndSpeedWork()
    {
        using var host = new ScriptHost();
        var clock = Stopwatch.StartNew();
        host.Runner.Start(host.Session, new FlowStart { Path = "scripts/test.script", Speed = 1, Until = 0.5 }, host.Read(Walk.Replace("\"beat\":0.01", "\"beat\":0.05").Replace("0.03", "0.15")));
        var status = host.Wait();
        Assert.Equal(FlowState.Finished, status.State);
        Assert.True(clock.Elapsed.TotalSeconds >= 0.45, $"{clock.Elapsed}"); // Never ahead of the clock.
        Measured.Under(1500, clock.Elapsed.TotalMilliseconds, "half a second of the script");
        Assert.Equal(0.5, status.Time, 6);

        host.Runner.Start(host.Session, new FlowStart { Path = "scripts/test.script", Speed = 0.00001 }, host.Read(Walk + "\n" + """{"name":"start","box":"start","then":"put"}"""));
        using (var quick = new ScriptHost())
        {
            // While another one goes through many ticks, this one waits for its second.
            quick.Runner.Start(quick.Session, new FlowStart { Path = "scripts/test.script", Speed = 0 }, quick.Read(Walk));
            Patient.Until(() => quick.Player.GetStatus(quick.Level)!.Ticks > 50);
            Patient.Until(() => host.Player.GetStatus(host.Level)!.Ticks > 0);
        }

        host.Player.Pause(host.Level);
        Assert.InRange(host.Wait().Ticks, 1, 2);
        host.Player.Play(host.Level, 0);
        Patient.Until(() => host.Player.GetStatus(host.Level)!.Ticks > 20);
        Assert.Equal(FlowState.Paused, host.Player.Pause(host.Level).State);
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

    [Fact]
    public void AfterOtherWorkARestartWouldLoseSomething_SoItIsRefused()
    {
        using var host = new ScriptHost();
        Fill(host, 4);
        host.Start("""
            {"name":"all","box":"every-block-at-start","then":"move"}
            {"name":"move","box":"move-block","set":{"to":[0,9,0]}}
            """);
        host.Step(1);
        host.Player.Stop(host.Level);
        host.Do("""{"op":"create_box","min":[50,0,50],"max":[51,1,51]}""");
        Assert.Equal("changed_since", Assert.Throws<LevelEditException>(() => host.Player.Restart(host.Level)).Code);
    }

    private static void Fill(ScriptHost host, int blocks)
    {
        if (blocks == 0)
        {
            return;
        }

        var random = new Random(5);
        var side = (int)Math.Sqrt(blocks);
        host.Do("[" + string.Join(',', Enumerable.Range(0, blocks).Select(i =>
        {
            var (x, z) = (i % side * 2 + random.Next(2), i / side * 2 + random.Next(2));
            return $$"""{"op":"create_box","name":"b{{i}}","min":[{{x}},0,{{z}}],"max":[{{x + 1}},1,{{z + 1}}]}""";
        })) + "]");
    }
}
