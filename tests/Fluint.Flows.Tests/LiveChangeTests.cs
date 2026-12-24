//
// LiveChangeTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;
using Xunit;

namespace Fluint.Flows.Tests;

/// <summary>A flow is changed while it runs, and goes on.</summary>
public class LiveChangeTests
{
    private const string Life = """
        {"fluint_flow":1,"beat":0.1,"grid":{"size":[200,1,200],"edge":"wrap","layers":{"a":"number"}}}
        {"name":"all","box":"cells","to":{"out":["dice"]}}
        {"name":"dice","box":"random","set":{"from":0,"to":1},"to":{"out":["add"]}}
        {"name":"add","box":"calculate","set":{"by":1},"to":{"out":["write"]}}
        {"name":"write","box":"write-cells","set":{"layer":"a","own":true}}
        {"name":"clock","box":"clock","set":{"seconds":0.25},"to":{"out":["hold"]}}
        {"name":"hold","box":"wait","set":{"seconds":0.6},"to":{"out":["blocks"]}}
        {"name":"blocks","box":"count","to":{"out":["one.when"]}}
        {"name":"one","box":"pattern","set":{"rows":"#"},"to":{"out":["put"]}}
        {"name":"put","box":"place","set":{"needs_room":false}}
        """;

    [Fact]
    public void TheSameChangesAtTheSameTicksGiveTheSameOnAnyNumberOfCores()
    {
        var changed = Life.Replace("\"by\":1", "\"by\":5").Replace("\"seconds\":0.25", "\"seconds\":0.35");
        var other = changed.Replace("{\"name\":\"add\"", "{\"name\":\"more\",\"box\":\"calculate\",\"set\":{\"do\":\"multiply\",\"by\":3},\"to\":{\"out\":[\"write\"]}}\n{\"name\":\"add\"")
            .Replace("\"by\":5},\"to\":{\"out\":[\"write\"]}", "\"by\":5},\"to\":{\"out\":[\"more\"]}").Replace("\"beat\":0.1", "\"beat\":0.07");
        Assert.NotEqual(changed, other);
        var results = new HashSet<string>();
        for (var time = 0; time < 3; time++)
        {
            foreach (var cores in new[] { 1, 2, Environment.ProcessorCount })
            {
                using var host = new FlowHost();
                host.Start(Life, 3, cores);
                host.Step(13);
                Assert.Empty(host.Runner.Change(host.Level, host.Read(changed)).Rejected);
                host.Step(9);
                host.Runner.Change(host.Level, host.Read(other));
                var status = host.Step(20);
                Assert.Equal((42, 2), (status.Ticks, status.Changes));
                results.Add(status.Fingerprint!);
            }
        }

        Assert.Single(results);
    }

    [Fact]
    public void WhatBelongsToTheRunStays()
    {
        using var host = new FlowHost();
        host.Start(Life, 3);
        var before = host.Step(12);
        Assert.True(before.Made > 0 && before.Waiting > 0);
        var cells = host.Runner.ReadGrid(host.Level, "a");

        // Another layer, and a box less. What waits in a box that stays goes on waiting.
        var changed = Life.Replace("\"a\":\"number\"", "\"a\":\"number\",\"b\":\"small\"").Replace("""{"name":"all","box":"cells","to":{"out":["dice"]}}""", "");
        var after = host.Runner.Change(host.Level, host.Read(changed));
        Assert.Equal((before.Ticks, before.Time, before.Made, before.Waiting), (after.Ticks, after.Time, after.Made, after.Waiting));
        var next = host.Step(10);
        Assert.Equal(cells, host.Runner.ReadGrid(host.Level, "a"));
        Assert.All(host.Runner.ReadGrid(host.Level, "b"), cell => Assert.Equal(0, cell));
        Assert.True(next.Made > before.Made);

        // A box that is gone takes what waited in it along.
        host.Runner.Change(host.Level, host.Read("""
            {"fluint_flow":1,"beat":0.1,"grid":{"size":[200,1,200],"edge":"wrap","layers":{"a":"number"}}}
            {"name":"clock","box":"clock","set":{"seconds":1},"to":{"out":["blocks"]}}
            {"name":"blocks","box":"count"}
            """));
        Assert.Equal(0, host.Step(1).Waiting);
    }

    [Fact]
    public void ANewBoxStartsFresh_AndOneThatWasThereDoesNotStartAgain()
    {
        const string start = """
            {"fluint_flow":1,"beat":1,"grid":{"size":[4,1,4],"layers":{"a":"small"}}}
            {"name":"one","box":"start","to":{"out":["cell.when"]}}
            {"name":"cell","box":"pattern","to":{"out":["put"]}}
            {"name":"put","box":"place","set":{"needs_room":false}}
            {"name":"beat","box":"cells"}
            """;
        using var host = new FlowHost();
        host.Start(start);
        Assert.Equal(1, host.Step(3).Made);
        host.Runner.Change(host.Level, host.Read(start + "\n" + """{"name":"two","box":"start","to":{"out":["cell.when"]}}"""));
        Assert.Equal(2, host.Step(1).Made);
        Assert.Equal(2, host.Step(3).Made);
    }

    [Theory]
    [InlineData("""{"name":"add","box":"calculate","set":{"by":1},"to":{"out":["nowhere"]}}""", "nowhere")]
    [InlineData("""{"name":"add","box":"calculate","set":{"by":"much"},"to":{"out":["write"]}}""", "by")]
    [InlineData("""{"name":"add","box":"calculator","to":{"out":["write"]}}""", "calculator")]
    [InlineData("""{"name":"add","box":"calculate","to":{"out":["dice","write"]}}""", "circle")]
    [InlineData("""{"name":"add","box":"move"}""", "Block")]
    public void AWrongChangeIsRefusedAndTheRunGoesOn(string line, string says)
    {
        using var host = new FlowHost();
        using var same = new FlowHost();
        host.Start(Life, 3);
        same.Start(Life, 3);
        host.Step(10);
        var wrong = string.Join('\n', Life.Split('\n').Select(old => old.Contains("\"name\":\"add\"", StringComparison.Ordinal) ? line : old));
        var status = host.Runner.Change(host.Level, host.Read(wrong));
        Assert.Contains(status.Rejected, problem => problem.Message.Contains(says, StringComparison.Ordinal));
        Assert.Equal((FlowState.Paused, 0), (status.State, status.Changes));
        Assert.Equal(same.Step(25).Fingerprint, host.Step(15).Fingerprint);

        // The next good one is taken, and the complaint is gone.
        Assert.Empty(host.Runner.Change(host.Level, host.Read(Life.Replace("\"by\":1", "\"by\":2"))).Rejected);
    }

    [Fact]
    public void ADamagedFileIsRefusedTheSameWay()
    {
        using var host = new FlowHost();
        host.Write("flows/a.flow", Life);
        host.Runner.Start(host.Session, new FlowStart { Path = "flows/a.flow", Speed = 0, Ticks = 0 });
        host.Step(5);
        host.Project.Write("flows/a.flow", "{\"fluint_flow\":1}\n{\"name\":\"half"u8.ToArray());
        var status = host.Runner.Change(host.Level);
        Assert.Contains("Line 2", Assert.Single(status.Rejected).Message);
        Assert.Equal(6, host.Step(1).Ticks);
    }

    [Fact]
    public void TheSizeOfTheGridStaysUntilARestart()
    {
        using var host = new FlowHost();
        host.Start(Life);
        host.Step(2);
        Assert.Contains("grid", Assert.Single(host.Runner.Change(host.Level, host.Read(Life.Replace("[200,1,200]", "[100,1,200]"))).Rejected).Message);
    }

    [Fact]
    public void AChangeInTheMiddleOfATickCountsFromTheNextOne()
    {
        var gate = new Gate();
        using var host = new FlowHost(services =>
        {
            services.AddInstance(gate);
            services.AddModule(typeof(Slow));
        });
        const string header = """{"fluint_flow":1,"beat":1,"grid":{"size":[4,1,1],"layers":{"a":"small"}}}""" + "\n";
        host.Start(header + """
            {"name":"slow","box":"test-slow","to":{"out":["mark.when"]}}
            {"name":"mark","box":"pattern","to":{"out":["write"]}}
            {"name":"write","box":"write-cells","set":{"layer":"a"}}
            """);
        gate.Close();
        host.Runner.Step(host.Level, 1);
        Assert.True(gate.WaitUntilInside());

        // The box is in the middle of its work, and the wires behind it are cut.
        var changed = host.Runner.Change(host.Level, host.Read(header + """{"name":"slow","box":"test-slow"}"""));
        Assert.Equal((1, 0L), (changed.Changes, changed.Ticks));
        gate.Open();
        var status = host.Wait();
        Assert.Equal(1, status.Ticks);
        Assert.Equal(1, host.Runner.ReadGrid(host.Level, "a").Sum()); // This tick still went by the old rules.
        Assert.Empty(host.Step(1).Wires);
    }

    [Fact]
    public void RestartPutsTheLevelBackAndDoesTheSameAgain()
    {
        using var host = new FlowHost();
        DeterminismTests.Fill(host, 100);
        var before = host.State();
        host.Write("flows/a.flow", """
            {"fluint_flow":1,"beat":1}
            {"name":"all","box":"find","to":{"out":["turn"]}}
            {"name":"turn","box":"turn","set":{"spread":90},"to":{"out":["go"]}}
            {"name":"go","box":"forward","to":{"out":["move","some"]}}
            {"name":"some","box":"chance","set":{"of":0.1},"to":{"yes":["die"]}}
            {"name":"die","box":"remove"}
            {"name":"move","box":"move"}
            """);
        host.Runner.Start(host.Session, new FlowStart { Path = "flows/a.flow", Speed = 0, Ticks = 0, Seed = 9 });
        var first = host.Step(10).Fingerprint;
        host.Step(7);
        var again = host.Runner.Restart(host.Level);
        Assert.Equal((0L, FlowState.Paused, 9L), (host.Wait().Ticks, host.Wait().State, again.Seed));
        Assert.Equal(before, host.State());
        Assert.Equal(first, host.Step(10).Fingerprint);

        // With another seed it is another run.
        Assert.Equal(8, host.Runner.Restart(host.Level, 8).Seed);
        Assert.NotEqual(first, host.Step(10).Fingerprint);
        Assert.Equal(9, host.Runner.Restart(host.Level, 9).Seed);
        Assert.Equal(first, host.Step(10).Fingerprint);

        // After the end as well, as long as nothing else was done.
        Assert.Equal(FlowState.Stopped, host.Runner.Stop(host.Level).State);
        Assert.NotEqual(before, host.State());
        var steps = host.Session.History.Undo.Count;
        host.Runner.Restart(host.Level);
        Assert.Equal(before, host.State());
        host.Runner.Pause(host.Level);
        host.Runner.Stop(host.Level);
        Assert.InRange(host.Session.History.Undo.Count, steps - 1, steps);

        // With a file that is wrong, by the rules it had.
        host.Runner.Start(host.Session, new FlowStart { Path = "flows/a.flow", Speed = 0, Ticks = 0, Seed = 9 });
        host.Step(3);
        host.Write("flows/a.flow", "nothing");
        var status = host.Runner.Restart(host.Level);
        Assert.NotEmpty(status.Rejected);
        Assert.Equal(3, host.Step(3).Ticks);
    }

    [Fact]
    public void AfterOtherWorkARestartWouldLoseSomething_SoItIsRefused()
    {
        using var host = new FlowHost();
        DeterminismTests.Fill(host, 4);
        host.Start("""
            {"fluint_flow":1}
            {"name":"all","box":"find","to":{"out":["go"]}}
            {"name":"go","box":"forward","to":{"out":["move"]}}
            {"name":"move","box":"move"}
            """);
        host.Step(1);
        host.Runner.Stop(host.Level);
        host.Do("""{"op":"create_box","min":[50,0,50],"max":[51,1,51]}""");
        Assert.Equal("changed_since", Assert.Throws<LevelEditException>(() => host.Runner.Restart(host.Level)).Code);
    }

    public sealed class Gate
    {
        private readonly ManualResetEventSlim _inside = new();
        private readonly ManualResetEventSlim _open = new(true);

        public void Close()
        {
            _inside.Reset();
            _open.Reset();
        }

        public void Open()
        {
            _open.Set();
        }

        public bool WaitUntilInside()
        {
            return _inside.Wait(TimeSpan.FromSeconds(20));
        }

        public void Enter()
        {
            _inside.Set();
            _open.Wait(TimeSpan.FromSeconds(20));
        }
    }

    [FlowNode("test-slow", "Waits for the test.")]
    [Out<Number>("out")]
    public sealed class Slow(Gate gate) : IFlowNode
    {
        public void Run(IFlow flow)
        {
            gate.Enter();
            flow.Send("out", new Number(1));
        }
    }
}
