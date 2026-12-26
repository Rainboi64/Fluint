//
// AirSeenTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Machines.Editor;
using Xunit;

namespace Fluint.Machines.Tests;

/// <summary>What is shown of the air is what moves the things, and the smoke goes where such pushes send it.</summary>
public class AirSeenTests
{
    private const float Density = 1.225f;

    [Theory]
    [InlineData("glider.json", "body")]
    [InlineData("windmill.json", "hub")]
    public void AllPlacesTogetherAreThePushOnTheWhole(string sample, string name)
    {
        using var host = AirSampleTests.Open(sample);
        var matter = host.Packet.GetSingleton<IMatter>();
        var shape = host.Packet.GetSingleton<IAirflow>().ShapeOf([.. matter.PiecesOf(host.Level, host.Find(name))]);
        var motion = new RigidMotion(0.36, 0.48, 0, 0.8, new Double3(3, 4, 5));
        var (flow, about, speed, turning) = (new AirFlow(Density, new Double3(5, 1, -2)), new Double3(1, 2, 3), new Double3(-9, 0.5, 1), new Double3(0.3, 2, -1));
        var touches = new List<AirTouch>();
        shape.TouchesOn(flow, motion, about, speed, turning, default, touches);
        var push = shape.PushOn(flow, motion, about, speed, turning);
        Assert.NotEmpty(touches);
        Near(push.Force, touches.Aggregate(Double3.Zero, (sum, touch) => sum + touch.Push));
        Near(push.Torque, touches.Aggregate(Double3.Zero, (sum, touch) => sum + Double3.Cross(touch.At - about, touch.Push)));
        Assert.All(touches, touch =>
        {
            Near(flow.Wind - speed - Double3.Cross(turning, touch.At - about), touch.Flow);
            Assert.Equal(1, touch.Normal.Length, 9);
            Assert.InRange(Math.Abs(Double3.Dot(Double3.Cross(touch.Along, touch.Across).Normalized(), touch.Normal)), 0.9, 1.0001);
        });
    }

    // A wing that gets narrower and goes back has slanted places. Together they still are all of it, on both sides.
    [Fact]
    public void ThePlacesOfASlantedPlateCoverIt()
    {
        using var host = new MachineHost();
        host.Do("""{"op": "create_prism", "name": "it", "points": [[0, 0, 0], [1, 0, 0], [1.6, 0, 3], [1, 0, 3]], "by": [0, 0.02, 0]}""");
        var shape = host.Packet.GetSingleton<IAirflow>().ShapeOf([.. host.Packet.GetSingleton<IMatter>().PiecesOf(host.Level, host.Find("it"))]);
        var touches = new List<AirTouch>();
        shape.TouchesOn(new AirFlow(Density, new Double3(9, 1, 0)), RigidMotion.None, Double3.Zero, Double3.Zero, Double3.Zero, default, touches);
        var above = touches.Where(touch => touch.Normal.Y > 0.9).ToList();
        Assert.Equal(2.4, above.Sum(touch => 4 * Double3.Cross(touch.Along, touch.Across).Length), 0.12);
        Assert.All(above, touch => Assert.InRange((touch.At + touch.Along + touch.Across).X, -0.1, 1.7));
    }

    [Fact]
    public void BothMoversTellTheAirOnlyWhileThereIsSome()
    {
        // The blades of the windmill are on a joint, and the parachute is loose.
        foreach (var (sample, isLoose) in new[] { ("windmill.json", false), ("parachute.json", true) })
        {
            using var host = AirSampleTests.Open(sample);
            Assert.Empty(Touches(host));
            host.Runner.RunTo(host.Level, 1);
            var touches = Touches(host);
            Assert.NotEmpty(touches);
            Assert.All(touches, touch => Assert.True(double.IsFinite(touch.Push.Length)));
            var loose = new List<AirTouch>();
            host.Loose.AirOn(host.Level, loose);
            Assert.Equal(isLoose, loose.Count > 0);
            host.Runner.Stop(host.Level);
            Assert.Empty(Touches(host));

            host.Do("""{"op": "set_air", "air": false}""");
            host.Runner.RunTo(host.Level, 0.2);
            Assert.Empty(Touches(host));
        }
    }

    [Fact]
    public void WhatFallsIsShownWithThePushThatSlowsIt()
    {
        using var host = AirSampleTests.Open("parachute.json");
        host.Runner.RunTo(host.Level, 5);
        // It falls evenly, so the air carries all of its weight.
        var matter = host.Packet.GetSingleton<IMatter>();
        var part = host.Motion.PartOf(host.Find("crate"))!;
        var push = Touches(host).Where(touch => touch.Of == new MotionId(part.Id)).Aggregate(Double3.Zero, (sum, touch) => sum + touch.Push);
        var weight = part.Objects.Sum(entity => matter.PiecesOf(host.Level, entity).Sum(piece => matter.MassOf(piece).Kilograms)) * 9.81;
        Assert.InRange(push.Y, weight * 0.9, weight * 1.1);
    }

    [Fact]
    public void ACarriedWingSendsTheAirDown_AndUpBesideItsEnds()
    {
        var lines = Smoke([.. Enumerable.Range(0, 6).Select(i => Touch(new(0, 0, i - 2.5), new(0, 100, 0), new(20, 0, 0)))]);
        Assert.Equal(20, lines.Speed, 1);
        var last = Ends(lines);
        // Behind its middle the smoke is lower than it was, and beside the ends it is higher.
        Assert.All(last.Where(line => Math.Abs(line.From.Z) < 2), line => Assert.True(line.To.Y < line.From.Y, $"{line}"));
        Assert.Contains(last, line => Math.Abs(line.From.Z) > 3.2 && line.To.Y > line.From.Y);
    }

    [Fact]
    public void WhatIsHeldBackPushesTheAirAside()
    {
        var last = Ends(Smoke(Touch(Double3.Zero, new(200, 0, 0), new(20, 0, 0))));
        Assert.All(last, line => Assert.True(Aside(line.To) > Aside(line.From), $"{line}"));

        static double Aside(Vector3 at)
        {
            return Math.Sqrt(at.Y * at.Y + at.Z * at.Z);
        }
    }

    // Four blades around a hub in a wind along x. The air pushes them around one way, so the smoke goes around the other way.
    [Fact]
    public void BehindBladesThatTurnTheSmokeTurnsTheOtherWay_AndItNeverJumps()
    {
        var before = Ends(Blades(0));
        var (turned, away) = (0.0, 0.0);
        foreach (var (from, to) in before.Where(line => new Vector2(line.From.Y, line.From.Z).Length() is > 0.5f and < 2.2f))
        {
            turned += from.Y * to.Z - from.Z * to.Y;
        }

        Assert.True(turned < 0, $"{turned}");
        foreach (var (first, second) in before.Zip(Ends(Blades(0.4))))
        {
            away = Math.Max(away, (first.To - second.To).Length());
        }

        Assert.InRange(away, 0, 0.02);

        static SmokeLines Blades(double turn)
        {
            return Smoke([.. Enumerable.Range(0, 4).SelectMany(blade => Enumerable.Range(1, 4).Select(i => (Angle: turn + blade * Math.PI / 2, Far: i * 0.5))).Select(one =>
            {
                var (sin, cos) = Math.SinCos(one.Angle);
                var (outwards, way) = (new Double3(0, cos, sin), new Double3(0, -sin, cos));
                // They turn faster than the wind goes.
                return Touch(outwards * one.Far, way * 10 + new Double3(20, 0, 0), new Double3(8, 0, 0) - way * (12 * one.Far), outwards * 0.25, way * 0.1);
            })]);
        }
    }

    [Fact]
    public void ThereIsNoSmokeInCalmAir_AndNoNonsenseFromStrangeThings()
    {
        Assert.Empty(Smoke().All);
        Assert.Empty(Smoke(Touch(Double3.Zero, new(1, 0, 0), new(0.1, 0, 0))).All);
        // Straight down, much too strong, without any size, and all at the same place.
        foreach (var touches in new AirTouch[][]
                 {
                     [Touch(Double3.Zero, new(0, 50, 0), new(0, 20, 0))], [Touch(Double3.Zero, new(1e7, 1e7, 0), new(1, 0, 0))],
                     [Touch(Double3.Zero, new(0, 5, 0), new(9, 0, 0), Double3.Zero, Double3.Zero)], [.. Enumerable.Repeat(Touch(Double3.Zero, new(3, 5, 0), new(9, 0, 0)), 200)]
                 })
        {
            Assert.All(Smoke(touches).All, point => Assert.True(float.IsFinite(point.At.Length()) && float.IsFinite(point.Turned), $"{point}"));
        }
    }

    private static AirTouch Touch(Double3 at, Double3 push, Double3 flow, Double3? along = null, Double3? across = null)
    {
        return new AirTouch(default, at, new Double3(0, 1, 0), along ?? new Double3(0.5, 0, 0), across ?? new Double3(0, 0, 0.5), push, flow);
    }

    private static SmokeLines Smoke(params AirTouch[] touches)
    {
        var lines = new SmokeLines();
        lines.Make(touches, Density);
        return lines;
    }

    private static List<(Vector3 From, Vector3 To)> Ends(SmokeLines lines)
    {
        Assert.NotEmpty(lines.All);
        return [.. lines.All.Chunk(SmokeLines.Points).Select(line => (line[0].At, line[^1].At))];
    }

    private static List<AirTouch> Touches(MachineHost host)
    {
        var touches = new List<AirTouch>();
        host.Machines.AirOn(host.Level, touches);
        host.Loose.AirOn(host.Level, touches);
        return touches;
    }

    private static void Near(Double3 expected, Double3 actual)
    {
        Assert.InRange((expected - actual).Length, 0, 1e-9 * (1 + expected.Length));
    }
}
