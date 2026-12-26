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

    [Fact]
    public void Fly()
    {
        // A dart, with a heavy point and feathers behind, thrown up sideways to its way.
        using var host = new MachineHost();
        Material(host, "wood", 600);
        Material(host, "steel", 7850);
        Box(host, "shaft", new(0, 9.99f, -0.01f), new(1, 10.01f, 0.01f), "wood");
        Box(host, "point", new(1, 9.985f, -0.015f), new(1.06f, 10.015f, 0.015f), "steel");
        Box(host, "flat", new(0, 9.9985f, -0.08f), new(0.15f, 10.0015f, 0.08f), "wood");
        Box(host, "upright", new(0, 9.92f, -0.0015f), new(0.15f, 10.08f, 0.0015f), "wood");
        host.Do("""{"op": "group", "objects": ["shaft", "point", "flat", "upright"], "name": "dart"}""");
        Loose(host, "dart");
        Air(host);
        host.Runner.RunTo(host.Level, 0);
        host.Motion.Add(new Push(new MotionId(host.Id("dart")), new Vector3(20, 0, 0), new Vector3(0, 0, 3)));
        for (var i = 0; i < 14; i++)
        {
            host.Runner.RunTo(host.Level, i * 0.1);
            var part = Part(host, "shaft");
            var nose = part.Motion.Turned(new Double3(1, 0, 0));
            output.WriteLine($"{i * 0.1:0.0} s: nose {Math.Atan2(nose.Y, nose.X) * 180 / Math.PI:0.0}°, way {Math.Atan2(part.Speed.Y, part.Speed.X) * 180 / Math.PI:0.0}°, {part.Speed.Length:0.00} m/s, at {part.Motion.Moved(new Double3(0.5, 10, 0))}");
        }
    }
}
