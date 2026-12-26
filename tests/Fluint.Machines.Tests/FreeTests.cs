//
// FreeTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Globalization;
using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Machines.Tests;

/// <summary>A machine that nothing joins to the level falls, rolls and swings as a whole, like the formulas say.</summary>
public class FreeTests(ITestOutputHelper output)
{
    private const double Gravity = 9.81;

    private static void Box(MachineHost host, string name, Vector3 min, Vector3 max, string? material = null)
    {
        host.Do(LevelJson.Serialize(new { op = "create_box", name, min, max, material }));
    }

    private static void Wheel(MachineHost host, string name, Vector3 center, float radius, float width, int sides = 32, string? material = null)
    {
        var half = new Vector3(radius, radius, width / 2);
        host.Do(LevelJson.Serialize(new { op = "create_cylinder", name, min = center - half, max = center + half, axis = "z", sides, material }));
    }

    private static void Material(MachineHost host, string name, float friction, float bounciness = 0, float density = 1000)
    {
        var folder = Directory.CreateDirectory(Path.Combine(host.Workspace.ProjectFolder, "materials"));
        File.WriteAllText(Path.Combine(folder.FullName, $"{name}.material"),
            string.Create(CultureInfo.InvariantCulture, $$"""{ "fluint_material": 1, "matter": { "density": {{density}}, "friction": {{friction}}, "bounciness": {{bounciness}} } }"""));
    }

    private static void Loose(MachineHost host, params string[] names)
    {
        host.Do(LevelJson.Serialize(new { op = "set_loose", objects = names }));
    }

    private static MovingPart Part(MachineHost host, string name)
    {
        return host.Motion.PartOf(host.Find(name)) ?? throw new InvalidOperationException($"{name} does not move.");
    }

    private static Double3 Middle(MachineHost host, params string[] names)
    {
        var (sum, all) = (Double3.Zero, 0.0);
        foreach (var name in names)
        {
            var mass = MassOf(host, name);
            (sum, all) = (sum + Part(host, name).Motion.Moved(mass.Middle) * mass.Kilograms, all + mass.Kilograms);
        }

        return sum / all;
    }

    private static Mass MassOf(MachineHost host, string name)
    {
        var matter = host.Packet.GetSingleton<IMatter>();
        return matter.PiecesOf(host.Level, host.Find(name)).Aggregate(Mass.None, (sum, piece) => sum + matter.MassOf(piece));
    }

    // A body on four wheels whose lowest point is at a height. It is 1.6 m long.
    internal static void Cart(MachineHost host, string name, float x, float y, float z, int sides = 32)
    {
        Box(host, name, new(x - 0.8f, y + 0.25f, z - 0.35f), new(x + 0.8f, y + 0.45f, z + 0.35f));
        for (var i = 0; i < 4; i++)
        {
            var (at, side) = (x + (i % 2 == 0 ? -0.55f : 0.55f), z + (i < 2 ? -0.45f : 0.45f));
            Wheel(host, $"{name}-wheel-{i}", new(at, y + 0.25f, side), 0.25f, 0.12f, sides);
            host.Joint("hinge", $"{name}-axle-{i}", $"{name}-wheel-{i}", name, FormattableString.Invariant($"\"at\": [{at}, {y + 0.25f}, {side}], \"axis\": [0, 0, 1]"));
        }

        Loose(host, name);
    }

    [Fact]
    public void AMachineInTheAirFallsLikeAStone()
    {
        using var host = new MachineHost();
        Cart(host, "cart", 0, 100, 0);
        host.Runner.RunTo(host.Level, 2);
        var fallen = 100 + 0.35 - Middle(host, "cart").Y;
        output.WriteLine($"{fallen} m, by the formula {Gravity * 2} m.");
        Assert.Equal(Gravity * 2, fallen, 1e-5);
        Assert.Equal(-Gravity * 2, Part(host, "cart").Speed.Y, 1e-9);
        Assert.All(host.Motion.Parts, part => Assert.True(part.IsFree));
        Assert.Empty(host.Machines.Inspect(host.Level).Problems);
        Assert.Empty(host.Loose.Inspect(host.Level).Problems);
    }

    [Fact]
    public void APendulumOnACartWithoutFrictionLeavesTheCommonMiddleWhereItIs()
    {
        using var host = new MachineHost();
        Material(host, "ice", 0);
        Box(host, "floor", new(-20, -1, -20), new(20, 0, 20), "ice");
        Box(host, "sledge", new(-1, 0, -1), new(1, 0.1f, 1), "ice");
        Box(host, "arm", new(0, 1.95f, -0.05f), new(1, 2.05f, 0.05f));
        host.Joint("hinge", "pin", "arm", "sledge", "\"at\": [0, 2, 0], \"axis\": [0, 0, 1]");
        Loose(host, "sledge");
        host.Runner.RunTo(host.Level, 0);
        var before = Middle(host, "sledge", "arm");
        var worst = 0.0;
        for (var i = 1; i <= 120; i++)
        {
            host.Runner.RunTo(host.Level, i / 4.0);
            var now = Middle(host, "sledge", "arm");
            worst = Math.Max(worst, Math.Abs(now.X - before.X));
        }

        output.WriteLine($"In 30 s the middle was at most {worst:0.0e0} m away. The sledge is at {Part(host, "sledge").Motion.Shift}, the pin at {host.Value("pin")}°.");
        Assert.InRange(worst, 0, 1e-6);
        Assert.Equal(0, Part(host, "sledge").Motion.Shift.Y, 6e-4);
    }

    [Fact]
    public void WheelsRollDownASlopeLikeTheFormula()
    {
        using var host = new MachineHost();
        const double angle = 10 * Math.PI / 180;
        Box(host, "slope", new(-5, -1, -5), new(60, 0, 5));
        Cart(host, "cart", 0, 0, 0);
        // The whole cart and the slope are turned about the same point.
        var names = new[] { "slope", "cart", "cart-wheel-0", "cart-wheel-1", "cart-wheel-2", "cart-wheel-3" };
        host.Do(LevelJson.Serialize(new { op = "rotate", objects = names, axis = "z", degrees = -10, pivot = new Vector3(0, 0, 0) }));
        var (all, spin) = (MassOf(host, "cart").Kilograms, 0.0);
        foreach (var name in names.Skip(2))
        {
            var mass = MassOf(host, name);
            (all, spin) = (all + mass.Kilograms, spin + mass.Inertia.ZZ / (0.25 * 0.25));
        }

        var way = 0.0;
        foreach (var time in new[] { 1.0, 2, 3 })
        {
            host.Runner.RunTo(host.Level, time);
            way = Part(host, "cart").Motion.Moved(new Double3(0, 0, 0)).Length;
            // 0.01 is what a material that says nothing holds back.
            var wanted = Gravity * (Math.Sin(angle) - 0.01 * Math.Cos(angle)) * all / (all + spin) * time * time / 2;
            output.WriteLine($"{time} s: {way:0.00000} m, by the formula {wanted:0.00000} m.");
            Assert.Equal(wanted, way, 0.005 * wanted);
        }

        output.WriteLine(string.Join('\n', host.Motion.Parts.Select(part => $"{part.Motion.Shift} {part.Turning}")));
    }

    // The momentum and the energy of all parts, and how much they turn about their common middle.
    private static (Double3 Momentum, Double3 Turning, double Energy) Sum(MachineHost host, params string[] names)
    {
        var (middle, momentum, turning, energy) = (Middle(host, names), Double3.Zero, Double3.Zero, 0.0);
        foreach (var name in names)
        {
            var (part, mass) = (Part(host, name), MassOf(host, name).Moved(Part(host, name).Motion));
            var spin = mass.Inertia * part.Turning;
            momentum += part.Speed * mass.Kilograms;
            turning += spin + Double3.Cross(mass.Middle - middle, part.Speed * mass.Kilograms);
            energy += part.Speed.LengthSquared * mass.Kilograms / 2 + Double3.Dot(part.Turning, spin) / 2 + mass.Kilograms * Gravity * mass.Middle.Y;
        }

        return (momentum, turning, energy);
    }

    [Fact]
    public void WhatTumblesInTheAirKeepsItsTurningAndItsEnergy()
    {
        using var host = new MachineHost();
        Box(host, "body", new(-0.5f, 100, -0.1f), new(0.5f, 100.2f, 0.4f));
        Box(host, "arm", new(0.5f, 100.05f, 0), new(1.5f, 100.15f, 0.1f));
        host.Joint("hinge", "elbow", "arm", "body", "\"at\": [0.5, 100.1, 0.05], \"axis\": [0, 0, 1]");
        Loose(host, "body");
        host.Runner.RunTo(host.Level, 0);
        host.Hand.Fling(host.Level, host.Mover("body"), new Vector3(-0.5f, 100.2f, 0.4f), new Vector3(4, 6, -3));
        host.Runner.RunTo(host.Level, 0.1);
        var before = Sum(host, "body", "arm");
        host.Runner.RunTo(host.Level, 3.1);
        var after = Sum(host, "body", "arm");
        output.WriteLine($"Turning {before.Turning.Length} and {after.Turning.Length}, away by {(after.Turning - before.Turning).Length:0.0e0}; energy {before.Energy} J and {after.Energy} J.");
        Assert.True(before.Turning.Length > 20);
        Assert.Equal(0, (after.Turning - before.Turning).Length / before.Turning.Length, 1e-4);
        Assert.Equal(before.Energy, after.Energy, 1e-5 * before.Energy);
        Assert.Equal(-Gravity * 3, (after.Momentum - before.Momentum).Y / (MassOf(host, "body").Kilograms + MassOf(host, "arm").Kilograms), 1e-6);
    }

    [Fact]
    public void ACrashKeepsWhatWasMoving()
    {
        using var host = new MachineHost();
        Material(host, "ice", 0);
        Box(host, "floor", new(-20, -1, -20), new(60, 0, 20), "ice");
        foreach (var (name, x) in new[] { ("a", 0f), ("b", 3f) })
        {
            Box(host, name, new(x - 0.5f, 0, -0.5f), new(x + 0.5f, 0.3f, 0.5f), "ice");
            Box(host, $"{name}-arm", new(x - 0.05f, 0.5f, -0.05f), new(x + 0.05f, 1.3f, 0.05f), "ice");
            host.Joint("hinge", $"{name}-pin", $"{name}-arm", name, FormattableString.Invariant($"\"at\": [{x}, 1.3, 0], \"axis\": [0, 0, 1]"));
            Loose(host, name);
        }

        Box(host, "crate", new(5, 0, -0.3f), new(5.6f, 0.6f, 0.3f), "ice");
        Loose(host, "crate");
        host.Runner.RunTo(host.Level, 0);
        host.Hand.Fling(host.Level, host.Mover("a"), new Vector3(0, 0.15f, 0), new Vector3(6, 0, 0));
        host.Runner.RunTo(host.Level, 0.05);
        string[] all = ["a", "a-arm", "b", "b-arm", "crate"];
        var before = Sum(host, all);
        host.Runner.RunTo(host.Level, 2);
        var after = Sum(host, all);
        output.WriteLine($"{before.Momentum.X} kg m/s before and {after.Momentum.X} after; {string.Join(", ", all.Select(name => FormattableString.Invariant($"{name} {Part(host, name).Speed.X:0.000}")))}");
        Assert.True(Part(host, "b").Speed.X > 0.5 && Part(host, "crate").Speed.X > 0.5);
        Assert.Equal(before.Momentum.X, after.Momentum.X, 2e-3 * before.Momentum.X);
        Assert.True(after.Energy < before.Energy);
    }

    [Fact]
    public void ItFallsAsleep_AndACrateThatIsThrownAtItWakesItBeforeItHits()
    {
        using var host = new MachineHost();
        Box(host, "floor", new(-20, -1, -20), new(20, 0, 20));
        Cart(host, "cart", 0, 0.1f, 0);
        Box(host, "crate", new(-6, 0, -0.3f), new(-5.4f, 0.6f, 0.3f));
        Loose(host, "crate");
        host.Runner.RunTo(host.Level, 4);
        Assert.All(host.Motion.Parts, part => Assert.True(part.IsAsleep, $"{part.Motion.Shift} {part.Speed}"));
        var stood = Part(host, "cart").Motion;
        Assert.Equal(-0.1, stood.Shift.Y, 1e-3);
        host.Runner.RunTo(host.Level, 8);
        Assert.Equal(stood, Part(host, "cart").Motion);

        host.Hand.Fling(host.Level, host.Mover("crate"), new Vector3(-5.7f, 0.3f, 0), new Vector3(9, 2, 0));
        host.Runner.RunTo(host.Level, 8.4);
        Assert.False(Part(host, "cart").IsAsleep && Part(host, "crate").IsAsleep);
        host.Runner.RunTo(host.Level, 9.5);
        output.WriteLine($"The cart has gone {Part(host, "cart").Motion.Shift.X - stood.Shift.X} m, lowest wheel {Part(host, "cart-wheel-0").Motion.Shift.Y}.");
        Assert.True(Part(host, "cart").Motion.Shift.X > 0.5);
    }

    [Fact]
    public void WhenTheGroundGoesAwayItFallsOn()
    {
        using var host = new MachineHost();
        Box(host, "floor", new(-20, -1, -20), new(20, 0, 20));
        Box(host, "table", new(-3, 0, -3), new(3, 1, 3));
        Cart(host, "cart", 0, 1.05f, 0);
        host.Runner.RunTo(host.Level, 4);
        Assert.True(Part(host, "cart").IsAsleep);
        host.Do("""{"op": "delete", "objects": ["table"]}""");
        host.Runner.RunTo(host.Level, 6);
        Assert.Equal(-1.05, Part(host, "cart").Motion.Shift.Y, 2e-3);
    }

    [Fact]
    public void TwoRunsAreTheSame_AlsoWhenTheModulesAreReplacedInBetween()
    {
        using var host = new MachineHost();
        Box(host, "floor", new(-20, -1, -20), new(20, 0, 20));
        Cart(host, "cart", 0, 0.2f, 0);
        Box(host, "crate", new(2, 0, -0.3f), new(2.6f, 0.6f, 0.3f));
        Loose(host, "crate");
        host.Do("""{"op": "set_motor", "joint": "cart-axle-0", "speed": -90, "strongest": 60}""");
        host.Runner.RunTo(host.Level, 2);
        var first = host.Motion.Parts.Select(part => part.Motion).ToArray();
        host.Runner.Stop(host.Level);
        host.Runner.RunTo(host.Level, 2);
        Assert.Equal(first, host.Motion.Parts.Select(part => part.Motion));

        // Before it runs into the crate. A crash makes the smallest difference large.
        host.Runner.Stop(host.Level);
        host.Runner.RunTo(host.Level, 1.4);
        var (there, speed) = (Middle(host, "cart"), Part(host, "cart").Speed);
        host.Runner.Stop(host.Level);
        host.Runner.RunTo(host.Level, 0.9);
        using var next = new MachineHost(host);
        next.Runner.RunTo(next.Level, 1.4);
        output.WriteLine($"With other modules from 0.9 s on it is {(Middle(next, "cart") - there).Length:0.0e0} m away.");
        Assert.True(speed.X > 1);
        Assert.Equal(0, (Middle(next, "cart") - there).Length, 2e-3);
        Assert.Equal(0, (Part(next, "cart").Speed - speed).Length, 0.02);
    }

    [Fact]
    public void AHandCarriesIt_AndThrowsItAsAWhole()
    {
        using var host = new MachineHost();
        Box(host, "floor", new(-20, -1, -20), new(20, 0, 20));
        Cart(host, "cart", 0, 0, 0);
        host.Runner.RunTo(host.Level, 3);
        var held = host.Shown("cart", new Vector3(0, 0.45f, 0));
        for (var i = 1; i <= 180; i++)
        {
            Assert.True(host.Hand.Hold(host.Level, host.Mover("cart"), held, held + new Vector3(0, Math.Min(1.5f, i / 60f), 0)));
            host.Runner.RunTo(host.Level, 3 + i / 60.0);
        }

        output.WriteLine($"Held at {host.Shown("cart", new Vector3(0, 0.45f, 0))}, turning {Part(host, "cart").Turning.Length}.");
        Assert.Equal(0, (host.Shown("cart", new Vector3(0, 0.45f, 0)) - held - new Vector3(0, 1.5f, 0)).Length(), 0.1f);
        host.Hand.LetGo(host.Level, new Vector3(3, 2, 0));
        host.Runner.RunTo(host.Level, 6.2);
        Assert.InRange(Middle(host, "cart").X, 0.3, 0.9);
        // It lands on its wheels, and nothing in them brakes.
        host.Runner.RunTo(host.Level, 9);
        Assert.Equal(0, Part(host, "cart").Motion.Shift.Y, 2e-3);
        Assert.InRange(Part(host, "cart").Speed.X, 1.5, 3);
    }

    [Fact]
    public void KeepingItMovesTheWholeMachine_AndTheNextRunBeginsThere()
    {
        using var host = new MachineHost();
        Box(host, "floor", new(-20, -1, -20), new(20, 0, 20));
        Cart(host, "cart", 0, 0.5f, 0);
        host.Runner.RunTo(host.Level, 0);
        host.Hand.Fling(host.Level, host.Mover("cart"), new Vector3(0, 0.95f, 0), new Vector3(3, 0, 1));
        host.Runner.RunTo(host.Level, 1);
        var (count, motion) = (KeepRequest.Count(host.Level, null), Part(host, "cart").Motion);
        Assert.Equal(1, count.Things);
        host.Do(KeepRequest.For(host.Level, null));
        host.Runner.Stop(host.Level);
        Assert.True(motion.Shift.X > 1);
        // The wheels are where the body has them, and the joints in their middles.
        for (var i = 0; i < 4; i++)
        {
            var axle = host.Level.PoseOf(host.Find($"cart-axle-{i}")).Position;
            Assert.Equal(0, (axle - host.Level.PoseOf(host.Find($"cart-wheel-{i}")).Position).Length(), 1e-4f);
            var (at, side) = (i % 2 == 0 ? -0.55f : 0.55f, i < 2 ? -0.45f : 0.45f);
            Assert.Equal(0, (axle - motion.Moved(new Double3(at, 0.75f, side)).ToVector3()).Length(), 1e-4f);
        }

        host.Runner.RunTo(host.Level, 2);
        Assert.Empty(host.Machines.Inspect(host.Level).Problems);
        Assert.Equal(0, Part(host, "cart").Motion.Shift.X, 0.01);
    }

    [Fact]
    public void ItSaysWhatToDoWhenOnlyTheWheelsSpin()
    {
        using var host = new MachineHost();
        Box(host, "floor", new(-20, -1, -20), new(20, 0, 20));
        Cart(host, "cart", 0, 0, 0);
        Assert.Equal((1, 0), (host.Machines.Inspect(host.Level).Free, host.Machines.Inspect(host.Level).Problems.Count));
        host.Do("""{"op": "set_loose", "objects": ["cart"], "loose": false}""");
        // Somebody may push the wheels of a model by hand. It wants to drive when something turns them.
        Assert.Empty(host.Machines.Inspect(host.Level).Problems);
        host.Do("""{"op": "set_motor", "joint": "cart-axle-0", "speed": 60}""");
        var problem = Assert.Single(host.Machines.Inspect(host.Level).Problems);
        Assert.Equal("stands_still", problem.Code);
        Assert.Contains("Mark cart as loose", problem.Message);
        host.Do("""{"op": "delete", "objects": ["cart-wheel-1", "cart-wheel-2", "cart-wheel-3"]}""");
        Assert.DoesNotContain(host.Machines.Inspect(host.Level).Problems, one => one.Code == "stands_still");
        host.Do("""{"op": "set_loose", "objects": ["cart-wheel-0"]}""");
        Assert.Contains(host.Machines.Inspect(host.Level).Problems, one => one.Code == "stands_still");
    }

    [Fact]
    public void ABodyOnASpringBobsLikeTheFormula_WhileTheWheelsRoll()
    {
        using var host = new MachineHost();
        Box(host, "floor", new(-20, -1, -20), new(40, 0, 20));
        Cart(host, "cart", 0, 0, 0);
        Box(host, "body", new(-0.5f, 0.8f, -0.3f), new(0.5f, 1, 0.3f));
        const double stiffness = 20_000;
        host.Joint("slider", "spring", "body", "cart", $"\"at\": [0, 0.8, 0], \"axis\": [0, 1, 0], \"stiffness\": {stiffness}");
        host.Runner.RunTo(host.Level, 0);
        host.Hand.Fling(host.Level, host.Mover("cart"), new Vector3(0, 0.35f, 0), new Vector3(3, 0, 0));
        var weight = MassOf(host, "body").Kilograms;
        var (swing, sag) = (2 * Math.PI * Math.Sqrt(weight / stiffness), weight * Gravity / stiffness);
        foreach (var part in new[] { 0.25, 0.5, 1, 1.5, 3, 3.5 })
        {
            // Only whole steps can be looked at.
            var time = Math.Round(part * swing / LevelMotion.TimeStep) * LevelMotion.TimeStep;
            host.Runner.RunTo(host.Level, time);
            var wanted = -sag * (1 - Math.Cos(time / swing * 2 * Math.PI));
            output.WriteLine($"{time:0.000} s: {host.Value("spring") * 1000:0.000} mm, by the formula {wanted * 1000:0.000} mm.");
            Assert.Equal(wanted, host.Value("spring"), 0.01 * sag);
        }

        Assert.True(Part(host, "cart").Motion.Shift.X > 0.5);
    }

    [Fact]
    public void TwoBodiesOnASpringInTheAirSwingAboutTheirCommonMiddle()
    {
        using var host = new MachineHost();
        Box(host, "one", new(0, 100, 0), new(0.5f, 100.5f, 0.5f));
        Box(host, "other", new(1, 100.1f, 0.1f), new(1.3f, 100.4f, 0.4f));
        host.Joint("slider", "spring", "other", "one", "\"at\": [1, 100.25, 0.25], \"axis\": [1, 0, 0], \"stiffness\": 5000, \"relaxed\": 0.1");
        Loose(host, "one");
        host.Runner.RunTo(host.Level, 0);
        var before = Middle(host, "one", "other");
        var (one, other) = (MassOf(host, "one").Kilograms, MassOf(host, "other").Kilograms);
        var pace = Math.Sqrt(5000 * (one + other) / (one * other));
        foreach (var time in new[] { 0.25, 1, 2.5 })
        {
            host.Runner.RunTo(host.Level, time);
            var wanted = 0.1 * (1 - Math.Cos(pace * time));
            output.WriteLine($"{time} s: {host.Value("spring"):0.000000} m, by the formula {wanted:0.000000} m.");
            Assert.Equal(wanted, host.Value("spring"), 1e-3);
            Assert.Equal(before.X, Middle(host, "one", "other").X, 1e-9);
        }
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(0.6f)]
    public void HowHighItBouncesIsInItsMaterial(float bounciness)
    {
        using var host = new MachineHost();
        Material(host, "test", 0.5f, bounciness);
        Box(host, "ground", new(-5, -1, -5), new(5, 0, 5), "test");
        Box(host, "body", new(-0.3f, 2, -0.3f), new(0.3f, 2.2f, 0.3f), "test");
        Wheel(host, "top", new(0, 2.5f, 0), 0.1f, 0.1f);
        host.Joint("hinge", "turn", "top", "body", "\"at\": [0, 2.5, 0], \"axis\": [0, 0, 1]");
        Loose(host, "body");
        var ground = Math.Sqrt(2 * 2 / Gravity);
        host.Runner.RunTo(host.Level, ground + Math.Max(bounciness, 0.2) * ground);
        var height = 2 + Part(host, "body").Motion.Shift.Y;
        output.WriteLine($"Bounciness {bounciness}: {height:0.000} m high, by the formula {2 * bounciness * bounciness:0.000} m.");
        Assert.Equal(2 * bounciness * bounciness, height, 0.03);
    }

    [Fact]
    public void WhatLiesOnItGoesAlong()
    {
        using var host = new MachineHost();
        Box(host, "slope", new(-5, -1, -5), new(60, 0, 5));
        Cart(host, "cart", 0, 0, 0);
        Box(host, "crate", new(-0.2f, 0.45f, -0.2f), new(0.2f, 0.85f, 0.2f));
        host.Do(LevelJson.Serialize(new { op = "rotate", objects = new[] { "slope", "cart", "crate", "cart-wheel-0", "cart-wheel-1", "cart-wheel-2", "cart-wheel-3" }, axis = "z", degrees = -8, pivot = new Vector3(0, 0, 0) }));
        Loose(host, "crate");
        host.Runner.RunTo(host.Level, 3);
        var (cart, crate) = (Part(host, "cart").Motion.Shift, Part(host, "crate").Motion.Shift);
        output.WriteLine($"The cart went {cart.Length} m, and the crate {(crate - cart).Length} m other than it.");
        Assert.True(cart.Length > 4);
        Assert.InRange((crate - cart).Length, 0, 0.01);
    }

    [Fact]
    public void PausingInBetweenChangesNothing()
    {
        Assert.Equal(Run(false), Run(true));
        return;

        static List<RigidMotion> Run(bool isPaused)
        {
            using var host = new MachineHost();
            Box(host, "floor", new(-20, -1, -20), new(20, 0, 20));
            Cart(host, "cart", 0, 1, 0);
            for (var i = 1; i <= 4 && isPaused; i++)
            {
                host.Runner.RunTo(host.Level, i * 0.3);
                host.Runner.Pause(host.Level);
                host.Runner.Update(host.Level);
            }

            host.Runner.RunTo(host.Level, 2);
            return [.. host.Motion.Parts.Select(part => part.Motion)];
        }
    }

    [Theory]
    [InlineData("cart-on-a-hill", 4, 8)]
    [InlineData("cart-with-a-motor", 8.5, 11)]
    public void TheSamplesGoOverTheBumpAndIntoTheCrates(string sample, double time, double place)
    {
        using var host = new MachineHost();
        host.Do(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", $"{sample}.json")));
        var report = host.Machines.Inspect(host.Level);
        Assert.Empty(report.Problems);
        Assert.Equal(1, report.Free);
        host.Runner.RunTo(host.Level, time);
        Assert.Null(host.Motion.Message);
        var (bed, crates) = (Part(host, "bed"), Enumerable.Range(0, 5).Count(i => Part(host, $"crate-0-0-{i}").Motion.Shift.Length > 0.3));
        output.WriteLine($"The bed is at {bed.Middle}, and {crates} of the 5 lowest crates have moved.");
        Assert.True(bed.Middle.X > place);
        Assert.InRange(bed.Middle.Y, 0.25, 0.45);
        Assert.InRange(crates, 2, 5);
    }

    [Fact]
    public void CheckingItLooksAtHowItsPartsMoveAgainstEachOther()
    {
        using var host = new MachineHost();
        Box(host, "floor", new(-20, -1, -20), new(20, 0, 20));
        Cart(host, "cart", 0, 0, 0);
        var gateway = host.Packet.GetSingleton<ICommandGateway>();
        var result = gateway.Invoke(CommandCaller.Agent("tester", "1"), "machine-check", JsonSerializer.SerializeToElement(new { seconds = 1, looks = 6 }));
        output.WriteLine(result.Message);
        output.WriteLine(gateway.Invoke(CommandCaller.Agent("tester", "1"), "machine-status", JsonSerializer.SerializeToElement(new { })).Message);
        Assert.Equal(CommandStatus.Success, result.Status);
        Assert.Contains("fit together", result.Message);
    }
}
