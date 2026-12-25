//
// FlowSwapTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.VirtualFileSystem;
using Fluint.Levels.Editor;
using Fluint.Levels.Queries;
using Fluint.VirtualFileSystem.Base;
using Xunit;

namespace Fluint.Modularity.Tests;

/// <summary>Boxes and the engine are replaced while a flow runs. The lab checks that the old version leaves the memory.</summary>
public class FlowSwapTests
{
    private const string Engine = "Fluint.Scripts.Playing";

    private const string Growing = "Fluint.Growing";

    private const string Flow = """
        {"fluint_flow":1,"beat":0.1,"grid":{"size":[128,1,128],"layers":{"a":"number"}}}
        {"name":"all","box":"cells","to":{"out":["own.in"]}}
        {"name":"own","box":"test-own","to":{"out":["write.in"]}}
        {"name":"write","box":"write-cells","set":{"layer":"a","own":true}}
        """;

    private static Lab CreateLab(LevelWorkspace? workspace = null)
    {
        var lab = new Lab(services =>
        {
            if (workspace != null)
            {
                services.AddInstance(workspace);
                services.AddModule(typeof(FolderFileSystem));
            }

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
                 [Fluint.Layer.Playing.FlowNode("test-own", "Sends {{value}}.")]
                 [Fluint.Layer.Playing.Reach(0)]
                 [Fluint.Layer.Playing.In<Fluint.Layer.Playing.Cell>("in")]
                 [Fluint.Layer.Playing.Out<Fluint.Layer.Playing.Cell>("{{output}}")]
                 public sealed class Own : Fluint.Layer.Playing.IFlowNode
                 {
                     public void Run(Fluint.Layer.Playing.IFlow flow)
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
        lab.Packet.GetSingleton<IFlowRunner>().Start(level.OpenSession("a", LevelUserKind.Agent), new RunStart { Path = "flows/a.flow", Flow = flow, Speed = speed });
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
        Assert.Equal(RunState.Playing, status.State);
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
        Assert.Equal(RunState.Paused, status.State);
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

    [Fact]
    public void WhatHasGrownStays_AndGrowsAgainWithTheNewBox()
    {
        using var lab = CreateLab(new LevelWorkspace(Directory.CreateTempSubdirectory("fluint-growing-").FullName));
        lab.Swap(Sized(1));
        Load(lab, Growing);
        var level = new LevelDocument();
        lab.Packet.GetSingleton<ILevelEditor>().Edit(level.OpenSession("a", LevelUserKind.Agent), "Grow", context =>
        {
            var thing = context.Create("thing", "thing");
            context.Set(thing, Pose.Identity);
            context.Set(thing, new Grown("flows/thing.flow", 1, PropertyMap.Empty));
        });
        lab.Packet.GetSingleton<IVirtualFileSystem>().Write("flows/thing.flow", """
            {"fluint_flow":1}
            {"name":"seed","box":"grown-from","to":{"out":["own.in"]}}
            {"name":"own","box":"test-size","to":{"out":["piece.in"]}}
            {"name":"piece","box":"piece"}
            """u8.ToArray());
        Assert.Equal(1, Width());

        lab.Swap(Sized(2));
        Assert.Equal(2, Width());

        Load(lab, Growing, "2"); // This checks that the old grower is gone, with its threads.
        Assert.Equal(2, Assert.Single(level.Growths.Of(level.IdOf(level.Objects()[0])).Pieces).Size.X); // The form does not wait for the new one.
        Assert.Equal(2, Width());
        lab.Swap(Sized(3));
        Assert.Equal(3, Width());
        Load(lab, Engine, "2");
        Assert.Equal(3, Width());
        Assert.DoesNotContain(lab.Swapper.CheckUnloads(), unload => !unload.Collected);

        float Width()
        {
            var grower = lab.Packet.GetSingleton<IGrower>();
            do
            {
                grower.Update(level);
                Assert.True(grower.Wait(level, Patient.Limit));
            } while (grower.Update(level));

            var growth = level.Growths.Of(level.IdOf(level.Objects()[0]));
            Assert.Null(growth.Problem);
            Assert.False(growth.IsGrowing);
            return Assert.Single(growth.Pieces).Size.X;
        }
    }

    [Fact]
    public void ABoxAndTheSurfacesAreReplacedWhileSomethingGrowsOnABlock()
    {
        using var lab = CreateLab(new LevelWorkspace(Directory.CreateTempSubdirectory("fluint-growing-").FullName));
        lab.Swap(Sized(1));
        Load(lab, Growing);
        var level = new LevelDocument();
        var rock = StableId.None;
        lab.Packet.GetSingleton<ILevelEditor>().Edit(level.OpenSession("a", LevelUserKind.Agent), "Grow", context =>
        {
            var block = context.Create("rock", "rock");
            context.Set(block, new Pose(new Vector3(0, -1, 0), Quaternion.Identity));
            context.Set(block, new SolidShape(Growth.BoxOf(new Piece(new PieceName("rock"), Pose.Identity, new Vector3(100, 3, 100), "", ""))));
            rock = context.Document.IdOf(block);
        });
        lab.Packet.GetSingleton<IVirtualFileSystem>().Write("flows/thing.flow", """
            {"fluint_flow":1}
            {"name":"seed","box":"grown-from","to":{"out":["own.in"]}}
            {"name":"own","box":"test-size","to":{"out":["on.in"]}}
            {"name":"on","box":"on","to":{"out":["piece.in"]}}
            {"name":"piece","box":"piece"}
            """u8.ToArray());
        Paint(40);
        lab.Packet.GetSingleton<IGrower>().Update(level); // It has begun, and nobody waits for it.
        lab.Swap(Sized(2));
        Check(40, 2);
        lab.Packet.GetSingleton<ISurfaces>(); // So that somebody has used the ones that go now.
        Paint(3);
        lab.Packet.GetSingleton<IGrower>().Update(level);
        Load(lab, Growing, "2");
        Check(43, 2);
        Paint(2);
        Check(45, 2);
        Assert.DoesNotContain(lab.Swapper.CheckUnloads(), unload => !unload.Collected);

        void Paint(int count)
        {
            var plan = lab.Packet.GetSingleton<IStrokes>().Plan(level, new Stroke(new Brush("flows/thing.flow", StrokeKind.Point, 1), [new Vector3(0, 2, 0), new Vector3(count - 1, 2, 0)]) { On = [rock] });
            Assert.Equal(count, plan.Length);
            lab.Packet.GetSingleton<ILevelEditor>().Edit(level.OpenSession("b", LevelUserKind.Agent), "Paint", context =>
            {
                foreach (var one in plan)
                {
                    var thing = context.Create(null, "thing");
                    context.Set(thing, one.Pose with { Position = one.Pose.Position + new Vector3(0, 0.25f, 0) });
                    context.Set(thing, new Grown("flows/thing.flow", one.Seed, PropertyMap.Empty));
                    context.Set(thing, one.On);
                }
            });
        }

        void Check(int count, float width)
        {
            var grower = lab.Packet.GetSingleton<IGrower>();
            do
            {
                grower.Update(level);
                Assert.True(grower.Wait(level, Patient.Limit));
            } while (grower.Update(level));

            var things = level.Objects().Where(level.Registry.Has<Grown>).Select(entity => level.Growths.Of(level.IdOf(entity))).ToList();
            Assert.Equal(count, things.Count);
            Assert.All(things, growth => Assert.Null(growth.Problem));
            Assert.All(things, growth => Assert.Equal((width, -0.25f), (Assert.Single(growth.Pieces).Size.X, growth.Pieces[0].Pose.Position.Y)));
        }
    }

    private static string Sized(int size)
    {
        return $$"""
                 [Fluint.Layer.Playing.FlowNode("test-size", "Gives a size of {{size}}.")]
                 [Fluint.Layer.Playing.Reach(0)]
                 [Fluint.Layer.Playing.In<Fluint.Layer.Playing.Space>("in")]
                 [Fluint.Layer.Playing.Out<Fluint.Layer.Playing.Space>("out")]
                 public sealed class Own : Fluint.Layer.Playing.IFlowNode
                 {
                     public void Run(Fluint.Layer.Playing.IFlow flow)
                     {
                         foreach (var space in Fluint.Layer.Playing.FlowExtensions.Read<Fluint.Layer.Playing.Space>(flow, "in"))
                         {
                             Fluint.Layer.Playing.FlowExtensions.Send(flow, "out", space.Sized(new Fluint.Layer.Mathematics.Vector3({{size}}, 1, 1)));
                         }
                     }
                 }
                 """;
    }

    private static double Cell(IFlowRunner runner, LevelDocument level)
    {
        // The grid can be read between two ticks only. A run that was paused already stays paused.
        var isPlaying = runner.GetStatus(level)!.State == RunState.Playing;
        runner.Pause(level);
        runner.Wait(level, Patient.Limit);
        var cell = runner.ReadGrid(level, "a")[100];
        if (isPlaying)
        {
            runner.Play(level);
        }

        return cell;
    }

    private static void Until(Func<bool> isSo, [CallerArgumentExpression(nameof(isSo))] string what = "")
    {
        Patient.Until(isSo, what: what);
    }
}
