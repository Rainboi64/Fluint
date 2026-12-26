//
// PlaceTests.cs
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

/// <summary>A motor that goes to a place and holds it, and friction that changes while the machine runs.</summary>
public class PlaceTests(ITestOutputHelper output)
{
    // An arm of 1 m that turns about a level axis at its end, or a block that goes up.
    private static MachineHost Arm(string motor, bool isLying = true)
    {
        var host = new MachineHost();
        host.Do("""{"op": "create_box", "name": "arm", "min": [0, -0.05, -0.05], "max": [1, 0.05, 0.05]}""");
        host.Joint("hinge", "pin", "arm", null, $"\"at\": [0, 0, 0], \"axis\": {(isLying ? "[0, 1, 0]" : "[0, 0, 1]")}, {motor}");
        return host;
    }

    private static double Hold(MachineHost host)
    {
        // Half a metre out, and what the weight of the arm turns with.
        var matter = host.Packet.GetSingleton<IMatter>();
        return matter.MassOf(host.Level.PiecesOf(host.Find("arm")).Single()).Kilograms * Mass.Gravity * 0.5;
    }

    private static JointReading Read(MachineHost host, string joint = "pin")
    {
        return host.Machines.Read(host.Level, host.Id(joint));
    }

    [Theory]
    [InlineData(10, 40)]
    [InlineData(-10, 40)]
    [InlineData(10, -400)]
    public void AMotorThatKeepsItsSpeedGoesThereEvenly_AndStays(double speed, double to)
    {
        using var host = Arm(string.Create(CultureInfo.InvariantCulture, $"\"speed\": {speed}, \"to\": {to}"));
        // 10 turns in a minute are 60° in a second.
        host.Runner.RunTo(host.Level, 0.5);
        Assert.Equal(Math.Sign(to) * 30, host.Value("pin"), 1e-9);
        Assert.Equal(Math.Sign(to) * 10, Read(host).Speed!.Value, 1e-6);
        host.Runner.RunTo(host.Level, 8);
        Assert.Equal(to, host.Value("pin"), 1e-9);
        Assert.Equal(0, Read(host).Speed!.Value, 1e-9);
        Assert.Equal(to, Read(host).GoesTo!.Value, 1e-9);
    }

    [Fact]
    public void InAMachineThatFeelsItsWeightAnExactMotorDoesTheSame()
    {
        using var host = Arm("\"speed\": 10, \"to\": 40", false);
        host.Do("""{"op": "create_box", "name": "hanging", "min": [0.9, -0.6, 0.1], "max": [1, 0, 0.2]}""");
        host.Joint("hinge", "swing", "hanging", "arm", "\"at\": [0.95, 0, 0.1], \"axis\": [0, 0, 1], \"stiffness\": 0.1");
        host.Runner.RunTo(host.Level, 0.5);
        Assert.Equal(30, host.Value("pin"), 1e-9);
        host.Runner.RunTo(host.Level, 5);
        Assert.Equal(40, host.Value("pin"), 1e-9);
        Assert.Equal(0, Read(host).Speed!.Value, 1e-9);
    }

    [Theory]
    [InlineData(300, 1.02)]
    [InlineData(300, 3)]
    [InlineData(300, 30)]
    [InlineData(10, 3)]
    public void AStrongMotorGetsThereWithoutGoingPast_AndHoldsTheWeight(double speed, double share)
    {
        using var host = Arm("\"speed\": 1", false);
        var weight = Hold(host);
        host.Do(string.Create(CultureInfo.InvariantCulture, $$"""{"op": "set_motor", "joint": "pin", "speed": {{speed}}, "strongest": {{weight * share}}, "to": 60}"""));
        var (most, there) = (0.0, 0.0);
        for (var step = 1; step <= 1200; step++)
        {
            host.Runner.RunTo(host.Level, step / 120.0);
            most = Math.Max(most, host.Value("pin"));
            there = Math.Abs(host.Value("pin") - 60) > 0.1 ? step / 120.0 : there;
        }

        output.WriteLine($"With {share} times what it takes and {speed} turns a minute it is there after {there:0.00} s, at most at {most:0.0000}° and at the end at {host.Value("pin"):0.000000}°, and gives {Read(host).MotorForce:0.000} N·m of {weight * Math.Cos(Math.PI / 3):0.000}.");
        Assert.InRange(most, 59.99, 60.05);
        Assert.Equal(60, host.Value("pin"), 1e-3);
        Assert.Equal(weight * Math.Cos(Math.PI / 3), Read(host).MotorForce!.Value, 1e-3 * weight);
    }

    [Fact]
    public void WhatIsStrongerMovesItAway_AndItComesBack()
    {
        using var host = Arm("\"speed\": 30, \"to\": 0", false);
        host.Do(string.Create(CultureInfo.InvariantCulture, $$"""{"op": "set_motor", "joint": "pin", "strongest": {{Hold(host) * 0.5}}}"""));
        host.Runner.RunTo(host.Level, 0.4);
        Assert.InRange(host.Value("pin"), -90, -5);
        host.Do(string.Create(CultureInfo.InvariantCulture, $$"""{"op": "set_motor", "joint": "pin", "strongest": {{Hold(host) * 3}}}"""));
        host.Runner.RunTo(host.Level, 4);
        Assert.Equal(0, host.Value("pin"), 1e-3);
    }

    [Theory]
    [InlineData("")]
    [InlineData(", \"strongest\": 500")]
    public void BeyondItsEndItStaysThere(string strongest)
    {
        using var host = Arm($"\"speed\": 30, \"to\": 70, \"least\": -20, \"most\": 45{strongest}");
        host.Runner.RunTo(host.Level, 2);
        Assert.Equal(45, host.Value("pin"), 1e-3);
        Assert.Null(host.Motion.Message);
        host.Machines.SetPlace(host.Level, host.Id("pin"), -300);
        host.Runner.RunTo(host.Level, 4);
        Assert.Equal(-20, host.Value("pin"), 1e-3);
    }

    [Theory]
    [InlineData("")]
    [InlineData(", \"strongest\": 200")]
    public void SomebodyCanSayAnotherPlace_AsOftenAsTheyLike(string strongest)
    {
        using var host = Arm($"\"speed\": 10{strongest}");
        using var often = Arm($"\"speed\": 10{strongest}");
        foreach (var (one, isOften) in new[] { (host, false), (often, true) })
        {
            one.Runner.RunTo(one.Level, 0.25);
            for (var step = 30; step < 240; step++)
            {
                if (isOften || step == 30)
                {
                    one.Machines.SetPlace(one.Level, one.Id("pin"), -20);
                }

                one.Runner.RunTo(one.Level, (step + 1) / 120.0);
            }
        }

        Assert.Equal(-20, host.Value("pin"), 1e-2);
        Assert.Equal(host.Value("pin"), often.Value("pin"));
        // The level says that it goes on and on.
        host.Machines.SetPlace(host.Level, host.Id("pin"), null);
        Assert.Null(Read(host).GoesTo);
        host.Runner.RunTo(host.Level, 3);
        Assert.Equal(40, host.Value("pin"), 1.0);
        host.Runner.Stop(host.Level);
        Assert.Equal(10, Read(host).Motor!.Value, 1e-6);
    }

    [Fact]
    public void AJointWithoutAMotorGoesThereToo()
    {
        using var host = new MachineHost();
        host.Do("""{"op": "create_box", "name": "lift", "min": [0, 0, 0], "max": [1, 1, 1]}""");
        host.Joint("slider", "way", "lift", null, "\"at\": [0, 0, 0], \"axis\": [0, 1, 0]");
        host.Machines.SetPlace(host.Level, host.Id("way"), 0.6);
        host.Runner.RunTo(host.Level, 1);
        Assert.Equal(0.3, host.Value("way"), 1e-9);
        host.Runner.RunTo(host.Level, 3);
        Assert.Equal(0.6, host.Value("way"), 1e-9);
        Assert.Throws<LevelEditException>(() => host.Machines.SetPlace(host.Level, host.Id("way"), double.NaN));
        Assert.Throws<LevelEditException>(() => host.Machines.SetFriction(host.Level, host.Id("way"), -1));
    }

    [Fact]
    public void TheOperationsKnowIt()
    {
        using var host = Arm("\"speed\": 10, \"to\": 40");
        Assert.Equal(new MotorPlace(40), Place());
        host.Do("""{"op": "set_motor", "joint": "pin", "to": -15}""");
        Assert.Equal(new MotorPlace(-15), Place());
        host.Do("""{"op": "set_motor", "joint": "pin", "speed": 20}""");
        Assert.Equal(new MotorPlace(-15), Place());
        host.Do("""{"op": "set_motor", "joint": "pin", "endless": true}""");
        Assert.Null(Place());
        Assert.True(host.Level.Registry.Has<Motor>(host.Find("pin")));
        host.Do("""{"op": "set_motor", "joint": "pin", "to": 5}""");
        host.Do("""{"op": "set_motor", "joint": "pin"}""");
        Assert.Null(Place());
        Assert.Equal("missing_parameter", host.Fail("""{"op": "set_motor", "joint": "pin", "to": 5}""").Code);

        MotorPlace? Place()
        {
            return host.Level.Registry.TryGet<MotorPlace>(host.Find("pin"), out var place) ? place : null;
        }
    }

    // Four brakes slow it down as the formula says, as long as no wheel slides, and then with all the grip there is. In between the wheels at the
    // back slide first, because the weight goes to the front.
    [Theory]
    [InlineData(50)]
    [InlineData(80)]
    [InlineData(2000)]
    public void FrictionBrakesACartThatRolls(double brake)
    {
        const double friction = 0.6, radius = 0.25;
        using var host = new MachineHost();
        var folder = Directory.CreateDirectory(Path.Combine(host.Workspace.ProjectFolder, "materials"));
        File.WriteAllText(Path.Combine(folder.FullName, "ground.material"), """{ "fluint_material": 1, "matter": { "density": 1000, "friction": 0.6, "rolling": 0 } }""");
        host.Do("""{"op": "create_box", "name": "floor", "min": [-40, -1, -10], "max": [40, 0, 10], "material": "ground"}""");
        FreeTests.Cart(host, "cart", 0, 0, 0);
        string[] names = ["cart", "cart-wheel-0", "cart-wheel-1", "cart-wheel-2", "cart-wheel-3"];
        host.Do(LevelJson.Serialize(new { op = "set_material", objects = names, material = "ground" }));
        var matter = host.Packet.GetSingleton<IMatter>();
        var masses = names.Select(name => matter.MassOf(host.Level.PiecesOf(host.Find(name)).Single())).ToList();
        var (all, wheel) = (masses.Sum(mass => mass.Kilograms), masses[1].Inertia.ZZ);
        foreach (var axle in new[] { 0, 2 })
        {
            host.Do($$"""{"op": "set_motor", "joint": "cart-axle-{{axle}}", "speed": -200, "strongest": 60}""");
        }

        host.Runner.RunTo(host.Level, 3);
        foreach (var axle in new[] { 0, 2 })
        {
            host.Do($$"""{"op": "set_motor", "joint": "cart-axle-{{axle}}"}""");
        }

        for (var axle = 0; axle < 4; axle++)
        {
            host.Machines.SetFriction(host.Level, host.Id($"cart-axle-{axle}"), brake);
        }

        // Without the first moment, in which it nods.
        host.Runner.RunTo(host.Level, 3.1);
        var before = Speed();
        host.Runner.RunTo(host.Level, 3.4);
        var (slower, wanted) = ((before - Speed()) / 0.3, Math.Min(4 * brake / radius / (all + 4 * wheel / (radius * radius)), friction * Mass.Gravity));
        output.WriteLine($"With {brake} N·m in each axle {slower:0.0000} m/s², by the formula {wanted:0.0000}.");
        Assert.Equal(wanted, slower, 0.01 * wanted);
        Assert.Equal(brake, Read(host, "cart-axle-0").Friction!.Value, 1e-9);
        host.Machines.SetFriction(host.Level, host.Id("cart-axle-0"), null);
        Assert.Null(Read(host, "cart-axle-0").Friction);

        double Speed()
        {
            return host.Motion.PartOf(host.Find("cart"))!.Speed.X;
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData(", \"strongest\": 100")]
    public void ItGoesOnWithOtherModules(string strongest)
    {
        using var host = Arm($"\"speed\": 10{strongest}", false);
        using var same = Arm($"\"speed\": 10{strongest}", false);
        foreach (var one in new[] { host, same })
        {
            one.Machines.SetPlace(one.Level, one.Id("pin"), 50);
            one.Machines.SetFriction(one.Level, one.Id("pin"), 3);
            one.Runner.RunTo(one.Level, 0.5);
        }

        using var after = new MachineHost(host);
        after.Runner.RunTo(after.Level, 2);
        same.Runner.RunTo(same.Level, 2);
        Assert.Equal(same.Value("pin"), after.Value("pin"));
        Assert.Equal(50, after.Value("pin"), 1e-2);
        Assert.Equal(3, Read(after).Friction);
    }
}
