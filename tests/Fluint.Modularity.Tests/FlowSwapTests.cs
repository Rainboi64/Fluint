//
// FlowSwapTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;
using Fluint.Levels.Editor;
using Fluint.Levels.Queries;
using Xunit;

namespace Fluint.Modularity.Tests;

/// <summary>Boxes and the engine are replaced while a flow runs. The lab checks that the old version leaves the memory.</summary>
public class FlowSwapTests
{
    private const string Engine = "Fluint.Flows.Engine";

    private const string Flow = """
        {"fluint_flow":1,"beat":0.1,"grid":{"size":[128,1,128],"layers":{"a":"number"}}}
        {"name":"all","box":"cells","to":{"out":["own.in"]}}
        {"name":"own","box":"test-own","to":{"out":["write.in"]}}
        {"name":"write","box":"write-cells","set":{"layer":"a","own":true}}
        """;

    private static Lab CreateLab()
    {
        var lab = new Lab(services =>
        {
            services.AddModule(typeof(LevelEditor));
            services.AddModule(typeof(LevelQueries));
            services.AddModule(typeof(SolidTriangulator));
        });
        Load(lab, Engine);
        Load(lab, "Fluint.Flows.Boxes");
        return lab;
    }

    /// <summary>The real module, but from the module store, so that it can leave again.</summary>
    internal static void Load(Lab lab, string module, string note = "1")
    {
        var version = lab.Store.AddVersion(module, new Dictionary<string, byte[]>
        {
            [$"{module}.dll"] = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "swapped", $"{module}.dll")),
            ["note.txt"] = Encoding.UTF8.GetBytes(note)
        });
        var report = lab.Swapper.Swap(module, version);
        Assert.True(report.Succeeded, report.ToString());
        Assert.True(report.Unload?.Collected != false, report.ToString());
    }

    private static string Box(int value, string output = "out")
    {
        return $$"""
                 [Fluint.Layer.Flows.FlowNode("test-own", "Sends {{value}}.")]
                 [Fluint.Layer.Flows.Reach(0)]
                 [Fluint.Layer.Flows.In<Fluint.Layer.Flows.Cell>("in")]
                 [Fluint.Layer.Flows.Out<Fluint.Layer.Flows.Cell>("{{output}}")]
                 public sealed class Own : Fluint.Layer.Flows.IFlowNode
                 {
                     public void Run(Fluint.Layer.Flows.IFlow flow)
                     {
                         flow.Output("{{output}}").SendAll(flow.Input("in")).Fill({{value}});
                     }
                 }
                 """;
    }

    private static LevelDocument Start(Lab lab, double speed)
    {
        var level = new LevelDocument();
        var flow = lab.Packet.GetSingleton<IFlowFormat>().Read("flows/a.flow", Encoding.UTF8.GetBytes(Flow));
        lab.Packet.GetSingleton<IFlowRunner>().Start(level.OpenSession("a", LevelUserKind.Agent), new FlowStart { Path = "flows/a.flow", Flow = flow, Speed = speed });
        return level;
    }

    [Fact]
    public void ABoxIsReplacedWhileTheFlowPlays_AndTheRunGoesOn()
    {
        using var lab = CreateLab();
        lab.Swap(Box(3));
        var runner = lab.Packet.GetSingleton<IFlowRunner>();
        var level = Start(lab, 0);
        Until(() => Cell(runner, level) == 3);
        var ticks = runner.GetStatus(level)!.Ticks;

        lab.Swap(Box(8));

        Until(() => Cell(runner, level) == 8);
        var status = runner.GetStatus(level)!;
        Assert.Equal(FlowState.Playing, status.State);
        Assert.True(status.Ticks > ticks);
        runner.Stop(level);
    }

    [Fact]
    public void ABoxThatNoLongerFits_PausesTheRunWithAMessage_UntilItFitsAgain()
    {
        using var lab = CreateLab();
        lab.Swap(Box(3));
        var runner = lab.Packet.GetSingleton<IFlowRunner>();
        var level = Start(lab, 0);
        Until(() => Cell(runner, level) == 3);

        lab.Swap(Box(5, "other"));
        var status = runner.GetStatus(level)!;
        Assert.Equal(FlowState.Paused, status.State);
        Assert.Contains(status.Rejected, problem => problem.Box == "own" && problem.Message.Contains("out"));
        Assert.Equal(3, Cell(runner, level));

        lab.Swap(Box(8));
        runner.Play(level);
        Until(() => Cell(runner, level) == 8);
        Assert.Empty(runner.GetStatus(level)!.Rejected);
        runner.Stop(level);
    }

    [Fact]
    public void TheEngineIsReplaced_AndItsRunsEnd()
    {
        using var lab = CreateLab();
        lab.Swap(Box(3));
        var level = Start(lab, 0);
        Until(() => Cell(lab.Packet.GetSingleton<IFlowRunner>(), level) == 3);

        Load(lab, Engine, "2"); // This checks that the old engine is gone, with its threads.

        var runner = lab.Packet.GetSingleton<IFlowRunner>();
        Assert.Null(runner.GetStatus(level));
        level = Start(lab, 0);
        Until(() => Cell(runner, level) == 3);
        runner.Stop(level);
        Assert.DoesNotContain(lab.Swapper.CheckUnloads(), unload => !unload.Collected);
    }

    private static double Cell(IFlowRunner runner, LevelDocument level)
    {
        // The grid can be read between two ticks only. A run that was paused already stays paused.
        var isPlaying = runner.GetStatus(level)!.State == FlowState.Playing;
        runner.Pause(level);
        runner.Wait(level, TimeSpan.FromSeconds(10));
        var cell = runner.ReadGrid(level, "a")[100];
        if (isPlaying)
        {
            runner.Play(level);
        }

        return cell;
    }

    private static void Until(Func<bool> isSo)
    {
        Assert.True(SpinWait.SpinUntil(isSo, TimeSpan.FromSeconds(10)));
    }
}
