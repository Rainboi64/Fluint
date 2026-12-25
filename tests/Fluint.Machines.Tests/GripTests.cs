//
// GripTests.cs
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

/// <summary>What rolls and presses on the ground drives off, brakes, climbs and goes through a bend as the formulas say, and slides where they say so.</summary>
public class GripTests(ITestOutputHelper output)
{
    private const double Gravity = 9.81;

    // As in FreeTests.Cart: the wheels, from axle to axle, and from side to side.
    private const double Radius = 0.25, Length = 1.1, Track = 0.9;

    private static void Material(MachineHost host, string name, double friction, double rolling = 0, string more = "")
    {
        var folder = Directory.CreateDirectory(Path.Combine(host.Workspace.ProjectFolder, "materials"));
        File.WriteAllText(Path.Combine(folder.FullName, $"{name}.material"),
            string.Create(CultureInfo.InvariantCulture, $$"""{ "fluint_material": 1, "matter": { "density": 1000, "friction": {{friction}}, "rolling": {{rolling}}{{more}} } }"""));
    }

    private static MovingPart Part(MachineHost host, string name)
    {
        return host.Motion.PartOf(host.Find(name)) ?? throw new InvalidOperationException($"{name} does not move.");
    }

    private static Mass MassOf(MachineHost host, string name)
    {
        var matter = host.Packet.GetSingleton<IMatter>();
        return matter.PiecesOf(host.Level, host.Find(name)).Aggregate(Mass.None, (sum, piece) => sum + matter.MassOf(piece));
    }

    private static readonly string[] Names = ["cart", "cart-wheel-0", "cart-wheel-1", "cart-wheel-2", "cart-wheel-3"];

    /// <summary>All of it, and how hard one wheel is to turn.</summary>
    private static (double Kilograms, double Height, double Wheel) Sum(MachineHost host)
    {
        var all = Names.Aggregate(Mass.None, (sum, name) => sum + MassOf(host, name));
        return (all.Kilograms, all.Middle.Y, MassOf(host, "cart-wheel-0").Inertia.ZZ);
    }

    // A cart on a floor. 0 and 2 are the wheels at the back, and it drives towards +X. Then all of it is turned.
    private static MachineHost Host(double friction, double climb = 0, double lean = 0, double rolling = 0, Action<MachineHost>? before = null)
    {
        var host = new MachineHost();
        Material(host, "ground", friction, rolling);
        host.Do("""{"op": "create_box", "name": "floor", "min": [-80, -1, -80], "max": [80, 0, 80], "material": "ground"}""");
        FreeTests.Cart(host, "cart", 0, 0, 0);
        host.Do(LevelJson.Serialize(new { op = "set_material", objects = Names, material = "ground" }));
        before?.Invoke(host);
        foreach (var (axis, degrees) in new[] { ("z", climb), ("x", lean) })
        {
            if (degrees != 0)
            {
                host.Do(LevelJson.Serialize(new { op = "rotate", objects = Names.Append("floor"), axis, degrees, pivot = Vector3.Zero }));
            }
        }

        return host;
    }

    private static void Motors(MachineHost host, double speed, double strongest, params int[] wheels)
    {
        foreach (var wheel in wheels)
        {
            host.Do(string.Create(CultureInfo.InvariantCulture, $$"""{"op": "set_motor", "joint": "cart-axle-{{wheel}}", "speed": {{speed}}, "strongest": {{strongest}}}"""));
        }
    }

    [Theory]
    [InlineData(0.01)]
    [InlineData(0.05)]
    public void WhatRollsComesToRestByItself(double rolling)
    {
        const double speed = 1.5;
        using var host = Host(0.8, rolling: rolling);
        var (all, _, wheel) = Sum(host);
        Motors(host, -speed / Radius * 60 / Math.Tau, 5000, 0, 2);
        host.Runner.RunTo(host.Level, 1);
        foreach (var axle in new[] { 0, 2 })
        {
            host.Do($$"""{"op": "set_motor", "joint": "cart-axle-{{axle}}"}""");
        }

        host.Runner.RunTo(host.Level, 1 + 1 / 120.0);
        var (from, began) = (Part(host, "cart").Motion.Shift.X, Part(host, "cart").Speed.X);
        // The wheels turn as well, and what holds them back has to stop that too.
        var slower = rolling * Gravity * all / (all + 4 * wheel / (Radius * Radius));
        host.Runner.RunTo(host.Level, 1 + began / slower + 2);
        var (way, wanted) = (Part(host, "cart").Motion.Shift.X - from, began * began / (2 * slower));
        output.WriteLine($"From {began:0.000} m/s it rolls {way:0.0000} m, by the formula {wanted:0.0000}. At the end it goes {Part(host, "cart").Speed.Length:0.0e0} m/s.");
        Assert.Equal(wanted, way, 0.01 * wanted + 0.005);
        Assert.InRange(Part(host, "cart").Speed.Length, 0, 1e-3);
    }

    // On a slope that is steeper than it holds back it goes, and on one that is less steep it does not get away.
    [Theory]
    [InlineData(0.5)]
    [InlineData(2)]
    public void OnASlopeItRollsOnlyWhenThatIsSteeper(double share)
    {
        const double rolling = 0.05;
        using var host = Host(0.8, Math.Atan(rolling * share) * 180 / Math.PI, rolling: rolling);
        var (all, _, wheel) = Sum(host);
        host.Runner.RunTo(host.Level, 3);
        var way = (Part(host, "cart").Motion.Moved(new Double3(0, 0.35, 0)) - new Double3(0, 0.35, 0)).Length;
        var angle = Math.Atan(rolling * share);
        var wanted = Math.Max(0, Math.Sin(angle) - rolling * Math.Cos(angle)) * Gravity * all / (all + 4 * wheel / (Radius * Radius)) * 4.5;
        output.WriteLine($"At {share} of the slope it has rolled {way:0.0000} m after 3 s, by the formula {wanted:0.0000}.");
        Assert.Equal(wanted, way, 0.02 + 0.01 * wanted);
    }

    // Without springs a hard wheel is thrown up by a step, but it never gets more than it had.
    [Theory]
    [InlineData(3)]
    [InlineData(6)]
    [InlineData(10)]
    public void SmallStepsGiveNothingToWhatRollsOverThem(double speed)
    {
        using var host = Host(0.8, before: host =>
        {
            for (var i = 0; i < 6; i++)
            {
                host.Do(string.Create(CultureInfo.InvariantCulture, $$"""{"op": "create_box", "name": "step-{{i}}", "min": [{{10 + i}}, 0, -3], "max": [{{10.3 + i}}, 0.02, 3], "material": "ground"}"""));
            }
        });
        var masses = Names.Select(name => MassOf(host, name)).ToArray();
        // It drives off as fast as its grip lets it, so it needs the more way the faster it shall be.
        Motors(host, -speed / Radius * 60 / Math.Tau, 5000, 0, 1, 2, 3);
        double Energy()
        {
            return Names.Zip(masses).Sum(each =>
            {
                var (part, mass) = (Part(host, each.First), each.Second);
                var turning = part.Turning;
                return mass.Kilograms * (part.Speed.LengthSquared / 2 + Gravity * part.Motion.Moved(mass.Middle).Y)
                    + (mass.Inertia.XX * turning.X * turning.X + mass.Inertia.YY * turning.Y * turning.Y + mass.Inertia.ZZ * turning.Z * turning.Z) / 2;
            });
        }

        var time = 1 / 60.0;
        host.Runner.RunTo(host.Level, time);
        while (Part(host, "cart").Motion.Shift.X < 8.5)
        {
            host.Runner.RunTo(host.Level, time += 1 / 60.0);
        }

        foreach (var axle in new[] { 0, 1, 2, 3 })
        {
            host.Do($$"""{"op": "set_motor", "joint": "cart-axle-{{axle}}"}""");
        }

        host.Runner.RunTo(host.Level, time += 1 / 60.0);
        var (from, most, highest, still) = (Energy(), 0.0, 0.0, Part(host, "cart").Motion.Shift.Y);
        for (var end = time + 10 / speed; time < end;)
        {
            host.Runner.RunTo(host.Level, time += 1 / 120.0);
            (most, highest) = (Math.Max(most, Energy()), Math.Max(highest, Part(host, "cart").Motion.Shift.Y - still));
        }

        output.WriteLine($"At {speed} m/s it has {from:0} J, on the steps never more than {most:0} and at the end {Energy():0}; its bed goes up by {highest:0.000} m.");
        Assert.InRange(most, 0, from * 1.005);
    }

    [Fact]
    public void DrivesOffWithoutSpinning()
    {
        using var host = Host(0.8);
        var (all, _, wheel) = Sum(host);
        const double force = 60;
        Motors(host, -3000, force, 0, 2);
        host.Runner.RunTo(host.Level, 1.5);
        var wanted = 2 * force / Radius / (all + 4 * wheel / (Radius * Radius)) * 1.5;
        var (speed, spin) = (Part(host, "cart").Speed.X, Part(host, "cart-wheel-0").Turning.Z * -Radius);
        output.WriteLine($"{all} kg: {speed:0.0000} m/s after 1.5 s, by the formula {wanted:0.0000}; its wheels {spin:0.0000}");
        Assert.Equal(wanted, speed, 0.002 * wanted);
        Assert.Equal(speed, spin, 0.001 * wanted);
    }

    [Fact]
    public void DrivesOffWithWheelsThatSpin_AndTheWeightGoesOntoThem()
    {
        const double friction = 0.5;
        using var host = Host(friction);
        var (all, height, wheel) = Sum(host);
        Motors(host, -600, 250, 0, 2);
        // Wheels that spin do not hold sideways, so a little later it would swerve: the smallest thing is enough for that.
        host.Runner.RunTo(host.Level, 0.5);
        var before = Part(host, "cart").Speed.X;
        host.Runner.RunTo(host.Level, 0.7);
        var pace = (Part(host, "cart").Speed.X - before) / 0.2;
        // The wheels at the front roll and take a part of the force. a is what is looked for in: all·a = µ·back - 2·I·a/r², back·L = all·g·L/2 + all·a·h + 2·I·a/r.
        var wanted = friction * all * Gravity / 2 / (all + 2 * wheel / (Radius * Radius) - friction * (all * height + 2 * wheel / Radius) / Length);
        var evenly = friction * all * Gravity / 2 / (all + 2 * wheel / (Radius * Radius));
        output.WriteLine($"{pace:0.0000} m/s², by the formula {wanted:0.0000}, and {evenly:0.0000} if the weight stayed. The wheels go {Part(host, "cart-wheel-0").Turning.Z * -Radius:0.00} m/s.");
        Assert.Equal(wanted, pace, 0.01 * wanted);
    }

    [Fact]
    public void BrakesWithWheelsThatDoNotTurn()
    {
        const double friction = 0.7;
        using var host = Host(friction);
        Motors(host, 0, 5000, 0, 1, 2, 3);
        host.Runner.RunTo(host.Level, 0.5);
        host.Hand.Fling(host.Level, host.Mover("cart"), new Vector3(0, 0.3f, 0), new Vector3(8, 0, 0));
        host.Runner.RunTo(host.Level, 0.5 + 1 / 120.0);
        var (from, speed) = (Part(host, "cart").Motion.Shift.X, Part(host, "cart").Speed.X);
        host.Runner.RunTo(host.Level, 4);
        var (way, wanted) = (Part(host, "cart").Motion.Shift.X - from, speed * speed / (2 * friction * Gravity));
        output.WriteLine($"From {speed:0.000} m/s it stops after {way:0.0000} m, by the formula {wanted:0.0000}.");
        Assert.Equal(wanted, way, 0.01 * wanted);
        Assert.Equal(0, Part(host, "cart").Speed.Length, 1e-3);
    }

    [Theory]
    [InlineData(0.97)]
    [InlineData(1.03)]
    public void StandsOnASlopeAsSteepAsItsGrip(double share)
    {
        const double friction = 0.6;
        var angle = Math.Atan(friction * share);
        using var host = Host(friction, angle * 180 / Math.PI);
        Motors(host, 0, 5000, 0, 1, 2, 3);
        host.Runner.RunTo(host.Level, 2);
        var way = Part(host, "cart").Motion.Moved(new Double3(0, 0.35, 0)) - new Double3(0, 0.35, 0);
        var wanted = share < 1 ? 0 : Gravity * (Math.Sin(angle) - friction * Math.Cos(angle)) * 2;
        output.WriteLine($"At {share} of its grip it has slid {way.Length:0.0000} m after 2 s, by the formula {wanted:0.0000}.");
        Assert.Equal(wanted, way.Length, 0.004);
    }

    [Theory]
    [InlineData(0.95)]
    [InlineData(1.05)]
    public void ClimbsASlopeWithTwoWheelsThatDrive(double share)
    {
        const double friction = 0.6;
        using var flat = Host(friction);
        var (_, height, _) = Sum(flat);
        // What stands on the wheels at the back is more on a slope.
        var steepest = friction * Length / 2 / (Length - friction * height);
        using var host = Host(friction, Math.Atan(steepest * share) * 180 / Math.PI);
        Motors(host, -30, 5000, 0, 2);
        host.Runner.RunTo(host.Level, 3);
        var way = Part(host, "cart").Speed.X;
        output.WriteLine($"At {share} of the steepest slope ({Math.Atan(steepest) * 180 / Math.PI:0.00}°) it goes {way:0.000} m/s.");
        Assert.True(share < 1 ? way > 0.3 : way < -0.05);
    }

    [Theory]
    [InlineData(0.97)]
    [InlineData(1.03)]
    public void WheelsThatRollHoldSideways(double share)
    {
        const double friction = 0.6;
        var angle = Math.Atan(friction * share);
        using var host = Host(friction, 0, angle * 180 / Math.PI);
        host.Runner.RunTo(host.Level, 2);
        var way = Part(host, "cart").Motion.Moved(new Double3(0, 0.35, 0)) - new Double3(0, 0.35, 0);
        var wanted = share < 1 ? 0 : Gravity * (Math.Sin(angle) - friction * Math.Cos(angle)) * 2;
        output.WriteLine($"At {share} of its grip it has slid {way.Length:0.0000} m after 2 s, by the formula {wanted:0.0000}.");
        Assert.Equal(wanted, way.Length, 0.01);
    }

    // The same grip is for driving and for holding: 0.6 and 0.6 of it together are 0.85, and 0.8 and 0.8 are 1.13.
    [Theory]
    [InlineData(0.6, 0.6)]
    [InlineData(0.3, 0.9)]
    [InlineData(0.5, 0.95)]
    [InlineData(0.8, 0.8)]
    [InlineData(0.9, 0.7)]
    public void DrivingTakesFromWhatHoldsSideways(double drive, double side)
    {
        // Hardly any, so that all four wheels carry the same.
        const double friction = 0.1;
        var angle = Math.Atan(friction * side);
        using var host = Host(friction, 0, angle * 180 / Math.PI);
        var (all, _, wheel) = Sum(host);
        // The same on all four.
        Motors(host, -30000, drive * friction * all * Gravity * Math.Cos(angle) * Radius / 4, 0, 1, 2, 3);
        host.Runner.RunTo(host.Level, 0.5);
        var speed = Part(host, "cart").Speed;
        var slid = Math.Sqrt(speed.Y * speed.Y + speed.Z * speed.Z);
        // What the motors take is gone, and the rest is all that holds it. A little of the motors goes into the wheels themselves.
        var taken = drive * all / (all + 4 * wheel / (Radius * Radius));
        var wanted = Math.Max(0, side - Math.Sqrt(1 - taken * taken)) * friction * Gravity * Math.Cos(angle) * 0.5;
        output.WriteLine($"With {drive} for driving and {side} for the side, {Math.Sqrt(drive * drive + side * side):0.00} of the grip: {speed.X:0.000} m/s forward and {slid:0.0000} m/s sideways, by the formula {wanted:0.0000}.");
        Assert.Equal(wanted, slid, 0.002 + 0.1 * wanted);
    }

    // The same bend faster and faster. Its wheels at the front stand as they have to, and the same small force drives all four.
    [Fact]
    public void InABendItHoldsUntilItsGripIsUsedUp()
    {
        const double friction = 0.5, bend = 8;
        using var host = Host(friction, before: host => Turn(host, bend));
        var (all, _, _) = Sum(host);
        Motors(host, -30000, 0.15 * friction * all * Gravity * Radius / 4, 0, 1, 2, 3);
        var (most, slides) = (0.0, 0.0);
        for (var time = 0.5; time < 13; time += 0.5)
        {
            host.Runner.RunTo(host.Level, time);
            var (speed, turning) = (Part(host, "cart").SpeedOf(Part(host, "cart").Motion.Moved(new Double3(-0.55, 0.35, 0))), Part(host, "cart").Turning.Y);
            var (pace, around) = (speed.Length * turning, speed.Length / turning);
            most = Math.Max(most, pace / (friction * Gravity));
            slides = slides == 0 && around > bend * 1.25 ? pace / (friction * Gravity) : slides;
            if (Math.Abs(time % 1) < 0.01)
            {
                output.WriteLine($"{time} s: {speed.Length:0.00} m/s around {around:0.00} m, {pace / (friction * Gravity):0.000} of its grip.");
            }
        }

        Assert.InRange(most, 0.9, 1);
        Assert.InRange(slides, 0.85, 1);
    }

    // The wheels at the front look at the middle of the bend, which is beside the axle at the back.
    private static void Turn(MachineHost host, double bend)
    {
        foreach (var (wheel, side) in new[] { (1, -Track / 2), (3, Track / 2) })
        {
            var angle = Math.Atan(Length / (bend + side));
            host.Do(LevelJson.Serialize(new { op = "rotate", objects = new[] { $"cart-wheel-{wheel}", $"cart-axle-{wheel}" }, axis = "y", degrees = angle * 180 / Math.PI, pivot = new Vector3(0.55f, 0.25f, (float)side) }));
        }
    }
}
