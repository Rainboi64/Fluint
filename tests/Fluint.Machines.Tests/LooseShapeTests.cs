//
// LooseShapeTests.cs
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

/// <summary>Loose things of every form lie on what is under them: not in it, not above it, and still.</summary>
public class LooseShapeTests(ITestOutputHelper output)
{
    // As far as something may be in the floor or above it in the end.
    private const double Near = 0.01;

    private static readonly int[] Sides = [3, 4, 5, 6, 7, 8, 9, 12, 15, 16, 17, 24, 32, 48, 64, 100, 128];

    // The outline is in the plane of the ground. Each form is 1 m wide.
    private static readonly Dictionary<string, Func<Solid>> Forms = new()
    {
        ["disc"] = () => Prism(Circle(16), 0.06f),
        ["disc-128"] = () => Prism(Circle(128), 0.06f),
        ["plate"] = () => Prism([new(-0.5f, -0.5f), new(-0.5f, 0.5f), new(0.5f, 0.5f), new(0.5f, -0.5f)], 0.02f),
        ["tall"] = () => Prism(Circle(24), 2),
        ["lying"] = () => Lying(Prism(Circle(24), 1.5f)),
        ["lying-128"] = () => Lying(Prism(Circle(128), 1.5f)),
        ["cone"] = () => Pointed(Circle(32), 1),
        ["cone-lying"] = () => Lying(Pointed(Circle(32), 1)),
        ["pyramid"] = () => Pointed(Circle(4), 1),
        ["ball"] = () => Ball(16, 8),
        ["ball-32"] = () => Ball(32, 16),
        ["wedge"] = () => Lying(Prism([new(-0.5f, -0.5f), new(-0.5f, 0.5f), new(0.5f, -0.5f)], 1)),
        ["l"] = () => Lying(Prism([new(-0.5f, -0.5f), new(-0.5f, 0.5f), new(-0.2f, 0.5f), new(-0.2f, -0.2f), new(0.5f, -0.2f), new(0.5f, -0.5f)], 1))
    };

    public static TheoryData<float, float> SizesAndFloors => new()
    {
        { 0.05f, 0.01f }, { 0.05f, 1 }, { 1.6f, 0.01f }, { 1.6f, 1 }, { 1.6f, 50 }, { 20, 0.05f }, { 20, 1 }
    };

    private static Vector2[] Circle(int sides)
    {
        return [.. Enumerable.Range(0, sides).Select(i => -2 * Math.PI * i / sides).Select(angle => new Vector2((float)Math.Cos(angle) / 2, (float)Math.Sin(angle) / 2))];
    }

    // The outline goes round so that its face looks up.
    private static Solid Prism(Vector2[] outline, float height)
    {
        var builder = new SolidBuilder();
        var low = outline.Select(point => builder.AddVertex(new Vector3(point.X, 0, point.Y))).ToArray();
        var high = outline.Select(point => builder.AddVertex(new Vector3(point.X, height, point.Y))).ToArray();
        builder.AddFace(high);
        builder.AddFace([.. low.Reverse()]);
        for (var i = 0; i < low.Length; i++)
        {
            var next = (i + 1) % low.Length;
            builder.AddFace(low[i], low[next], high[next], high[i]);
        }

        return builder.Build();
    }

    private static Solid Pointed(Vector2[] outline, float height)
    {
        var builder = new SolidBuilder();
        var low = outline.Select(point => builder.AddVertex(new Vector3(point.X, 0, point.Y))).ToArray();
        var tip = builder.AddVertex(new Vector3(0, height, 0));
        builder.AddFace([.. low.Reverse()]);
        for (var i = 0; i < low.Length; i++)
        {
            builder.AddFace(low[i], low[(i + 1) % low.Length], tip);
        }

        return builder.Build();
    }

    private static Solid Ball(int around, int up)
    {
        var builder = new SolidBuilder();
        var bottom = builder.AddVertex(new Vector3(0, -0.5f, 0));
        var top = builder.AddVertex(new Vector3(0, 0.5f, 0));
        var rings = Enumerable.Range(1, up - 1).Select(ring => Math.SinCos(Math.PI * ring / up))
            .Select(at => Circle(around).Select(point => builder.AddVertex(new Vector3((float)(point.X * at.Sin), (float)(-at.Cos / 2), (float)(point.Y * at.Sin)))).ToArray()).ToArray();
        for (var i = 0; i < around; i++)
        {
            var next = (i + 1) % around;
            builder.AddFace(bottom, rings[0][next], rings[0][i]);
            builder.AddFace(top, rings[^1][i], rings[^1][next]);
            for (var ring = 0; ring + 1 < rings.Length; ring++)
            {
                builder.AddFace(rings[ring][i], rings[ring][next], rings[ring + 1][next], rings[ring + 1][i]);
            }
        }

        return builder.Build();
    }

    // On its side.
    private static Solid Lying(Solid solid)
    {
        return solid.WithPositions(vertex => new Vector3(vertex.Position.X, -vertex.Position.Z, vertex.Position.Y));
    }

    /// <summary>Puts a form into the level with its lowest corner at a height.</summary>
    private static void Put(MachineHost host, string name, Solid form, float size, Vector3 at, bool isLoose = true)
    {
        var low = form.Bounds()!.Value.Min.Y;
        var solid = form.WithPositions(vertex => new Vector3(vertex.Position.X, vertex.Position.Y - low, vertex.Position.Z) * size + at);
        Assert.True(solid.SignedVolume() > 0, $"{name} is inside out.");
        var result = host.Editor.Edit(host.Session, "Test", context => context.CreateSolid(name, name, solid));
        Assert.True(result.Ok, result.Error?.Message);
        if (isLoose)
        {
            Loose(host, name);
        }
    }

    private static void Loose(MachineHost host, params string[] names)
    {
        host.Do(LevelJson.Serialize(new { op = "set_loose", objects = names }));
    }

    private static void Box(MachineHost host, string name, Vector3 min, Vector3 max)
    {
        host.Do(LevelJson.Serialize(new { op = "create_box", name, min, max }));
    }

    private static MovingPart Part(MachineHost host, string name)
    {
        return host.Motion.PartOf(host.Find(name)) ?? throw new InvalidOperationException($"{name} does not move.");
    }

    /// <summary>Where all its corners are now.</summary>
    private static IEnumerable<Double3> Corners(MachineHost host, string name)
    {
        var entity = host.Find(name);
        Assert.True(host.Level.TryGetSolid(entity, out var solid));
        var (pose, motion) = (host.Level.PoseOf(entity), Part(host, name).Motion);
        return solid.Vertices.Select(vertex => motion.Moved(pose.ToWorld(new Double3(vertex.Position.X, vertex.Position.Y, vertex.Position.Z))));
    }

    private static double Lowest(MachineHost host, string name)
    {
        return Corners(host, name).Min(corner => corner.Y);
    }

    private void AssertLie(MachineHost host, IEnumerable<string> names, double at = 0, double near = Near)
    {
        var wrong = new List<string>();
        foreach (var name in names)
        {
            var (low, isAsleep) = (Lowest(host, name) - at, Part(host, name).IsAsleep);
            output.WriteLine($"{name}: {low * 1000:0.00} mm above it{(isAsleep ? "" : ", still moves")}");
            if (!(Math.Abs(low) < near) || !isAsleep)
            {
                wrong.Add($"{name} is {low:0.0000} m above it{(isAsleep ? "" : " and still moves")}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact]
    public void AThinDiscFromHalfAMetreLiesOnTheFloor()
    {
        using var host = new MachineHost();
        Box(host, "floor", new(-10, -1, -10), new(10, 0, 10));
        host.Do("""{"op": "create_cylinder", "name": "disc", "min": [-0.8, 0.5, -0.8], "max": [0.8, 0.6, 0.8]}""");
        Loose(host, "disc");
        host.Runner.RunTo(host.Level, 3);
        AssertLie(host, ["disc"]);
    }

    [Theory]
    [MemberData(nameof(SizesAndFloors))]
    public void EveryFormLiesOnTheFloor(float size, float floor)
    {
        using var host = new MachineHost();
        Box(host, "floor", new Vector3(-4 * size, -floor, -4 * size), new Vector3(4 * size * Forms.Count, 0, 4 * size));
        var place = 0;
        foreach (var (name, form) in Forms)
        {
            Put(host, name, form(), size, new Vector3(4 * size * place++, Math.Min(size, 2) / 2, 0));
        }

        host.Runner.RunTo(host.Level, 30);
        AssertLie(host, Forms.Keys);
    }

    [Theory]
    [InlineData(0.1f)]
    [InlineData(1)]
    public void PrismsWithAnyNumberOfSidesLieOnTheFloor(float height)
    {
        using var host = new MachineHost();
        Box(host, "floor", new(-4, -1, -4), new(3 * Sides.Length, 0, 4));
        foreach (var (place, sides) in Sides.Index())
        {
            Put(host, $"p{sides}", Prism(Circle(sides), height), 1.6f, new Vector3(3 * place, 0.5f, 0));
        }

        host.Runner.RunTo(host.Level, 10);
        AssertLie(host, Sides.Select(sides => $"p{sides}"));
    }

    [Fact]
    public void RoundThingsStandOnEachOther()
    {
        using var host = new MachineHost();
        Box(host, "floor", new(-5, -1, -5), new(40, 0, 5));
        // The upper one has more corners, as many, and fewer; the last ones stand on something that is not loose.
        (int Lower, int Upper, bool IsFixed)[] towers = [(8, 64, false), (64, 64, false), (128, 4, false), (4, 128, false), (32, 32, true), (4, 100, true)];
        foreach (var (place, (lower, upper, isFixed)) in towers.Index())
        {
            Put(host, $"low{place}", Prism(Circle(lower), 0.5f), 1.6f, new Vector3(5 * place, 0, 0), !isFixed);
            Put(host, $"middle{place}", Prism(Circle(upper), 0.1f), 1, new Vector3(5 * place, 0.85f, 0));
            Put(host, $"high{place}", Prism(Circle(upper), 0.5f), 0.8f, new Vector3(5 * place, 1, 0));
        }

        host.Runner.RunTo(host.Level, 10);
        AssertLie(host, towers.Index().Where(one => !one.Item.IsFixed).Select(one => $"low{one.Index}"));
        AssertLie(host, towers.Index().Select(one => $"middle{one.Index}"), 0.8);
        AssertLie(host, towers.Index().Select(one => $"high{one.Index}"), 0.9);
    }

    [Fact]
    public void OnASlopeDiscsStayAndRoundThingsRoll()
    {
        using var host = new MachineHost();
        const double Angle = 15 * Math.PI / 180;
        Box(host, "slope", new(-60, -1, -10), new(20, 0, 20));
        Put(host, "disc", Prism(Circle(64), 0.1f), 1.6f, new Vector3(0, 0, 0));
        // It lies along z, so it rolls along x.
        Put(host, "roller", Lying(Prism(Circle(128), 1.5f)), 1, new Vector3(0, 0, 5));
        Put(host, "ball", Ball(32, 16), 1, new Vector3(0, 0, 12));
        host.Do("""{"op": "rotate", "objects": ["slope", "disc", "roller", "ball"], "axis": "z", "degrees": 15, "pivot": [0, 0, 0]}""");
        host.Runner.RunTo(host.Level, 2);
        var disc = Part(host, "disc").Speed.Length;
        var (roller, turning) = (Part(host, "roller").Speed.Length, Part(host, "roller").Turning.Length);
        var ball = Part(host, "ball").Speed.Length;
        output.WriteLine($"After 2 s: disc {disc:0.000} m/s, roller {roller:0.000} m/s and {turning:0.000} rad/s, ball {ball:0.000} m/s");
        Assert.InRange(disc, 0, 0.01);
        // By the formula a cylinder that rolls gets 2/3 of g sin a, and a ball 5/7.
        var fall = 9.81 * Math.Sin(Angle) * 2;
        Assert.Equal(fall * 2 / 3, roller, fall * 0.07);
        Assert.Equal(roller, turning * 0.5, roller * 0.05);
        Assert.InRange(ball, fall * 0.45, fall * 0.75);
        foreach (var name in new[] { "disc", "roller", "ball" })
        {
            var low = Corners(host, name).Min(corner => corner.Y * Math.Cos(Angle) - corner.X * Math.Sin(Angle));
            output.WriteLine($"{name}: {low * 1000:0.00} mm above the slope");
            Assert.InRange(low, -Near, Near);
        }
    }

    [Fact]
    public void WhatRollsSlowlyRollsOn()
    {
        using var host = new MachineHost();
        Box(host, "floor", new(-1, -1, -5), new(60, 0, 20));
        // Each rolls down from the edge of a low step and is slow then.
        // They have 128 flat sides, so the first two come to rest on one of them. How far they roll until then is the same when nothing at all may sleep.
        (string Name, float Size, float Up, float Way)[] rollers = [("a", 0.4f, 0.004f, 0.625f), ("b", 1, 0.004f, 2.76f), ("c", 1, 0.02f, 4.66f), ("d", 3, 0.01f, 7.33f)];
        foreach (var (place, (name, size, up, _)) in rollers.Index())
        {
            var z = place * 4;
            Box(host, $"step-{name}", new(-0.9f, 0, z - 1), new(0, up, z + 2));
            Put(host, name, Lying(Prism(Circle(128), 1)), size, new Vector3(size * 0.02f, up, z));
        }

        host.Runner.RunTo(host.Level, 4);
        var before = rollers.Select(one => (Speed: Part(host, one.Name).Speed.X, Part(host, one.Name).Motion.Shift.X)).ToArray();
        host.Runner.RunTo(host.Level, 24);
        foreach (var (place, (name, _, _, far)) in rollers.Index())
        {
            var (speed, x) = before[place];
            var way = Part(host, name).Motion.Shift.X - x;
            output.WriteLine($"{name}: {speed * 1000:0.0} mm/s, then {way * 1000:0} mm in 20 s{(Part(host, name).IsAsleep ? ", asleep" : "")}");
            Assert.Equal(far, way, far * 0.03);
        }

        Assert.False(Part(host, "c").IsAsleep);
        Assert.False(Part(host, "d").IsAsleep);
    }

    [Fact]
    public void WhatFallsOnStairsIsNeverInThem()
    {
        using var host = new MachineHost();
        Box(host, "floor", new(-20, -1, -20), new(60, 0, 20));
        host.Do("""{"op": "create_stairs", "name": "stairs", "min": [0, 0, -4], "max": [4, 2, 40], "steps": 8, "rises": "east"}""");
        host.Do("""{"op": "resize", "objects": ["floor"], "min": [-40, -1, -20], "max": [60, 0, 60]}""");
        var names = Forms.Keys.ToList();
        foreach (var (place, name) in names.Index())
        {
            Put(host, name, Forms[name](), 0.8f, new Vector3(2, 3, place * 3 - 2));
        }

        for (var time = 0.5; time <= 20; time += 0.5)
        {
            host.Runner.RunTo(host.Level, time);
            foreach (var name in names)
            {
                // 5 cm while it hits a step.
                var deepest = Corners(host, name).Max(Depth);
                Assert.True(deepest < (time < 20 ? 0.05 : Near), $"{name} is {deepest:0.000} m in the stairs after {time} s.");
            }
        }

        // The way out of the step or up from it, whichever is shorter.
        static double Depth(Double3 at)
        {
            var ground = -at.Y;
            if (at.X is <= 0 or >= 4 || at.Z is <= -4 or >= 40 || at.Y >= 2)
            {
                return ground;
            }

            var step = Math.Floor(at.X / 0.5);
            var up = (step + 1) * 0.25 - at.Y;
            return Math.Max(ground, Math.Min(up, at.X - Math.Floor(at.Y / 0.25) * 0.5));
        }
    }

    [Fact]
    public void ThingsOfManyBlocksLieToo()
    {
        using var host = new MachineHost();
        Box(host, "floor", new(-5, -1, -5), new(5, 0, 5));
        Put(host, "foot", Prism(Circle(64), 0.1f), 1, new Vector3(0, 0.5f, 0), false);
        Put(host, "pole", Prism(Circle(24), 6), 0.2f, new Vector3(0, 0.6f, 0), false);
        Put(host, "top", Prism(Circle(64), 0.1f), 1, new Vector3(0, 1.8f, 0), false);
        host.Do("""{"op": "group", "objects": ["foot", "pole", "top"], "name": "table"}""");
        Loose(host, "table");
        host.Runner.RunTo(host.Level, 5);
        AssertLie(host, ["foot"]);
        AssertLie(host, ["top"], 1.3);
    }

    [Fact]
    public void OnAJointARoundPlateCarriesARoundThing()
    {
        using var host = new MachineHost();
        Box(host, "floor", new(-5, -1, -5), new(5, 0, 5));
        Put(host, "plate", Prism(Circle(64), 0.1f), 2, new Vector3(0, 1, 0), false);
        Put(host, "disc", Prism(Circle(64), 0.1f), 1, new Vector3(0, 1.4f, 0));
        host.Joint("hinge", "turn", "plate", null, "\"at\": [0, 1, 0], \"axis\": [0, 1, 0], \"speed\": 10");
        host.Runner.RunTo(host.Level, 6);
        Assert.Equal(1.2, Lowest(host, "disc"), Near);
        output.WriteLine($"The disc turns with {Part(host, "disc").Turning.Length:0.00} rad/s, the plate with {10 * Math.PI / 30:0.00}.");
        Assert.Equal(10 * Math.PI / 30, Part(host, "disc").Turning.Length, 0.1);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(16)]
    [InlineData(32)]
    [InlineData(64)]
    public void ARingFallsOverAPost(int sides)
    {
        using var host = Ring(sides);
        host.Runner.RunTo(host.Level, 6);
        Assert.Empty(host.Loose.Inspect(host.Level).Problems);
        AssertLie(host, ["ring"]);
    }

    [Fact]
    public void ARingOfTooManyPiecesIsFilledIn_AndSaysSo()
    {
        using var host = Ring(100);
        host.Runner.RunTo(host.Level, 0.2);
        Assert.Equal("rough_shape", Assert.Single(host.Loose.Inspect(host.Level).Problems).Code);
        host.Runner.RunTo(host.Level, 6);
        Assert.True(Corners(host, "ring").Max(corner => corner.Y) > 1, "It fell over the post.");
    }

    // A ring above a post that fits through it.
    private static MachineHost Ring(int sides)
    {
        var host = new MachineHost();
        Box(host, "floor", new(-5, -1, -5), new(5, 0, 5));
        Put(host, "post", Prism(Circle(16), 5), 0.3f, Vector3.Zero, false);
        Put(host, "ring", Prism(Circle(sides), 0.3f), 1.2f, new Vector3(0, 2, 0));
        var hole = Circle(sides).Select(point => new Vector3(point.X * 0.8f, 1.9f, point.Y * 0.8f));
        host.Do(LevelJson.Serialize(new { op = "subtract", objects = new[] { "ring" }, points = hole, by = new Vector3(0, 1, 0) }));
        return host;
    }
}
