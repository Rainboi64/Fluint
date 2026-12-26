//
// KeyTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.IO;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;
using Xunit;

namespace Fluint.Scripts.Tests;

/// <summary>Scripts that hear keys while a level plays.</summary>
public sealed class KeyTests : IDisposable
{
    private const string Cart = """
        {"fluint_script":1}
        {"name":"step","box":"every-step","then":"left"}
        {"name":"gas","box":"key-axis","set":{"back":"S","forward":"W"}}
        {"name":"turns","box":"times","from":{"a":"gas"},"set":{"b":-120}}
        {"name":"left","box":"set-motor-speed","set":{"joint":"back-1"},"from":{"speed":"turns"},"then":"right"}
        {"name":"right","box":"set-motor-speed","set":{"joint":"back-2"},"from":{"speed":"turns"}}
        {"name":"space","box":"key","set":{"key":"Space"},"then":{"goes_down":"brake 1","goes_up":"free 1"}}
        {"name":"brake 1","box":"set-joint-friction","set":{"joint":"front-1","friction":300},"then":"brake 2"}
        {"name":"brake 2","box":"set-joint-friction","set":{"joint":"front-2","friction":300}}
        {"name":"free 1","box":"set-joint-friction","set":{"joint":"front-1","friction":0},"then":"free 2"}
        {"name":"free 2","box":"set-joint-friction","set":{"joint":"front-2","friction":0}}
        """;

    // Goes to 30 degrees while a key is held.
    private const string Arm = """
        {"fluint_script":1}
        {"variable":"Key","type":"text","setting":true,"default":"W"}
        {"name":"which","box":"get:Key"}
        {"name":"key","box":"key","from":{"key":"which"},"then":{"goes_down":"there","goes_up":"back"}}
        {"name":"there","box":"set-motor-place","set":{"joint":"slew","place":30}}
        {"name":"back","box":"set-motor-speed","set":{"joint":"slew","speed":0}}
        """;

    // Writes down what it hears, one letter each.
    private const string Diary = """
        {"fluint_script":1}
        {"variable":"Heard","type":"text"}
        {"variable":"Steps","type":"whole"}
        {"name":"step","box":"every-step","then":"count"}
        {"name":"count","box":"increase:Steps"}
        {"name":"taken","box":"taken-over","then":"write t"}
        {"name":"given","box":"given-back","then":"write g"}
        {"name":"key","box":"key","set":{"key":"E"},"then":{"goes_down":"write d","goes_up":"write u"}}
        {"name":"so far","box":"get:Heard"}
        {"name":"t","box":"join-texts","from":{"a":"so far"},"set":{"b":"t"}}
        {"name":"g","box":"join-texts","from":{"a":"so far"},"set":{"b":"g"}}
        {"name":"d","box":"join-texts","from":{"a":"so far"},"set":{"b":"d"}}
        {"name":"u","box":"join-texts","from":{"a":"so far"},"set":{"b":"u"}}
        {"name":"write t","box":"set:Heard","from":{"to":"t"}}
        {"name":"write g","box":"set:Heard","from":{"to":"g"}}
        {"name":"write d","box":"set:Heard","from":{"to":"d"}}
        {"name":"write u","box":"set:Heard","from":{"to":"u"}}
        """;

    private readonly ScriptHost _host = new();

    // A cart with four wheels on a floor. The two at the back have motors that hold still, and beside it a crane arm on a post.
    public KeyTests()
    {
        _host.Write("scripts/cart.script", Cart);
        _host.Write("scripts/arm.script", Arm);
        _host.Write("scripts/diary.script", Diary);
        _host.Do("""
            [{"op": "create_box", "name": "floor", "min": [-60, -1, -20], "max": [60, 0, 20]},
             {"op": "create_box", "name": "bed", "min": [-1, 0.4, -0.5], "max": [1, 0.6, 0.5]},
             {"op": "create_cylinder", "name": "wheel-1", "min": [-1, 0, 0.55], "max": [-0.4, 0.6, 0.75], "axis": "z", "sides": 32},
             {"op": "create_cylinder", "name": "wheel-2", "min": [-1, 0, -0.75], "max": [-0.4, 0.6, -0.55], "axis": "z", "sides": 32},
             {"op": "create_cylinder", "name": "wheel-3", "min": [0.4, 0, 0.55], "max": [1, 0.6, 0.75], "axis": "z", "sides": 32},
             {"op": "create_cylinder", "name": "wheel-4", "min": [0.4, 0, -0.75], "max": [1, 0.6, -0.55], "axis": "z", "sides": 32},
             {"op": "create_joint", "kind": "hinge", "name": "back-1", "part": "wheel-1", "on": "bed", "at": [-0.7, 0.3, 0], "axis": [0, 0, 1], "speed": 0, "strongest": 200},
             {"op": "create_joint", "kind": "hinge", "name": "back-2", "part": "wheel-2", "on": "bed", "at": [-0.7, 0.3, 0], "axis": [0, 0, 1], "speed": 0, "strongest": 200},
             {"op": "create_joint", "kind": "hinge", "name": "front-1", "part": "wheel-3", "on": "bed", "at": [0.7, 0.3, 0], "axis": [0, 0, 1]},
             {"op": "create_joint", "kind": "hinge", "name": "front-2", "part": "wheel-4", "on": "bed", "at": [0.7, 0.3, 0], "axis": [0, 0, 1]},
             {"op": "set_loose", "objects": ["bed"]},
             {"op": "create_box", "name": "post", "min": [9.5, 0, 9.5], "max": [10.5, 5, 10.5]},
             {"op": "create_box", "name": "arm", "min": [9.5, 5, 9.5], "max": [14, 5.5, 10.5]},
             {"op": "create_joint", "kind": "hinge", "name": "slew", "part": "arm", "on": "post", "at": [10, 5, 10], "axis": [0, 1, 0], "speed": 0},
             {"op": "add_script", "objects": ["bed"], "script": "cart"},
             {"op": "add_script", "objects": ["arm"], "script": "arm"}]
            """);
    }

    private LevelDocument Level => _host.Level;

    private LevelMotion Motion => Level.Motion;

    private ILevelRunner Clock => _host.Packet.GetSingleton<ILevelRunner>();

    private IMachines Machines => _host.Packet.GetSingleton<IMachines>();

    private ILevelScripts Scripts => _host.Packet.GetSingleton<ILevelScripts>();

    private ILevelKeys Keys => _host.Packet.GetSingleton<ILevelKeys>();

    public void Dispose()
    {
        _host.Dispose();
    }

    private MotionId Id(string name)
    {
        return new MotionId(Level.IdOf(Level.FindByName(name).Single()));
    }

    private Vector3 At(string name)
    {
        var entity = Level.FindByName(name).Single();
        return Motion.PoseOf(entity, Level.PoseOf(entity)).Position;
    }

    private double Angle(string name)
    {
        return Machines.Read(Level, Id(name).Object).Value!.Value;
    }

    private void Run(double seconds)
    {
        Clock.RunTo(Level, seconds);
        Assert.Null(Motion.Message);
        Assert.All(Scripts.Inspect(Level).Actors, actor => Assert.Empty(actor.Problems));
    }

    private void Steps(int count = 1)
    {
        Run((Motion.Step + count) * LevelMotion.TimeStep);
    }

    private string Value(string name, string variable, string script = "diary")
    {
        return Assert.Single(Scripts.Inspect(Level).Actors, actor => actor.Name == name && actor.Script.Contains(script)).Variables.Single(one => one.Name == variable).Value;
    }

    [Fact]
    public void AHeldKeyDrivesAndLettingGoStops()
    {
        Assert.True(Keys.Take(Level, Id("bed")));
        var from = At("bed");
        Run(0.5);
        Assert.Equal(from.X, At("bed").X, 0.01);

        Keys.Press(Level, [Key.W]);
        Run(3);
        var there = At("bed").X;
        Assert.InRange(there - from.X, 4, 10); // 120 turns a minute with 0.3 m are 3.8 m/s.

        Keys.Press(Level, []);
        Run(5);
        var stands = At("bed").X;
        Run(6);
        Assert.Equal(stands, At("bed").X, 0.01);

        Keys.Press(Level, [Key.S]);
        Run(8);
        Assert.True(At("bed").X < stands - 3);
    }

    [Fact]
    public void KeysThatPullBothWaysHoldStill()
    {
        Keys.Take(Level, Id("wheel-3")); // Any part of it.
        Keys.Press(Level, [Key.W, Key.S]);
        Run(2);
        Assert.Equal(0, At("bed").X, 0.01);
    }

    [Fact]
    public void OnlyWhatIsTakenOverHearsThem()
    {
        Keys.Take(Level, Id("bed"));
        Keys.Press(Level, [Key.W]);
        Run(1);
        Assert.Equal(0, Angle("slew"), 1e-9);

        // The other one hears the next key, and the first one is as the level says.
        Keys.Take(Level, Id("arm"));
        Run(1.1);
        Assert.Equal(0, Angle("slew"), 1e-9);
        Keys.Press(Level, [Key.W]);
        Run(6);
        Assert.Equal(30, Angle("slew"), 1e-6);
        Assert.Equal(0, Machines.Read(Level, Id("back-1").Object).Motor);
        Keys.LetGo(Level);
        Run(12);
        Assert.Null(Motion.Taken);
        Assert.Null(Machines.Read(Level, Id("slew").Object).GoesTo);
    }

    [Fact]
    public void AKeyCountsInTheVeryStep()
    {
        Keys.Take(Level, Id("bed"));
        Run(0.5);
        Assert.Null(Machines.Read(Level, Id("front-1").Object).Friction);
        Keys.Press(Level, [Key.Space]);
        Steps();
        Assert.Equal(300, Machines.Read(Level, Id("front-1").Object).Friction);
        Keys.Press(Level, []);
        Steps();
        Assert.Null(Machines.Read(Level, Id("front-1").Object).Friction);
    }

    [Fact]
    public void TheSameKeysInTheSameStepsGiveTheSameResult()
    {
        Keys.Take(Level, Id("bed"));
        Keys.Press(Level, [Key.W], 0.25, 1.5);
        Keys.Press(Level, [Key.Space], 1, 1);
        Assert.Equal(["", "W", "W Space", "Space", ""], Motion.KeyMoments.Select(moment => string.Join(" ", moment.Keys.OrderByDescending(key => key == Key.W).Select(KeyNames.Of))));
        Run(2);
        var half = At("bed");
        Run(4);
        var there = Motion.PartOf(Level.FindByName("bed").Single())!.Motion;
        Assert.True(half.X > 1);

        // An earlier time presses them again, and what was pressed after it is forgotten.
        Run(2);
        Assert.Equal(half, At("bed"));
        Run(4);
        Assert.Equal(there, Motion.PartOf(Level.FindByName("bed").Single())!.Motion);

        // As a person would, one after the other.
        Clock.Stop(Level);
        Assert.Empty(Motion.KeyMoments);
        Keys.Take(Level, Id("bed"));
        foreach (var (time, keys) in ((double, Key[])[])[(0.25, [Key.W]), (1, [Key.W, Key.Space]), (1.75, [Key.Space]), (2, [])])
        {
            Run(time);
            Keys.Press(Level, keys);
            Keys.Press(Level, keys);
        }

        Run(4);
        Assert.Equal(there, Motion.PartOf(Level.FindByName("bed").Single())!.Motion);
    }

    [Fact]
    public void AThrowInTheStepOfAKeyIsNotLost()
    {
        Keys.Take(Level, Id("bed"));
        Run(0.5);
        Keys.Press(Level, [Key.W]);
        Assert.True(_host.Packet.GetSingleton<ILevelHand>().Fling(Level, Id("bed"), At("bed"), new Vector3(0, 5, 0)));
        Run(0.75);
        Assert.True(At("bed").Y > 0.9f, $"{At("bed").Y}");
    }

    // The sample samples/machines/crane.json: a crate is taken, lifted, brought to a stand and put down, with nothing but keys.
    [Fact]
    public void ACraneLiftsWithKeys()
    {
        using var host = new ScriptHost();
        var samples = Path.Combine(AppContext.BaseDirectory, "samples", "machines");
        host.Write("scripts/crane.script", File.ReadAllText(Path.Combine(samples, "crane.script")));
        foreach (var file in Directory.GetFiles(samples, "*.material"))
        {
            host.Write($"materials/{Path.GetFileName(file)}", File.ReadAllText(file));
        }

        host.Do(File.ReadAllText(Path.Combine(samples, "crane.json")));
        Assert.Empty(host.Packet.GetSingleton<IMachines>().Inspect(host.Level).Problems);
        var crate = host.Level.FindByName("crate").Single();
        var keys = host.Packet.GetSingleton<ILevelKeys>();
        var tower = host.Level.FindByName("boom").Single();
        keys.Take(host.Level, new MotionId(host.Level.IdOf(tower)));
        CraneKeys(keys, host.Level);
        var highest = 0f;
        for (var time = 0.5; time <= 24; time += 0.5)
        {
            host.Packet.GetSingleton<ILevelRunner>().RunTo(host.Level, time);
            Assert.Null(host.Level.Motion.Message);
            highest = Math.Max(highest, host.Level.Motion.PoseOf(crate, host.Level.PoseOf(crate)).Position.Y);
        }

        var at = host.Level.Motion.PoseOf(crate, host.Level.PoseOf(crate)).Position;
        Assert.True(highest > 1.8f, $"{highest}");
        Assert.True(at.X is > 1.7f and < 3.3f && at.Z is > -5.6f and < -4 && Math.Abs(at.Y - 1.3f) < 0.05f, $"{at}");
    }

    internal static void CraneKeys(ILevelKeys keys, LevelDocument level)
    {
        foreach (var (key, from, to) in ((Key, double, double)[])
                 [(Key.Space, 0, 3), (Key.Down, 0.8, 2), (Key.Up, 4.5, 6.3), (Key.A, 6.5, 10.25), (Key.W, 8, 8.4), (Key.Down, 12, 12.6), (Key.Space, 14, 17), (Key.Up, 15, 16.5)])
        {
            keys.Press(level, [key], from, to - from);
        }
    }

    // A name is what people see, what commands take and what files of scripts have, so each has to lead back to its key.
    [Fact]
    public void EveryKeyIsFoundByItsName()
    {
        var all = Enum.GetValues<Key>().Distinct().Where(key => key != Key.Unknown).ToList();
        Assert.All(all, key =>
        {
            Assert.True(KeyNames.TryParse(KeyNames.Of(key), out var found) && found == key, $"{key}");
            Assert.True(KeyNames.TryParse($" {key} ".ToUpperInvariant(), out found) && found == key, $"{key}");
        });
        Assert.False(KeyNames.TryParse("nothing", out _));
    }

    [Fact]
    public void ItHearsWhoTakesItOverAndGivesItBack()
    {
        _host.Do("""{"op": "add_script", "objects": ["wheel-3"], "script": "diary"}""");
        Run(0.1);
        Assert.Equal("\"\"", Value("wheel-3", "Heard"));
        Assert.Equal("12", Value("wheel-3", "Steps"));
        Keys.Take(Level, Id("bed"));
        Steps();
        Assert.Equal("\"t\"", Value("wheel-3", "Heard"));
        Keys.Press(Level, [Key.E, Key.W]);
        Steps();
        Assert.Equal("\"td\"", Value("wheel-3", "Heard"));
        Steps(5);
        Assert.Equal("\"td\"", Value("wheel-3", "Heard"));
        Keys.LetGo(Level);
        Steps();
        Assert.Equal("\"tdug\"", Value("wheel-3", "Heard"));

        // Somebody else's keys are not for it.
        Keys.Take(Level, Id("arm"));
        Keys.Press(Level, [Key.E]);
        Steps(3);
        Assert.Equal("\"tdug\"", Value("wheel-3", "Heard"));
        Assert.Equal(Motion.Step, long.Parse(Value("wheel-3", "Steps")));
    }

    [Fact]
    public void AScriptTakesSomethingOver_WithACamera_AndGivesItBack()
    {
        _host.Write("scripts/game.script", """
            {"fluint_script":1}
            {"name":"start","box":"start","then":"take"}
            {"name":"cart","box":"find-block","set":{"name":"bed"}}
            {"name":"take","box":"take-over","from":{"block":"cart"},"then":"camera"}
            {"name":"camera","box":"follow-with-camera","from":{"block":"cart"},"set":{"distance":7,"height":3,"soft":0.2}}
            """);
        _host.Write("scripts/out.script", """
            {"fluint_script":1}
            {"name":"key","box":"key","set":{"key":"F"},"then":{"goes_down":"back"}}
            {"name":"back","box":"give-back"}
            """);
        _host.Do("""[{"op": "add_script", "objects": ["post"], "script": "game"}, {"op": "add_script", "objects": ["bed"], "script": "out"}, {"op": "add_script", "objects": ["bed"], "script": "diary"}]""");
        Run(0.1);
        Assert.Equal((Id("bed"), true), (Motion.Taken, Motion.IsTakenByScript));
        Assert.Equal(new MotionCamera(Id("bed"), 7, 3, 0.2), Motion.Camera);
        Assert.Equal("\"t\"", Value("bed", "Heard"));
        Keys.Press(Level, [Key.E], 0.1, 5);
        Keys.Press(Level, [Key.W], 0.1, 1);
        Keys.Press(Level, [Key.F], 1.5, 0.1);
        Run(1.4);
        var at = At("bed");
        Assert.True(at.X > 1);
        Run(3);
        Assert.Null(Motion.Taken);
        Assert.Null(Motion.Camera);
        Assert.Equal("\"tdug\"", Value("bed", "Heard"));
        var end = Motion.PartOf(Level.FindByName("bed").Single())!.Motion;

        // What scripts take over is found out again, and what a person pressed is pressed again.
        Run(1.4);
        Assert.Equal((Id("bed"), at), (Motion.Taken, At("bed")));
        Keys.Press(Level, [Key.E, Key.F], 0.1, 0.1); // What was pressed later is forgotten.
        Run(3);
        Assert.Null(Motion.Taken);
        Assert.Equal(end, Motion.PartOf(Level.FindByName("bed").Single())!.Motion);
    }

    [Fact]
    public void AScriptOnTheGroupAroundItHearsThem()
    {
        _host.Do("""[{"op": "group", "objects": ["bed", "wheel-1", "wheel-2", "wheel-3", "wheel-4"], "name": "whole cart"}, {"op": "add_script", "objects": ["whole cart"], "script": "diary"}]""");
        Assert.Equal([Key.W, Key.S, Key.E, Key.Space], Scripts.KeysOf(Level, Id("wheel-4"))!.OrderBy(key => Array.IndexOf([Key.W, Key.S, Key.E, Key.Space], key)));
        Keys.Take(Level, Id("wheel-4"));
        Keys.Press(Level, [Key.E]);
        Steps(2);
        Assert.Equal("\"td\"", Value("whole cart", "Heard"));
    }

    // The script is one file, and it means the wheels of whichever cart it is on.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACopiedCartDrivesByItself(bool again)
    {
        const string cart = """["bed", "wheel-1", "wheel-2", "wheel-3", "wheel-4", "back-1", "back-2", "front-1", "front-2"]""";
        _host.Do($$"""{"op": "duplicate", "objects": {{cart}}, "offset": [0, 0, 5]}""");
        var copy = "bed-1";
        if (again)
        {
            var known = Level.Objects().ToHashSet();
            var ids = string.Join(", ", known.Where(entity => Level.Registry.Has<CopiedTogether>(entity)).Select(entity => $"\"{Level.IdOf(entity)}\""));
            _host.Do($$"""{"op": "duplicate", "objects": [{{ids}}], "offset": [0, 0, 5]}""");
            copy = Level.NameOf(Level.Objects().Single(entity => !known.Contains(entity) && Level.Registry.Has<ObjectScripts>(entity)));
        }

        var others = again ? ["bed", "bed-1"] : new[] { "bed" };
        Run(0.1);
        Keys.Take(Level, Id(copy));
        Keys.Press(Level, [Key.W]);
        Run(3);
        Assert.True(At(copy).X > 1, $"{copy} is at {At(copy)}.");
        Assert.All(others, other => Assert.Equal(0, At(other).X, 0.01));
        Keys.Take(Level, Id("bed"));
        Keys.Press(Level, [Key.W]);
        var before = At(copy).X;
        Run(6);
        Assert.True(At("bed").X > 1);
        Assert.True(At(copy).X - before < 6, "The keys were taken from it.");
    }

    [Fact]
    public void WhatASettingPointsAt_ComesAlongWithACopy()
    {
        _host.Write("scripts/one.script", """
            {"fluint_script":1}
            {"variable":"Wheel","type":"block","setting":true}
            {"name":"start","box":"start","then":"turn"}
            {"name":"wheel","box":"get:Wheel"}
            {"name":"turn","box":"set-property:motor.speed","from":{"item":"wheel"},"set":{"to":60}}
            """);
        _host.Do("""
            [{"op": "remove_script", "objects": ["bed"], "script": "cart"}, {"op": "add_script", "objects": ["arm"], "script": "one", "settings": {"Wheel": "slew"}},
             {"op": "duplicate", "objects": ["post", "arm", "slew"], "offset": [0, 0, -20]},
             {"op": "remove_script", "objects": ["arm"], "script": "one"}]
            """);
        var turned = Level.NameOf(Level.Objects().Single(entity => Level.NameOf(entity).StartsWith("slew-", StringComparison.Ordinal)));
        Assert.Contains(turned, Scripts.SettingsOf(Level, Level.FindByName("arm-1").Single()).Single(setting => setting.Variable.Name == "Wheel").Value);
        Run(0.25);
        Assert.Equal(0, Angle("slew"), 1e-6);
        Assert.NotEqual(0, Angle(turned), 1.0);
        Assert.Equal("unknown_object", _host.Editor.ExecuteJson(_host.Session, """{"op": "set_script", "objects": ["arm-1"], "script": "one", "set": {"Wheel": "nowhere"}}""").Error!.Code);
    }

    [Fact]
    public void EachCopyOfAPrefabHearsItsOwnKeys()
    {
        _host.Write("scripts/lift.script", """
            {"fluint_script":1}
            {"variable":"Up","type":"text","setting":true,"default":"E"}
            {"variable":"Fast","type":"number","setting":true,"default":1}
            {"name":"key","box":"get:Up"}
            {"name":"fast","box":"get:Fast"}
            {"name":"down","box":"key","from":{"key":"key"},"then":{"goes_down":"rise"}}
            {"name":"itself","box":"own-block"}
            {"name":"higher","box":"go","from":{"from":"itself","up":"fast"}}
            {"name":"rise","box":"move-block","from":{"block":"itself","to":"higher"}}
            """);
        _host.Do("""
            [{"op": "create_box", "name": "leaf", "min": [20, 0, 0], "max": [21, 1, 1]}, {"op": "add_script", "objects": ["leaf"], "script": "lift"},
             {"op": "make_prefab", "objects": ["leaf"], "prefab": "thing", "name": "a"}, {"op": "place_copy", "prefab": "thing", "name": "b", "position": [30, 0, 0]},
             {"op": "set_copy_settings", "objects": ["b"], "set": {"Up": "Q", "Fast": 3}}]
            """);
        Assert.Equal([Key.E], Scripts.KeysOf(Level, Id("a"))!);
        Assert.Equal([Key.Q], Scripts.KeysOf(Level, Id("b"))!);
        Assert.Equal([("bed", "W S Space"), ("arm", "W"), ("a", "E"), ("b", "Q")], Scripts.ListenersIn(Level).Select(one => (one.Name, string.Join(" ", one.Keys.Select(KeyNames.Of)))));
        Run(0.1);
        Keys.Take(Level, Id("b"));
        Keys.Press(Level, [Key.Q, Key.E]);
        Steps(2);
        Assert.Equal((null, 3f), (Up("a"), Up("b")));
        Keys.Take(Level, Id("a"));
        Keys.Press(Level, [Key.Q, Key.E]);
        Steps(2);
        Assert.Equal((1f, 3f), (Up("a"), Up("b")));

        // A copy whose script has done nothing yet has moved nothing. The middle of the leaf is at half a meter.
        float? Up(string copy)
        {
            var entity = Level.FindByName(copy).Single();
            return Motion.Things.FirstOrDefault(thing => thing.Owner == entity)?.Pose.Position.Y - 0.5f;
        }
    }

    [Fact]
    public void ItsKeysAreKnownWithoutRunningIt()
    {
        Assert.Equal(["W", "S", "Space"], Scripts.KeysOf(Level, Id("wheel-3"))!.Select(KeyNames.Of));
        Assert.Null(Scripts.KeysOf(Level, Id("floor")));
        _host.Do("""{"op": "set_script", "objects": ["arm"], "script": "arm", "set": {"Key": "Up"}}""");
        Assert.Equal([Key.Up], Scripts.KeysOf(Level, Id("post"))!);
        Assert.Equal(MotionState.Stopped, Motion.State);
        Assert.Contains("No level can have the key", _host.Problems("""{"name":"key","box":"key","set":{"key":"Esc"}}"""));
        Assert.Contains("No level can have the key", _host.Problems("""{"name":"axis","box":"key-axis","set":{"back":"nothing"}}"""));
    }

    [Theory]
    [InlineData("key")]
    [InlineData("press")]
    [InlineData("input")]
    [InlineData("W")]
    public void WhoLooksForKeysFindsTheEvent(string word)
    {
        var boxes = _host.Runner.GetBoxes();
        Assert.Contains(word, $"{boxes.Single(box => box.Name == "key").Words} key".Split(' '));
    }

    // The sample samples/machines/scripts/drive-with-keys.script on somebody else's cart: only the settings say whose it is.
    [Fact]
    public void TheScriptForAnyCartDrivesWithItsSettings()
    {
        _host.Write("scripts/drive-with-keys.script", File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "machines", "drive-with-keys.script")));
        _host.Do("""
            [{"op": "remove_script", "objects": ["bed"], "script": "cart"},
             {"op": "add_script", "objects": ["bed"], "script": "drive-with-keys", "settings": {"Left motor": "back-1", "Right motor": "back-2", "Steering": "slew", "Left brake": "front-1", "Right brake": "front-2", "Speed": -100, "Angle": 20}}]
            """);
        Keys.Take(Level, Id("bed"));
        Keys.Press(Level, [Key.W, Key.A]);
        Run(3);
        Assert.True(At("bed").X > 3);
        Assert.Equal(20, Angle("slew"), 1e-6);
        Assert.Equal(["W", "S", "A", "D", "Space"], Scripts.KeysOf(Level, Id("bed"))!.Select(KeyNames.Of));
    }

    // Its motors have the speed 0, so only the script tells that it wants to drive.
    [Fact]
    public void ACartThatIsDrivenByAScriptButHeldSaysSo()
    {
        Assert.Empty(Machines.Inspect(Level).Problems);
        _host.Do("""{"op": "set_loose", "objects": ["bed"], "loose": false}""");
        Assert.Equal("stands_still", Assert.Single(Machines.Inspect(Level).Problems).Code);
        _host.Do("""{"op": "remove_script", "objects": ["bed"], "script": "cart"}""");
        Assert.Empty(Machines.Inspect(Level).Problems);
        _host.Do("""[{"op": "group", "objects": ["bed", "wheel-1", "wheel-2", "wheel-3", "wheel-4"], "name": "whole cart"}, {"op": "add_script", "objects": ["whole cart"], "script": "cart"}]""");
        Assert.Equal("stands_still", Assert.Single(Machines.Inspect(Level).Problems).Code);
    }
}
