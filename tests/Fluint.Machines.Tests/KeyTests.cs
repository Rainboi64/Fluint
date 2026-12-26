//
// KeyTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Machines.Tests;

/// <summary>Keys that act in a level while it plays.</summary>
public sealed class KeyTests : IDisposable
{
    private readonly MachineHost _host = new();

    // A cart with four wheels on a floor. The two at the back have motors that hold still, and beside it a crane arm on a post.
    public KeyTests()
    {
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
             {"op": "set_key", "joints": ["back-1", "back-2"], "key": "W", "speed": -120},
             {"op": "set_key", "joints": ["back-1", "back-2"], "key": "S", "speed": 120},
             {"op": "set_key", "joints": ["front-1", "front-2"], "key": "Space", "friction": 300},
             {"op": "create_box", "name": "post", "min": [9.5, 0, 9.5], "max": [10.5, 5, 10.5]},
             {"op": "create_box", "name": "arm", "min": [9.5, 5, 9.5], "max": [14, 5.5, 10.5]},
             {"op": "create_joint", "kind": "hinge", "name": "slew", "part": "arm", "on": "post", "at": [10, 5, 10], "axis": [0, 1, 0], "speed": 0},
             {"op": "set_key", "joints": ["slew"], "key": "W", "place": 30}]
            """);
    }

    private LevelMotion Motion => _host.Motion;

    private ILevelKeys Keys => _host.Packet.GetSingleton<ILevelKeys>();

    public void Dispose()
    {
        _host.Dispose();
    }

    private MotionId Id(string name)
    {
        return new MotionId(_host.Level.IdOf(_host.Level.FindByName(name).Single()));
    }

    private Vector3 At(string name)
    {
        var entity = _host.Level.FindByName(name).Single();
        return Motion.PoseOf(entity, _host.Level.PoseOf(entity)).Position;
    }

    private double Angle(string name)
    {
        return _host.Machines.Read(_host.Level, Id(name).Object).Value!.Value;
    }

    private void Run(double seconds)
    {
        _host.Runner.RunTo(_host.Level, seconds);
    }

    [Fact]
    public void AHeldKeyDrivesAndLettingGoStops()
    {
        Assert.True(Keys.Take(_host.Level, Id("bed")));
        var from = At("bed");
        Run(0.5);
        Assert.Equal(from.X, At("bed").X, 0.01);

        Keys.Press(_host.Level, [Key.W]);
        Run(3);
        var there = At("bed").X;
        Assert.InRange(there - from.X, 4, 10); // 120 turns a minute with 0.3 m are 3.8 m/s.

        Keys.Press(_host.Level, []);
        Run(5);
        var stands = At("bed").X;
        Run(6);
        Assert.Equal(stands, At("bed").X, 0.01);

        Keys.Press(_host.Level, [Key.S]);
        Run(8);
        Assert.True(At("bed").X < stands - 3);
    }

    [Fact]
    public void KeysThatPullBothWaysHoldStill()
    {
        Keys.Take(_host.Level, Id("wheel-3")); // Any part of it.
        Keys.Press(_host.Level, [Key.W, Key.S]);
        Run(2);
        Assert.Equal(0, At("bed").X, 0.01);
    }

    [Fact]
    public void OnlyWhatIsTakenOverHearsThem()
    {
        Keys.Take(_host.Level, Id("bed"));
        Keys.Press(_host.Level, [Key.W]);
        Run(1);
        Assert.Equal(0, Angle("slew"), 1e-9);

        // The other one hears the next key, and the first one is as the level says.
        Keys.Take(_host.Level, Id("arm"));
        Run(1.1);
        Assert.Equal(0, Angle("slew"), 1e-9);
        Keys.Press(_host.Level, [Key.W]);
        Run(6);
        Assert.Equal(30, Angle("slew"), 1e-6);
        Assert.Equal(0, _host.Machines.Read(_host.Level, Id("back-1").Object).Motor);
        Keys.LetGo(_host.Level);
        Run(12);
        Assert.Null(Motion.Taken);
        Assert.Null(_host.Machines.Read(_host.Level, Id("slew").Object).GoesTo);
    }

    [Fact]
    public void AKeyCanBrake()
    {
        Keys.Take(_host.Level, Id("bed"));
        Keys.Press(_host.Level, [Key.Space]);
        Run(0.1);
        Assert.Equal(300, _host.Machines.Read(_host.Level, Id("front-1").Object).Friction);
        Keys.Press(_host.Level, []);
        Run(0.2);
        Assert.Null(_host.Machines.Read(_host.Level, Id("front-1").Object).Friction);
    }

    [Fact]
    public void TheSameKeysInTheSameStepsGiveTheSameResult()
    {
        Keys.Take(_host.Level, Id("bed"));
        Keys.Press(_host.Level, [Key.W], 0.25, 1.5);
        Keys.Press(_host.Level, [Key.Space], 1, 1);
        Assert.Equal(["", "W", "W Space", "Space", ""], Motion.KeyMoments.Select(moment => string.Join(" ", moment.Keys.OrderByDescending(key => key == Key.W).Select(KeyNames.Of))));
        Run(2);
        var half = At("bed");
        Run(4);
        var there = Motion.PartOf(_host.Level.FindByName("bed").Single())!.Motion;
        Assert.True(half.X > 1);

        // An earlier time presses them again, and what was pressed after it is forgotten.
        Run(2);
        Assert.Equal(half, At("bed"));
        Run(4);
        Assert.Equal(there, Motion.PartOf(_host.Level.FindByName("bed").Single())!.Motion);

        // As a person would, one after the other.
        _host.Runner.Stop(_host.Level);
        Assert.Empty(Motion.KeyMoments);
        Keys.Take(_host.Level, Id("bed"));
        foreach (var (time, keys) in ((double, Key[])[])[(0.25, [Key.W]), (1, [Key.W, Key.Space]), (1.75, [Key.Space]), (2, [])])
        {
            Run(time);
            Keys.Press(_host.Level, keys);
            Keys.Press(_host.Level, keys);
        }

        Run(4);
        Assert.Equal(there, Motion.PartOf(_host.Level.FindByName("bed").Single())!.Motion);
    }

    [Fact]
    public void ItGoesOnWhenTheModuleIsReplaced()
    {
        Keys.Take(_host.Level, Id("bed"));
        Keys.Press(_host.Level, [Key.W]);
        Run(1);
        var before = At("bed").X;
        using var next = new MachineHost(_host);
        next.Runner.RunTo(next.Level, 2);
        Assert.True(At("bed").X > before + 2);
        next.Packet.GetSingleton<ILevelKeys>().Press(next.Level, []);
        next.Runner.RunTo(next.Level, 4);
        Assert.Equal(0, next.Machines.Read(next.Level, Id("back-1").Object).Speed!.Value, 0.5);
    }

    [Fact]
    public void AThrowInTheStepOfAKeyIsNotLost()
    {
        Keys.Take(_host.Level, Id("bed"));
        Run(0.5);
        Keys.Press(_host.Level, [Key.W]);
        Assert.True(_host.Hand.Fling(_host.Level, Id("bed"), At("bed"), new Vector3(0, 5, 0)));
        Run(0.75);
        Assert.True(At("bed").Y > 0.9f, $"{At("bed").Y}");
    }

    [Fact]
    public void WrongKeysAreRefusedAndTheOthersCanBeUndone()
    {
        Assert.Equal("key_is_taken", _host.Fail("""{"op": "set_key", "joints": ["slew"], "key": "Esc", "speed": 1}""").Code);
        Assert.Equal("unknown_key", _host.Fail("""{"op": "set_key", "joints": ["slew"], "key": "Any", "speed": 1}""").Code);
        Assert.Equal("missing_parameter", _host.Fail("""{"op": "set_key", "joints": ["slew"], "key": "W"}""").Code);
        Assert.Equal("not_a_joint", _host.Fail("""{"op": "set_key", "joints": ["arm"], "key": "W", "speed": 1}""").Code);

        var slew = _host.Level.FindByName("slew").Single();
        var before = _host.Level.Registry.Get<JointKeys>(slew);
        _host.Do("""{"op": "set_key", "joints": ["slew"], "key": "w", "speed": 5}""");
        Assert.Equal(new[] { new JointKey(Key.W, KeyDoes.Speed, 5) }, _host.Level.Registry.Get<JointKeys>(slew).Items.ToArray());
        _host.Editor.Undo(_host.Session);
        Assert.Equal(before, _host.Level.Registry.Get<JointKeys>(slew));
        _host.Do("""{"op": "set_key", "joints": ["slew"], "key": "W", "remove": true}""");
        Assert.False(_host.Level.Registry.Has<JointKeys>(slew));
    }

    // The sample samples/machines/crane.json: a crate is taken, lifted, brought to a stand and put down, with nothing but keys.
    [Fact]
    public void ACraneLiftsWithKeys()
    {
        using var host = new MachineHost();
        host.Do(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "crane.json")));
        Assert.Empty(host.Machines.Inspect(host.Level).Problems);
        var crate = host.Level.FindByName("crate").Single();
        var keys = host.Packet.GetSingleton<ILevelKeys>();
        var tower = host.Level.FindByName("boom").Single();
        keys.Take(host.Level, new MotionId(host.Level.IdOf(tower)));
        CraneKeys(keys, host.Level);
        var highest = 0f;
        for (var time = 0.5; time <= 24; time += 0.5)
        {
            host.Runner.RunTo(host.Level, time);
            Assert.Null(host.Motion.Message);
            highest = Math.Max(highest, host.Motion.PoseOf(crate, host.Level.PoseOf(crate)).Position.Y);
        }

        var at = host.Motion.PoseOf(crate, host.Level.PoseOf(crate)).Position;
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

    [Fact]
    public void AMachineTwiceAsLargeGoesTwiceAsFarByTheSameKey()
    {
        using var host = new MachineHost();
        host.Do("""
            [{"op": "create_box", "name": "lift", "min": [0, 0, 0], "max": [1, 1, 1]},
             {"op": "create_joint", "kind": "slider", "name": "up", "part": "lift", "at": [0.5, 0.5, 0.5], "axis": [0, 1, 0], "speed": 0},
             {"op": "set_key", "joints": ["up"], "key": "E", "place": 1.5},
             {"op": "set_key", "joints": ["up"], "key": "Q", "speed": 2},
             {"op": "scale", "objects": ["lift", "up"], "factor": [2, 2, 2], "pivot": [0, 0, 0]}]
            """);
        Assert.True(host.Level.Registry.TryGet<JointKeys>(host.Level.FindByName("up").Single(), out var keys));
        Assert.Equal([(Key.E, 3f), (Key.Q, 2f)], keys.Items.Select(key => (key.Key, key.Value)));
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
    public void ACopyHasItsOwnKeys()
    {
        _host.Do("""[{"op": "group", "objects": ["arm", "post"], "name": "crane"}, {"op": "duplicate", "objects": ["crane"], "offset": [20, 0, 0]}]""");
        Assert.Equal(2, _host.Level.Registry.Entities.ToArray().Count(entity => _host.Level.Registry.TryGet<JointKeys>(entity, out var keys) && keys.Items is [{ Does: KeyDoes.Place }]));
    }
}
