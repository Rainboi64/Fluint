//
// AirShapeTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Machines.Tests;

/// <summary>What air does to a shape is what was measured in wind tunnels.</summary>
public class AirShapeTests(ITestOutputHelper output)
{
    private static void Box(MachineHost host, string name, Vector3 min, Vector3 max)
    {
        host.Do(LevelJson.Serialize(new { op = "create_box", name, min, max }));
    }

    // Turned about the upright axis. The outline is a row of (how far out, how high).
    internal static void Round(MachineHost host, string name, string material, params (double Out, double Up)[] outline)
    {
        host.Do(LevelJson.Serialize(new { op = "spin", name, material, points = outline.Select(point => new Vector3((float)point.Out, (float)point.Up, 0)), from = Vector3.Zero, to = new Vector3(0, 1, 0), angle = 360, steps = 24 }));
    }

    internal static IEnumerable<(double, double)> Arc(double radius, int from, int to)
    {
        return Enumerable.Range(0, (to - from) / 15 + 1).Select(i => (from + i * 15) * Math.PI / 180).Select(angle => (Math.Max(0, Math.Round(radius * Math.Cos(angle), 6)), Math.Round(radius * Math.Sin(angle), 6)));
    }

    private static IAirShape ShapeOf(MachineHost host, params string[] names)
    {
        var matter = host.Packet.GetSingleton<IMatter>();
        return host.Packet.GetSingleton<IAirflow>().ShapeOf([.. names.SelectMany(name => matter.PiecesOf(host.Level, host.Find(name)))]);
    }

    // The force of a wind of 10 m/s, divided by the pressure of that wind on an area.
    private static Double3 Push(IAirShape shape, Double3 wind, double area)
    {
        return shape.PushOn(new AirFlow(1.2, wind.Normalized() * 10), RigidMotion.None, Double3.Zero, Double3.Zero, Double3.Zero).Force / (0.5 * 1.2 * 100 * area);
    }

    private static Double3 Wind(double degrees)
    {
        var (sin, cos) = Math.SinCos(degrees * Math.PI / 180);
        return new Double3(cos, sin, 0);
    }

    // Lift and drag of a wind that comes from in front and from below, as parts of the pressure on the area.
    private static (double Lift, double Drag) At(IAirShape shape, double degrees, double area)
    {
        var wind = Wind(degrees);
        var push = Push(shape, wind, area);
        return (Double3.Dot(push, new Double3(-wind.Y, wind.X, 0)), Double3.Dot(push, wind));
    }

    // Hoerner, Fluid-Dynamic Drag, 1965: a cube 1.05, a ball 0.47, a hollow half ball 1.42 when it is open to the wind and 0.38 otherwise, a cone of 60 degrees 0.5, a round disc 1.17.
    [Fact]
    public void ThickThingsAreHeldBackAsInAWindTunnel()
    {
        using var host = new MachineHost();
        Box(host, "cube", new(-0.5f, -0.5f, -0.5f), new(0.5f, 0.5f, 0.5f));
        Round(host, "ball", "default", [.. Arc(0.5, -90, 90)]);
        Round(host, "cup", "default", [.. Arc(0.5, 0, 90), .. Arc(0.48, 0, 90).Reverse()]);
        Round(host, "cone", "default", [(0, 0), (0.5, 0), (0, 0.866)]);
        host.Do("""{"op": "create_cylinder", "name": "disc", "min": [-0.01, -0.5, -0.5], "max": [0.01, 0.5, 0.5], "axis": "x", "sides": 32}""");
        const double round = Math.PI / 4;
        Is("cube", new(1, 0, 0), 1, 1.05, 0.05);
        Is("ball", new(1, 0, 0), round, 0.47, 0.05);
        Is("ball", new(1, 2, 3), round, 0.47, 0.05);
        Is("cup", new(0, 1, 0), round, 1.42, 0.1);
        Is("cup", new(0, -1, 0), round, 0.38, 0.1);
        Is("cone", new(0, -1, 0), round, 0.5, 0.2);
        Is("disc", new(1, 0, 0), round, 1.17, 0.05);

        void Is(string name, Double3 wind, double area, double measured, double within)
        {
            var push = Push(ShapeOf(host, name), wind, area);
            output.WriteLine(FormattableString.Invariant($"{name} {wind.X} {wind.Y} {wind.Z}: {push.Length:0.000}, measured {measured}"));
            Assert.InRange(Double3.Dot(push, wind.Normalized()), measured * (1 - within), measured * (1 + within));
            Assert.True(Double3.Cross(push, wind.Normalized()).Length < 0.03 * push.Length + 1e-9, $"{name} is pushed aside.");
        }
    }

    [Fact]
    public void AWingLiftsAsItsLengthSays()
    {
        using var host = new MachineHost();
        Box(host, "plate", new(-0.5f, -0.005f, -2.5f), new(0.5f, 0.005f, 2.5f));
        var shape = ShapeOf(host, "plate");
        foreach (var angle in new[] { -28, -20, -12, -8, -4, 0, 4, 8, 12, 20, 28, 45, 90 })
        {
            var (lift, drag) = At(shape, angle, 5);
            output.WriteLine(FormattableString.Invariant($"{angle,4}°: lift {lift:0.000}, drag {drag:0.000}"));
        }

        // Helmbold: 2 pi a / (2 + sqrt(a² + 4)) for each radian, for a wing that is 5 times as long as deep.
        var slope = 2 * Math.PI * 5 / (2 + Math.Sqrt(29));
        Assert.Equal(slope * 4 * Math.PI / 180, At(shape, 4, 5).Lift, 0.02);
        Assert.Equal(-At(shape, 4, 5).Lift, At(shape, -4, 5).Lift, 1e-9);
        Assert.Equal(0, At(shape, 0, 5).Lift, 1e-9);
        // A thin plate tears off early and never lifts more than about 0.8. Across the wind it is held back by 1.2 (1.98 only if it were endless).
        Assert.InRange(Enumerable.Range(0, 46).Max(angle => At(shape, angle, 5).Lift), 0.7, 0.85);
        Assert.Equal(1.2, At(shape, 90, 5).Drag, 0.05);
    }

    [Fact]
    public void ABentWingLiftsAlreadyWhenItLiesStraight()
    {
        using var host = new MachineHost();
        host.Do("""{"op": "create_prism", "name": "straight", "points": [[0.5,0,-2.5],[0.2,0.04,-2.5],[0,0.04,-2.5],[-0.5,0,-2.5],[0,-0.04,-2.5],[0.2,-0.04,-2.5]], "by": [0,0,5]}""");
        host.Do("""{"op": "create_prism", "name": "bent", "points": [[0.5,0,-2.5],[0.2,0.08,-2.5],[0,0.08,-2.5],[-0.5,0,-2.5]], "by": [0,0,5]}""");
        // The wind goes to the east here, so it comes to the end of a wing that is thickest in the west. The bend is up, and so is the lift.
        Assert.Equal(0, At(ShapeOf(host, "straight"), 0, 5).Lift, 1e-6);
        Assert.InRange(At(ShapeOf(host, "bent"), 0, 5).Lift, 0.2, 0.45);
        // One that ends in thin edges goes more easily through the air than a board.
        Box(host, "board", new(-0.5f, -0.04f, -2.5f), new(0.5f, 0.04f, 2.5f));
        Assert.True(At(ShapeOf(host, "straight"), 0, 5).Drag < 0.3 * At(ShapeOf(host, "board"), 0, 5).Drag);
    }

    [Fact]
    public void TwoHalvesWithABodyBetweenThemAreOneWing()
    {
        using var host = new MachineHost();
        Box(host, "whole", new(-0.5f, -0.005f, -2.5f), new(0.5f, 0.005f, 2.5f));
        Box(host, "a", new(-0.5f, -0.005f, -2.5f), new(0.5f, 0.005f, -0.2f));
        Box(host, "b", new(-0.5f, -0.005f, 0.2f), new(0.5f, 0.005f, 2.5f));
        Box(host, "body", new(-1.5f, -0.2f, -0.2f), new(1.5f, 0.2f, 0.2f));
        Assert.Equal(At(ShapeOf(host, "whole"), 8, 5).Lift, At(ShapeOf(host, "a", "b", "body"), 8, 5).Lift, 0.04);
        // And ten boards beside each other are the same as one.
        var names = new string[10];
        for (var i = 0; i < names.Length; i++)
        {
            Box(host, names[i] = $"board-{i}", new(-0.5f, -0.005f, -2.5f + i * 0.5f), new(0.5f, 0.005f, -2 + i * 0.5f));
        }

        Assert.Equal(At(ShapeOf(host, "whole"), 8, 5).Lift, At(ShapeOf(host, names), 8, 5).Lift, 0.01);
    }

    [Fact]
    public void ItIsTheSameHoweverItIsTurned()
    {
        using var host = new MachineHost();
        string[] names = ["left", "right", "stick", "fin"];
        host.Do("""{"op": "create_prism", "name": "left", "points": [[0.1,0,0],[0,0.02,0],[-0.1,0.02,0],[-0.3,0,0]], "by": [0,0.08,-1]}""");
        host.Do("""{"op": "create_prism", "name": "right", "points": [[0.1,0,0],[0,0.02,0],[-0.1,0.02,0],[-0.3,0,0]], "by": [0,0.08,1]}""");
        Box(host, "stick", new(-1, -0.04f, -0.02f), new(0.4f, 0, 0.02f));
        Box(host, "fin", new(-1, 0, -0.004f), new(-0.8f, 0.2f, 0.004f));
        var before = ShapeOf(host, names);
        host.Do("""{"op": "rotate", "objects": ["left", "right", "stick", "fin"], "axis": "z", "degrees": 33, "pivot": [0, 0, 0]}""");
        host.Do("""{"op": "rotate", "objects": ["left", "right", "stick", "fin"], "axis": "y", "degrees": 21, "pivot": [0, 0, 0]}""");
        var after = ShapeOf(host, names);
        var turned = RigidMotion.About(Double3.Zero, new Double3(0, 1, 0), 21 * Math.PI / 180).After(RigidMotion.About(Double3.Zero, new Double3(0, 0, 1), 33 * Math.PI / 180));
        Assert.Equal(before.Places, after.Places);
        foreach (var angle in new[] { -10, 0, 5, 20, 90 })
        {
            var (one, other) = (Push(before, Wind(angle), 1), Push(after, turned.Turned(Wind(angle)), 1));
            output.WriteLine($"{angle}°: {turned.Turned(one)} {other}");
            Assert.True((turned.Turned(one) - other).Length < 0.04 * one.Length + 0.002);
        }
    }

    [Fact]
    public void WhatIsBehindSomethingElseFeelsLess()
    {
        using var host = new MachineHost();
        Box(host, "small", new(1, -0.3f, -0.3f), new(1.02f, 0.3f, 0.3f));
        Box(host, "large", new(0, -1, -1), new(0.02f, 1, 1));
        var (alone, large) = (Push(ShapeOf(host, "small"), new(1, 0, 0), 1).X, Push(ShapeOf(host, "large"), new(1, 0, 0), 1).X);
        var both = Push(ShapeOf(host, "small", "large"), new(1, 0, 0), 1).X;
        output.WriteLine($"{alone} and {large}, together {both}");
        Assert.InRange(both, large * 0.9, large + alone * 0.5);
        // Where two blocks lie on each other there is no air.
        Box(host, "one", new(0, 0, 0), new(1, 1, 1));
        Box(host, "two", new(1, 0, 0), new(2, 1, 1));
        Box(host, "long", new(0, 0, 0), new(2, 1, 1));
        foreach (var wind in new Double3[] { new(1, 0, 0), new(0, 0, 1), new(1, 1, 1) })
        {
            var (two, whole) = (Push(ShapeOf(host, "one", "two"), wind, 1), Push(ShapeOf(host, "long"), wind, 1));
            Assert.True((two - whole).Length < 0.05 * whole.Length, $"{two} {whole}");
        }
    }

    [Fact]
    public void FourTimesThePushAtTwiceTheSpeed()
    {
        using var host = new MachineHost();
        Box(host, "plate", new(-0.5f, -0.005f, -2.5f), new(0.5f, 0.005f, 2.5f));
        var shape = ShapeOf(host, "plate");
        var (one, two) = (At(5), At(10));
        Assert.Equal(4, two.Y / one.Y, 1e-9);
        Assert.Equal(4, two.X / one.X, 1e-9);
        // Twice as thick air pushes twice as hard, and no wind not at all.
        Assert.Equal(2, shape.PushOn(new AirFlow(2.4, Wind(6) * 5), RigidMotion.None, default, default, default).Force.Y / one.Y, 1e-9);
        Assert.Equal(Double3.Zero, At(0));

        Double3 At(double fast)
        {
            return shape.PushOn(new AirFlow(1.2, Wind(6) * fast), RigidMotion.None, default, default, default).Force;
        }
    }

    [Fact]
    public void StillAirOnlyEverTakesEnergy()
    {
        using var host = new MachineHost();
        host.Do("""{"op": "create_prism", "name": "bent", "points": [[0.5,0,-1],[0.2,0.08,-1],[0,0.08,-1],[-0.5,0,-1]], "by": [0,0,2]}""");
        Box(host, "body", new(-1.5f, -0.2f, -0.2f), new(1.5f, 0, 0.2f));
        Round(host, "cup", "default", [.. Arc(0.5, 0, 90), .. Arc(0.45, 0, 90).Reverse()]);
        Box(host, "blade", new(-0.02f, 0.1f, -0.1f), new(0.02f, 1, 0.1f));
        host.Do("""{"op": "rotate", "objects": ["blade"], "axis": "y", "degrees": 25}""");
        var random = new Random(7);
        foreach (var shape in new[] { ShapeOf(host, "bent"), ShapeOf(host, "bent", "body", "blade"), ShapeOf(host, "cup"), ShapeOf(host, "blade") })
        {
            for (var i = 0; i < 2000; i++)
            {
                var (about, speed, turning) = (Any(1), Any(i % 3 == 0 ? 0.1 : 30), Any(i % 5 == 0 ? 0.01 : 40));
                var motion = RigidMotion.About(Any(2), Any(1).Normalized(), random.NextDouble() * 6);
                var push = shape.PushOn(new AirFlow(1.2, Double3.Zero), motion, about, speed, turning);
                Assert.True(Double3.Dot(push.Force, speed) + Double3.Dot(push.Torque, turning) <= 0, $"{i}: it gets faster by itself.");
            }
        }

        Double3 Any(double most)
        {
            return new Double3(random.NextDouble() * 2 - 1, random.NextDouble() * 2 - 1, random.NextDouble() * 2 - 1) * most;
        }
    }
}
