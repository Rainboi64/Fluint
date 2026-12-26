//
// AirTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Globalization;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Machines.Tests;

/// <summary>What moves through air falls, glides, turns and blows away as the formulas say.</summary>
public class AirTests(ITestOutputHelper output)
{
    private const double Gravity = 9.81, Density = 1.225;

    private static void Box(MachineHost host, string name, Vector3 min, Vector3 max, string? material = null, Vector3? turn = null)
    {
        host.Do(LevelJson.Serialize(new { op = "create_box", name, min, max, material }));
        if (turn is { } degrees)
        {
            host.Do(LevelJson.Serialize(new { op = "rotate", objects = new[] { name }, axis = degrees, degrees = degrees.Length() }));
        }
    }

    private static void Material(MachineHost host, string name, float density)
    {
        var folder = Directory.CreateDirectory(Path.Combine(host.Workspace.ProjectFolder, "materials"));
        File.WriteAllText(Path.Combine(folder.FullName, $"{name}.material"), string.Create(CultureInfo.InvariantCulture, $$"""{ "fluint_material": 1, "matter": { "density": {{density}} } }"""));
    }

    private static void Loose(MachineHost host, params string[] names)
    {
        host.Do(LevelJson.Serialize(new { op = "set_loose", objects = names }));
    }

    private static MovingPart Part(MachineHost host, string name)
    {
        return host.Motion.PartOf(host.Find(name)) ?? throw new InvalidOperationException($"{name} does not move.");
    }

    private static void Air(MachineHost host, string more = "")
    {
        host.Do($$"""{"op": "set_air"{{more}}}""");
    }

    [Theory]
    [InlineData("cube", 1.05, 1.0)]
    [InlineData("plate", 1.15, 1.0)]
    [InlineData("ball", 0.47, 0.785398)]
    public void SomethingFallsAsFastAsItsDragSays(string what, double drag, double area)
    {
        using var host = new MachineHost();
        Material(host, "light", what == "plate" ? 1000 : 30);
        switch (what)
        {
            case "cube":
                Box(host, "it", new(-0.5f, 0, -0.5f), new(0.5f, 1, 0.5f), "light");
                break;
            case "plate":
                Box(host, "it", new(-0.5f, 0, -0.5f), new(0.5f, 0.01f, 0.5f), "light");
                break;
            default:
                AirShapeTests.Round(host, "it", "light", [.. AirShapeTests.Arc(0.5, -90, 90)]);
                break;
        }

        Loose(host, "it");
        Air(host);
        host.Runner.RunTo(host.Level, 0);
        var matter = host.Packet.GetSingleton<IMatter>();
        var mass = matter.PiecesOf(host.Level, host.Find("it")).Sum(piece => matter.MassOf(piece).Kilograms);
        host.Runner.RunTo(host.Level, 12);
        var wanted = Math.Sqrt(2 * mass * Gravity / (Density * drag * area));
        var part = Part(host, "it");
        output.WriteLine($"{what} of {mass:0.0} kg: {part.Speed} m/s, by the table {wanted:0.00} m/s, turning {part.Turning}");
        Assert.InRange(-part.Speed.Y, wanted * 0.93, wanted * 1.07);
    }

    // A heavy point and feathers behind.
    private static void Dart(MachineHost host, double high = 10)
    {
        var y = (float)high;
        Material(host, "wood", 600);
        Material(host, "steel", 7850);
        Box(host, "shaft", new(0, y - 0.01f, -0.01f), new(1, y + 0.01f, 0.01f), "wood");
        Box(host, "point", new(1, y - 0.015f, -0.015f), new(1.06f, y + 0.015f, 0.015f), "steel");
        Box(host, "flat", new(0, y - 0.0015f, -0.08f), new(0.15f, y + 0.0015f, 0.08f), "wood");
        Box(host, "upright", new(0, y - 0.08f, -0.0015f), new(0.15f, y + 0.08f, 0.0015f), "wood");
        host.Do("""{"op": "group", "objects": ["shaft", "point", "flat", "upright"], "name": "dart"}""");
        Loose(host, "dart");
    }

    // Between the way it goes and where its point is, in degrees.
    private static double Aside(MachineHost host)
    {
        var part = Part(host, "shaft");
        return Math.Acos(Math.Clamp(Double3.Dot(part.Motion.Turned(new Double3(1, 0, 0)), part.Speed.Normalized()), -1, 1)) * 180 / Math.PI;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADartTurnsItsPointToWhereItFlies(bool hasAir)
    {
        using var host = new MachineHost();
        Dart(host, 60);
        if (hasAir)
        {
            Air(host);
        }

        // It is let go flat, and what is let go falls straight down.
        host.Runner.RunTo(host.Level, 0.1);
        Assert.Equal(90, Aside(host), 3.0);
        host.Runner.RunTo(host.Level, 3);
        output.WriteLine($"{Aside(host)}° aside after 3 s");
        Assert.InRange(Aside(host), hasAir ? 0 : 85, hasAir ? 10 : 95);
    }

    [Fact]
    public void InStillAirATumblingBoardOnlyLosesEnergy()
    {
        using var host = new MachineHost();
        Material(host, "light", 60);
        Box(host, "board", new(-0.6f, 100, -0.2f), new(0.6f, 100.05f, 0.2f), "light");
        Loose(host, "board");
        Air(host);
        host.Runner.RunTo(host.Level, 0);
        var matter = host.Packet.GetSingleton<IMatter>();
        var mass = matter.PiecesOf(host.Level, host.Find("board")).Aggregate(Mass.None, (sum, piece) => sum + matter.MassOf(piece));
        host.Hand.Fling(host.Level, host.Mover("board"), new Vector3(0.5f, 100, 0.15f), new Vector3(3, 9, 5));
        host.Runner.RunTo(host.Level, 1 / 60.0);
        var (before, first) = (Energy(), Energy());
        for (var i = 3; i <= 480; i++)
        {
            host.Runner.RunTo(host.Level, i / 120.0);
            var now = Energy();
            Assert.True(now <= before + 1e-3 * first, $"Step {i}: {before} J became {now} J.");
            before = now;
        }

        output.WriteLine($"{first} J became {before} J");
        Assert.True(before < first * 0.8);

        double Energy()
        {
            var part = Part(host, "board");
            return mass.Kilograms * (Gravity * part.Middle.Y + part.Speed.LengthSquared / 2) + Double3.Dot(part.Turning, mass.Inertia.Turned(part.Motion) * part.Turning) / 2;
        }
    }

    [Fact]
    public void APendulumSwingsLessAndLess()
    {
        Assert.InRange(Farthest(false), 58, 61);
        Assert.InRange(Farthest(true), 5, 45);

        // How far it still swings after ten seconds.
        double Farthest(bool hasAir)
        {
            using var host = new MachineHost();
            Material(host, "light", 60);
            Box(host, "arm", new(0, 5, -0.4f), new(2, 5.04f, 0.4f), "light");
            host.Joint("hinge", "turn", "arm", null, "\"at\": [0, 5.02, 0], \"axis\": [0, 0, 1]");
            Loose(host, "arm");
            host.Do("""{"op": "rotate", "objects": ["arm", "turn"], "axis": "z", "degrees": -30, "pivot": [0, 5.02, 0]}""");
            if (hasAir)
            {
                Air(host);
            }

            var most = 0.0;
            for (var time = 10.0; time < 13.5; time += 0.05)
            {
                host.Runner.RunTo(host.Level, time);
                most = Math.Max(most, Math.Abs(host.Machines.Read(host.Level, host.Id("turn")).Value!.Value + 60));
            }

            output.WriteLine($"{(hasAir ? "in air" : "without air")}: {most}°");
            return most;
        }
    }

    [Fact]
    public void WindTakesWhatIsLightAndAGustWakesWhatRests()
    {
        using var host = new MachineHost();
        Material(host, "light", 20);
        Box(host, "ground", new(-50, -1, -50), new(50, 0, 50));
        Box(host, "carton", new(-0.25f, 0, -0.25f), new(0.25f, 0.5f, 0.25f), "light");
        Box(host, "stone", new(-0.25f, 0, 4.75f), new(0.25f, 0.5f, 5.25f));
        Loose(host, "carton", "stone");
        Air(host, ", \"wind\": [2, 0, 0], \"gust\": 14, \"every\": 16");
        host.Runner.RunTo(host.Level, 16);
        // Between two gusts both rest, and the next one wakes the carton.
        var before = Part(host, "carton").Middle.X;
        output.WriteLine($"{Part(host, "carton").Middle} {Part(host, "stone").Middle}");
        Assert.True(before > 2);
        Assert.True(Part(host, "carton").IsAsleep);
        Assert.True(Part(host, "stone").IsAsleep);
        host.Runner.RunTo(host.Level, 26);
        Assert.True(Part(host, "carton").Middle.X > before + 2);
        Assert.Equal(0, Part(host, "stone").Middle.X, 0.01);
    }

    [Fact]
    public void ABoxInStillAirStaysWhereItIs()
    {
        using var host = new MachineHost();
        Material(host, "light", 20);
        Box(host, "ground", new(-5, -1, -5), new(5, 0, 5));
        Box(host, "carton", new(-0.25f, 0, -0.25f), new(0.25f, 0.5f, 0.25f), "light");
        Loose(host, "carton");
        Air(host);
        host.Runner.RunTo(host.Level, 5);
        var part = Part(host, "carton");
        Assert.True(part.IsAsleep);
        Assert.True((part.Middle - new Double3(0, 0.25, 0)).Length < 0.002, $"{part.Middle}");
    }

    [Fact]
    public void APropellerPullsAndTheMotorPaysForIt()
    {
        using var host = new MachineHost();
        Material(host, "wood", 600);
        Box(host, "stand", new(-0.5f, 0, -0.1f), new(-0.1f, 3, 0.1f));
        Box(host, "hub", new(-0.05f, 2.45f, -0.05f), new(0.05f, 2.55f, 0.05f), "wood");
        for (var i = 0; i < 3; i++)
        {
            Box(host, $"blade-{i}", new(-0.005f, 2.52f, -0.04f), new(0.005f, 3, 0.04f), "wood");
            host.Do($$"""{"op": "rotate", "objects": ["blade-{{i}}"], "axis": "y", "degrees": 20, "pivot": [0, 2.5, 0]}""");
            host.Do($$"""{"op": "rotate", "objects": ["blade-{{i}}"], "axis": "x", "degrees": {{i * 120}}, "pivot": [0, 2.5, 0]}""");
            host.Joint("fixed", $"bolt-{i}", $"blade-{i}", "hub", "");
        }

        host.Joint("hinge", "shaft", "hub", "stand", "\"at\": [0, 2.5, 0], \"axis\": [1, 0, 0], \"speed\": 900, \"strongest\": 100");
        Air(host);
        host.Runner.RunTo(host.Level, 3);
        var (matter, turning) = (host.Packet.GetSingleton<IMatter>(), 900 * Math.Tau / 60);
        var shape = host.Packet.GetSingleton<IAirflow>().ShapeOf([.. new[] { "hub", "blade-0", "blade-1", "blade-2" }.SelectMany(name => matter.PiecesOf(host.Level, host.Find(name)))]);
        var push = shape.PushOn(new AirFlow(Density, Double3.Zero), RigidMotion.None, new Double3(0, 2.5, 0), Double3.Zero, new Double3(turning, 0, 0));
        var shaft = Assert.Single(host.Machines.Inspect(host.Level).Joints, joint => joint.Name == "shaft");
        var power = -push.Torque.X * turning;
        // No propeller can pull harder for its power than one that moves all of the air behind it evenly: (2 rho A)^(1/3) P^(2/3).
        var best = Math.Pow(2 * Density * Math.PI * 0.25, 1 / 3.0) * Math.Pow(power, 2 / 3.0);
        output.WriteLine($"{push.Force.X:0.0} N for {power:0} W, at best {best:0.0} N. The motor gives {shaft.MotorForce} N·m, the air takes {-push.Torque.X} N·m. Parts of a step: {shaft.PartsOfStep}");
        Assert.Equal(900, shaft.Speed!.Value, 1.0);
        Assert.InRange(push.Force.X, best * 0.2, best);
        Assert.InRange(Math.Abs(shaft.MotorForce!.Value) / -push.Torque.X, 0.97, 1.03);
    }

    [Fact]
    public void AirCanChangeWhileTheLevelRuns()
    {
        using var host = new MachineHost();
        Material(host, "light", 30);
        Box(host, "it", new(-0.5f, 500, -0.5f), new(0.5f, 501, 0.5f), "light");
        Loose(host, "it");
        host.Runner.RunTo(host.Level, 1);
        Assert.Equal(-Gravity, Part(host, "it").Speed.Y, 0.05);
        Air(host, ", \"density\": 5");
        host.Runner.RunTo(host.Level, 8);
        var slow = -Part(host, "it").Speed.Y;
        Assert.Equal(Math.Sqrt(2 * 30 * Gravity / (5 * 1.05)), slow, 0.7);
        Air(host, ", \"air\": false");
        host.Runner.RunTo(host.Level, 9);
        Assert.Equal(slow + Gravity, -Part(host, "it").Speed.Y, 0.1);
    }

    [Fact]
    public void TheSameRunTwiceIsTheSame()
    {
        Assert.Equal(Fall(), Fall());

        static (RigidMotion, Double3) Fall()
        {
            using var host = new MachineHost();
            Dart(host, 30);
            Air(host, ", \"wind\": [3, 0, 2], \"gust\": 4");
            host.Runner.RunTo(host.Level, 2);
            var part = Part(host, "shaft");
            return (part.Motion, part.Speed);
        }
    }

    [Fact]
    public void SetAirCanBeTakenBackAndSaysWhatIsWrong()
    {
        using var host = new MachineHost();
        Assert.Null(host.Level.Air);
        Air(host);
        Assert.Equal(Fluint.Layer.Machines.Air.Usual, host.Level.Air);
        Air(host, ", \"wind\": [4, 0, 0], \"gust\": 2");
        Assert.Equal(new Vector3(4, 0, 0), host.Level.Air!.Value.Wind);
        Assert.Equal(Fluint.Layer.Machines.Air.AtTheSea, host.Level.Air!.Value.Density);
        Assert.True(host.Editor.Undo(host.Session).Ok);
        Assert.Equal(Fluint.Layer.Machines.Air.Usual, host.Level.Air);
        Assert.Equal("no_wind", host.Fail("""{"op": "set_air", "gust": 3}""").Code);
        Assert.Equal("out_of_range", host.Fail("""{"op": "set_air", "density": -1}""").Code);
        Assert.Equal("out_of_range", host.Fail("""{"op": "set_air", "wind": [200, 0, 0]}""").Code);
        Assert.Equal("invalid_air", host.Fail("""{"op": "set_air", "air": false, "density": 1}""").Code);
        Air(host, ", \"air\": false");
        Assert.Null(host.Level.Air);
        Assert.True(host.Editor.Undo(host.Session).Ok);
        Assert.Equal(Fluint.Layer.Machines.Air.Usual, host.Level.Air);
    }

    [Fact]
    public void ACopyOfAPrefabFeelsTheAirLikeWhatItWasMadeOf()
    {
        using var host = new MachineHost();
        Material(host, "light", 30);
        Box(host, "one", new(-0.5f, 200, -0.5f), new(0.5f, 201, 0.5f), "light");
        Box(host, "on-top", new(-0.5f, 201, -0.5f), new(0.5f, 201.5f, 0.5f), "light");
        host.Do("""[{"op": "group", "objects": ["one", "on-top"], "name": "crate"}, {"op": "set_loose", "objects": ["crate"]}, {"op": "make_prefab", "objects": ["crate"], "prefab": "crate"}]""");
        host.Do("""{"op": "place_copy", "prefab": "crate", "position": [20, 200, 0], "name": "second"}""");
        Air(host);
        host.Runner.RunTo(host.Level, 6);
        var (first, second) = (Part(host, "crate").Speed, Part(host, "second").Speed);
        output.WriteLine($"{first} and {second}");
        // Without air it would be 58.9 m/s.
        Assert.InRange(-first.Y, 15, 30);
        Assert.Equal(first.Y, second.Y, 0.01);
    }
}
