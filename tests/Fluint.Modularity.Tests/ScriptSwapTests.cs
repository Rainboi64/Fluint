//
// ScriptSwapTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;
using Fluint.Layer.VirtualFileSystem;
using Fluint.Levels.Editor;
using Fluint.Levels.Queries;
using Fluint.VirtualFileSystem.Base;
using Xunit;

namespace Fluint.Modularity.Tests;

/// <summary>Boxes and the compiler are replaced while a script runs. The lab checks that the old version leaves the memory, with all code that was made from it.</summary>
public class ScriptSwapTests
{
    private const string Engine = "Fluint.Scripts.Engine";

    private const string Script = """
        {"fluint_script":1,"beat":0.1,"grid":{"size":[64,1,64],"cell":1}}
        {"variable":"a","type":"number","per":"cell"}
        {"variable":"n","type":"number"}
        {"name":"all","box":"every-cell","then":"write"}
        {"name":"own","box":"test-own"}
        {"name":"write","box":"set:a","from":{"to":"own"}}
        {"name":"beat","box":"beat","then":"set"}
        {"name":"set","box":"set:n","from":{"to":"own"}}
        """;

    private const string Thing = """
        {"fluint_script":1}
        {"name":"grow","box":"grow-from-point","then":"piece"}
        {"name":"own","box":"test-own"}
        {"name":"piece","box":"make-block","from":{"at":"grow.place","long":"own"}}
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
            services.AddModule(typeof(ItemProperties));
            services.AddModule(typeof(SolidTriangulator));
        });
        GrowingSwapTests.Load(lab, "Fluint.Scripts.Playing");
        GrowingSwapTests.Load(lab, Engine);
        GrowingSwapTests.Load(lab, "Fluint.Scripts.Boxes");
        return lab;
    }

    private static string Box(int value, string type = "double")
    {
        return $$"""
                 public sealed class Own : Fluint.Layer.Scripts.IScriptBoxes
                 {
                     [Fluint.Layer.Scripts.ScriptBox("test-own", "Gives {{value}}.")]
                     public static {{type}} Value() => ({{type}})(object)({{type}}){{(type == "string" ? $"\"{value}\"" : value)}};
                 }
                 """;
    }

    private static LevelDocument Start(Lab lab)
    {
        var level = new LevelDocument();
        var script = lab.Packet.GetSingleton<IScriptFormat>().Read("scripts/a.script", Encoding.UTF8.GetBytes(Script));
        lab.Packet.GetSingleton<IScriptRunner>().Start(level.OpenSession("a", LevelUserKind.Agent), new RunStart { Path = "scripts/a.script", Speed = 0 }, script);
        return level;
    }

    // Null before the first tick, when there are no variables yet.
    private static string? Value(Lab lab, LevelDocument level)
    {
        return lab.Packet.GetSingleton<IRunPlayer>().GetStatus(level)!.Variables.SingleOrDefault(variable => variable.Name == "n")?.Value;
    }

    private static void Until(Func<bool> isSo, [CallerArgumentExpression(nameof(isSo))] string what = "")
    {
        Patient.Until(isSo, what: what);
    }

    [Fact]
    public void ABoxIsReplacedWhileTheScriptPlays_AndTheRunGoesOn()
    {
        using var lab = CreateLab();
        lab.Swap(Box(3));
        var player = lab.Packet.GetSingleton<IRunPlayer>();
        var level = Start(lab);
        Until(() => Value(lab, level) == "3");
        var ticks = player.GetStatus(level)!.Ticks;

        lab.Swap(Box(8));

        Until(() => Value(lab, level) == "8");
        var status = player.GetStatus(level)!;
        Assert.Equal(RunState.Playing, status.State);
        Assert.True(status.Ticks > ticks);

        // One that no longer fits pauses the run until it fits again.
        lab.Swap(Box(5, "string"));
        status = player.Wait(level, Patient.Limit);
        Assert.Equal(RunState.Paused, status.State);
        Assert.Contains(status.Rejected, problem => problem.Message.Contains("needs a number", StringComparison.Ordinal));

        lab.Swap(Box(9));
        player.Play(level);
        Until(() => Value(lab, level) == "9");
        player.Stop(level);
        Assert.DoesNotContain(lab.Swapper.CheckUnloads(), unload => !unload.Collected);
    }

    [Fact]
    public void SeveralRunsGoOnTogether()
    {
        using var lab = CreateLab();
        lab.Swap(Box(3));
        var player = lab.Packet.GetSingleton<IRunPlayer>();
        var level = Start(lab);
        var script = lab.Packet.GetSingleton<IScriptFormat>().Read("scripts/a.script", Encoding.UTF8.GetBytes(Script));
        lab.Packet.GetSingleton<IScriptRunner>().Start(level.Sessions.First(), new RunStart { Path = "scripts/a.script", Speed = 1 }, script);
        Until(() => Values() is ["3", "3"]);

        lab.Swap(Box(8));

        Until(() => Values() is ["8", "8"]);
        Assert.All(player.GetAll(level), status => Assert.Equal(RunState.Playing, status.State));
        player.All(level, run => player.Stop(run));
        Assert.DoesNotContain(lab.Swapper.CheckUnloads(), unload => !unload.Collected);

        // A run that has not ticked yet has no variables, and gives nothing.
        string[] Values()
        {
            return [.. player.GetAll(level).SelectMany(status => status.Variables).Where(variable => variable.Name == "n").Select(variable => variable.Value)];
        }
    }

    [Fact]
    public void TheCompilerIsReplaced()
    {
        using var lab = CreateLab();
        lab.Swap(Box(3));
        var level = Start(lab);
        Until(() => Value(lab, level) == "3");

        GrowingSwapTests.Load(lab, Engine, "2"); // This checks that the old one is gone.

        Assert.Null(lab.Packet.GetSingleton<IRunPlayer>().GetStatus(level)); // Its runs end with it.
        level = Start(lab);
        Until(() => Value(lab, level) == "3");
        lab.Packet.GetSingleton<IRunPlayer>().Stop(level);
        Assert.DoesNotContain(lab.Swapper.CheckUnloads(), unload => !unload.Collected);
    }

    [Fact]
    public void ScriptsOnObjectsGoOnWithTheNewBox_AndEndWithTheirEngine()
    {
        using var lab = CreateLab(new LevelWorkspace(Directory.CreateTempSubdirectory("fluint-objects-").FullName));
        GrowingSwapTests.Load(lab, "Fluint.Machines.Runner");
        lab.Swap(Box(3));
        lab.Packet.GetSingleton<IVirtualFileSystem>().Write("scripts/up.script", Encoding.UTF8.GetBytes("""
            {"fluint_script":1,"beat":0.1}
            {"name":"beat","box":"beat","then":"up"}
            {"name":"itself","box":"own-block"}
            {"name":"higher","box":"go","from":{"from":"itself","up":"own"}}
            {"name":"own","box":"test-own"}
            {"name":"up","box":"move-block","from":{"block":"itself","to":"higher"}}
            """));
        var level = new LevelDocument();
        var stone = level.Registry.Create();
        level.Registry.Set(stone, new ObjectName("stone"));
        level.Registry.Set(stone, Pose.Identity);
        level.Registry.Set(stone, new SolidShape(Growth.BoxOf(new Piece(new PieceName("box"), Pose.Identity, new Vector3(1, 1, 1), "", ""))));
        level.Registry.Set(stone, new ObjectScripts([new ObjectScript("scripts/up.script", PropertyMap.Empty)]));
        Assert.Equal(6, Height(0.25), 3);

        lab.Swap(Box(1));
        Assert.Equal(8, Height(0.45), 3);

        foreach (var engine in new[] { Engine, "Fluint.Scripts.Playing" })
        {
            GrowingSwapTests.Load(lab, engine, "2"); // This checks that the old one is gone.
            lab.Packet.GetSingleton<ILevelRunner>().Update(level); // As every picture does.
            Assert.Equal(MotionState.Stopped, level.Motion.State);
            Assert.Equal(0, level.Motion.PoseOf(stone, Pose.Identity).Position.Y);
            Assert.Equal(2, Height(0.25), 3);
        }

        lab.Packet.GetSingleton<ILevelRunner>().Stop(level);
        Assert.DoesNotContain(lab.Swapper.CheckUnloads(), unload => !unload.Collected);

        float Height(double time)
        {
            lab.Packet.GetSingleton<ILevelRunner>().RunTo(level, time);
            return level.Motion.PoseOf(stone, Pose.Identity).Position.Y;
        }
    }

    [Fact]
    public void WhatScriptsLetFall_GoesOnFalling_WhenTheCollisionsOrTheBoxesAreReplaced()
    {
        const string bodies = "Fluint.Machines.Bodies";
        using var lab = CreateLab(new LevelWorkspace(Directory.CreateTempSubdirectory("fluint-falling-").FullName));
        GrowingSwapTests.Load(lab, "Fluint.Machines.Runner");
        LooseSwapTests.Load(lab, bodies, "1");
        lab.Packet.GetSingleton<IVirtualFileSystem>().Write("scripts/drop.script", Encoding.UTF8.GetBytes("""
            {"fluint_script":1}
            {"name":"start","box":"start","then":"table"}
            {"name":"table","box":"make-block","set":{"at":[0,0,0],"long":1,"thick":4},"then":"stone"}
            {"name":"stone","box":"make-block","set":{"at":[0,10,0],"long":1,"thick":1},"then":"loose"}
            {"name":"loose","box":"set-property:loose","from":{"item":"stone.block"},"set":{"to":true}}
            """));
        var level = new LevelDocument();
        var post = level.Registry.Create();
        level.Registry.Set(post, new ObjectName("post"));
        level.Registry.Set(post, Pose.At(new Vector3(20, 0, 0)));
        level.Registry.Set(post, new SolidShape(Growth.BoxOf(new Piece(new PieceName("box"), Pose.Identity, new Vector3(1, 1, 1), "", ""))));
        level.Registry.Set(post, new ObjectScripts([new ObjectScript("scripts/drop.script", PropertyMap.Empty)]));
        var before = Height(0.5);
        Assert.InRange(before, 8, 10);

        LooseSwapTests.Load(lab, bodies, "2");
        Assert.Equal(before - 9.81 * 0.75 * 0.5, Height(1), 0.1);
        GrowingSwapTests.Load(lab, "Fluint.Scripts.Boxes", "2");
        var rest = Height(4);
        Assert.Equal(MotionState.Paused, level.Motion.State);
        Assert.Equal(0, level.Motion.Things.Single(thing => thing.IsLoose).Speed.Length(), 0.01);
        LooseSwapTests.Load(lab, bodies, "3");
        Assert.Equal(rest, Height(5), 0.002);
        lab.Packet.GetSingleton<ILevelRunner>().Stop(level);
        Assert.Empty(level.Motion.Things);
        Assert.DoesNotContain(lab.Swapper.CheckUnloads(), unload => !unload.Collected);

        float Height(double time)
        {
            lab.Packet.GetSingleton<ILevelRunner>().RunTo(level, time);
            Assert.Null(level.Motion.Message);
            return level.Motion.Things.Single(thing => thing.IsLoose).Pose.Position.Y;
        }
    }

    [Fact]
    public void AKeyStaysHeld_WhenTheBoxesAreReplaced()
    {
        using var lab = CreateLab(new LevelWorkspace(Directory.CreateTempSubdirectory("fluint-keys-").FullName));
        GrowingSwapTests.Load(lab, "Fluint.Machines.Runner");
        lab.Packet.GetSingleton<IVirtualFileSystem>().Write("scripts/rise.script", Encoding.UTF8.GetBytes("""
            {"fluint_script":1}
            {"variable":"Downs","type":"whole"}
            {"variable":"Held","type":"whole"}
            {"name":"key","box":"key","set":{"key":"W"},"then":{"goes_down":"count"}}
            {"name":"count","box":"increase:Downs"}
            {"name":"step","box":"every-step","then":"if"}
            {"name":"held","box":"is-key-held","set":{"key":"W"}}
            {"name":"if","box":"if","from":{"is":"held"},"then":{"yes":"more"}}
            {"name":"more","box":"increase:Held"}
            """));
        var level = new LevelDocument();
        var stone = level.Registry.Create();
        level.Registry.Set(stone, new ObjectName("stone"));
        level.Registry.Set(stone, Pose.Identity);
        level.Registry.Set(stone, new SolidShape(Growth.BoxOf(new Piece(new PieceName("box"), Pose.Identity, new Vector3(1, 1, 1), "", ""))));
        level.Registry.Set(stone, new ObjectScripts([new ObjectScript("scripts/rise.script", PropertyMap.Empty)]));
        var clock = lab.Packet.GetSingleton<ILevelRunner>();
        var keys = lab.Packet.GetSingleton<ILevelKeys>();
        clock.RunTo(level, 0.1);
        keys.Take(level, new MotionId(level.IdOf(stone)));
        keys.Press(level, [Key.W]);
        clock.RunTo(level, 0.5);
        var before = Held();
        Assert.Equal("1", Of("Downs"));
        Assert.InRange(before, 40, 50);

        GrowingSwapTests.Load(lab, "Fluint.Scripts.Boxes", "2");
        clock.RunTo(level, 1);
        Assert.Equal("1", Of("Downs")); // It was never let go.
        Assert.Equal(before + 60, Held());
        keys.Press(level, []);
        clock.RunTo(level, 1.5);
        Assert.InRange(Held(), before + 60, before + 61);
        clock.Stop(level);
        Assert.DoesNotContain(lab.Swapper.CheckUnloads(), unload => !unload.Collected);

        int Held()
        {
            return int.Parse(Of("Held"), System.Globalization.CultureInfo.InvariantCulture);
        }

        string Of(string variable)
        {
            var actor = Assert.Single(lab.Packet.GetSingleton<ILevelScripts>().Inspect(level).Actors);
            Assert.Empty(actor.Problems);
            return actor.Variables.Single(one => one.Name == variable).Value;
        }
    }

    [Fact]
    public void SharedValuesStayWhenABoxIsReplaced_AndEndWithTheirEngine()
    {
        using var lab = CreateLab(new LevelWorkspace(Directory.CreateTempSubdirectory("fluint-shared-").FullName));
        GrowingSwapTests.Load(lab, "Fluint.Machines.Runner");
        lab.Swap(Box(3));
        foreach (var name in new[] { "a", "b" })
        {
            lab.Packet.GetSingleton<IVirtualFileSystem>().Write($"scripts/{name}.script", Encoding.UTF8.GetBytes("""
                {"fluint_script":1,"beat":0.1,"grid":{"name":"ground","size":[64,1,64],"cell":1}}
                {"variable":"Water","type":"number","per":"cell","of":"level"}
                {"variable":"Sum","type":"number","of":"level"}
                {"name":"all","box":"every-cell","then":"more"}
                {"name":"own","box":"test-own"}
                {"name":"more","box":"increase:Water","from":{"by":"own"}}
                {"name":"beat","box":"beat","then":"sum"}
                {"name":"sum","box":"increase:Sum","from":{"by":"own"}}
                """));
        }

        var level = new LevelDocument();
        var stone = level.Registry.Create();
        level.Registry.Set(stone, new ObjectName("stone"));
        level.Registry.Set(stone, Pose.Identity);
        level.Registry.Set(stone, new SolidShape(Growth.BoxOf(new Piece(new PieceName("box"), Pose.Identity, new Vector3(1, 1, 1), "", ""))));
        level.Registry.Set(stone, new ObjectScripts([new ObjectScript("scripts/a.script", PropertyMap.Empty), new ObjectScript("scripts/b.script", PropertyMap.Empty)]));
        Assert.Equal((12, "12"), At(0.25));

        lab.Swap(Box(1));
        Assert.Equal((16, "16"), At(0.45)); // What was there is kept, and grows by the new box.

        GrowingSwapTests.Load(lab, Engine, "2"); // This checks that the old one is gone.
        lab.Packet.GetSingleton<ILevelRunner>().Update(level);
        Assert.Null(level.Values.FieldOf("Water"));
        Assert.Null(level.Values.ValueOf("Sum"));
        Assert.Equal((4, "4"), At(0.25));

        lab.Packet.GetSingleton<ILevelRunner>().Stop(level);
        Assert.DoesNotContain(lab.Swapper.CheckUnloads(), unload => !unload.Collected);

        (float Water, string? Sum) At(double time)
        {
            lab.Packet.GetSingleton<ILevelRunner>().RunTo(level, time);
            var cells = (float[])level.Values.FieldOf("Water")!.Cells;
            Assert.Equal(cells.Min(), cells.Max());
            return (cells[0], level.Values.ValueOf("Sum"));
        }
    }

    [Fact]
    public void WhatHasGrownGrowsWithTheNewBox()
    {
        using var lab = CreateLab(new LevelWorkspace(Directory.CreateTempSubdirectory("fluint-growing-").FullName));
        lab.Swap(Box(1));
        lab.Packet.GetSingleton<IVirtualFileSystem>().Write("scripts/thing.script", Encoding.UTF8.GetBytes(Thing));
        Assert.Equal(1, Length());
        lab.Swap(Box(2));
        Assert.Equal(2, Length());
        GrowingSwapTests.Load(lab, Engine, "2");
        Assert.Equal(2, Length());
        Assert.DoesNotContain(lab.Swapper.CheckUnloads(), unload => !unload.Collected);

        float Length()
        {
            var grown = lab.Packet.GetSingleton<IGrowthCalculator>().Grow(new GrowthStart("scripts/thing.script", 1, PropertyMap.Empty, GrownFrom.Point), null, CancellationToken.None);
            return Assert.Single(grown.Pieces).Size.Y;
        }
    }
}
