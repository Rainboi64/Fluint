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

    [Fact]
    public void Look()
    {
        using var host = new MachineHost();
        Box(host, "cube", new(-0.5f, -0.5f, -0.5f), new(0.5f, 0.5f, 0.5f));
        host.Do("""{"op": "create_cylinder", "name": "rod", "min": [-0.5, -5, -0.5], "max": [0.5, 5, 0.5], "axis": "y", "sides": 32}""");
        Round(host, "ball", "default", [.. Arc(0.5, -90, 90)]);
        Round(host, "cup", "default", [.. Arc(0.5, 0, 90), .. Arc(0.48, 0, 90).Reverse()]);
        Round(host, "cone", "default", [(0, 0), (0.5, 0), (0, 0.866)]);
        Box(host, "plate", new(-0.5f, -0.005f, -2.5f), new(0.5f, 0.005f, 2.5f));
        Box(host, "square", new(-0.5f, -0.005f, -0.5f), new(0.5f, 0.005f, 0.5f));
        Box(host, "a", new(-0.5f, -0.005f, -2.5f), new(0.5f, 0.005f, -0.2f));
        Box(host, "b", new(-0.5f, -0.005f, 0.2f), new(0.5f, 0.005f, 2.5f));
        // A wing that is thin in front and behind, and the same one with a flat underside.
        host.Do("""{"op": "create_prism", "name": "pointed", "points": [[0.5,0,-2.5],[0.2,0.04,-2.5],[0,0.04,-2.5],[-0.5,0,-2.5],[0,-0.04,-2.5],[0.2,-0.04,-2.5]], "by": [0,0,5]}""");
        host.Do("""{"op": "create_prism", "name": "arched", "points": [[0.5,0,-2.5],[0.2,0.08,-2.5],[0,0.08,-2.5],[-0.5,0,-2.5]], "by": [0,0,5]}""");
        Box(host, "body", new(-1.5f, -0.2f, -0.2f), new(1.5f, 0.2f, 0.2f));
        output.WriteLine($"cube {Push(ShapeOf(host, "cube"), new(1, 0, 0), 1)} edge {Push(ShapeOf(host, "cube"), new(1, 0, 1), Math.Sqrt(2)).Length}");
        output.WriteLine($"rod across {Push(ShapeOf(host, "rod"), new(1, 0, 0), 10)} along {Push(ShapeOf(host, "rod"), new(0, 1, 0), Math.PI / 4)}, {ShapeOf(host, "rod").Places}");
        output.WriteLine($"ball {Push(ShapeOf(host, "ball"), new(1, 0, 0), Math.PI / 4)}  {Push(ShapeOf(host, "ball"), new(1, 2, 3), Math.PI / 4).Length}, {ShapeOf(host, "ball").Places}");
        output.WriteLine($"cup open to the wind {Push(ShapeOf(host, "cup"), new(0, 1, 0), Math.PI / 4)}, round side to it {Push(ShapeOf(host, "cup"), new(0, -1, 0), Math.PI / 4)}, {ShapeOf(host, "cup").Places}");
        output.WriteLine($"cone point first {Push(ShapeOf(host, "cone"), new(0, -1, 0), Math.PI / 4)}, base first {Push(ShapeOf(host, "cone"), new(0, 1, 0), Math.PI / 4)}, {ShapeOf(host, "cone").Places}");
        foreach (var angle in new[] { -8, -4, 0, 4, 8, 12, 20, 28, 45, 90 })
        {
            var text = $"{angle}: ";
            foreach (var (names, area) in new (string[], double)[] { (["plate"], 5), (["square"], 1), (["a", "b", "body"], 5), (["pointed"], 5), (["arched"], 5) })
            {
                var (shape, wind) = (ShapeOf(host, names), Wind(angle));
                var push = Push(shape, wind, area);
                text += FormattableString.Invariant($" CL {Double3.Dot(push, new(-wind.Y, wind.X, 0)):0.00} CD {Double3.Dot(push, wind):0.000} ({shape.Places})");
            }

            output.WriteLine(text);
        }
    }
}
