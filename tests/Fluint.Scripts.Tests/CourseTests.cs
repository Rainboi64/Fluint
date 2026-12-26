//
// CourseTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Scripts.Tests;

/// <summary>The sample samples/machines/course.json: a cart with springs, steering and brakes that a script drives over a hill, bumps and ice, and around two bends.</summary>
public sealed class CourseTests(ITestOutputHelper output) : IDisposable
{
    private readonly ScriptHost _host = new();

    private LevelDocument Level => _host.Level;

    private ILevelRunner Clock => _host.Packet.GetSingleton<ILevelRunner>();

    public void Dispose()
    {
        _host.Dispose();
    }

    private void Open(double hurry, bool isAlone = true)
    {
        var samples = Path.Combine(AppContext.BaseDirectory, "samples", "machines");
        foreach (var file in Directory.GetFiles(samples, "*.material").Concat(Directory.GetFiles(samples, "*.script")))
        {
            _host.Write($"{(file.EndsWith(".script", StringComparison.Ordinal) ? "scripts" : "materials")}/{Path.GetFileName(file)}", File.ReadAllText(file));
        }

        _host.Do(File.ReadAllText(Path.Combine(samples, "course.json")));
        if (isAlone)
        {
            _host.Do("""{"op":"delete","objects":["my cart"]}""");
        }

        _host.Do(string.Create(CultureInfo.InvariantCulture, $$"""{"op":"set_script","objects":["bed"],"script":"drive","set":{"Hurry":{{hurry}} } }"""));
    }

    private MovingPart Bed => Level.Motion.PartOf(Assert.Single(Level.FindByName("bed")))!;

    // How far it is from the middle of the way, which is two straights and two half circles.
    private static double Aside(Double3 at)
    {
        var x = Math.Max(0, Math.Abs(at.X) - 14);
        return Math.Sqrt(x * x + at.Z * at.Z) - 8;
    }

    private double Value(string joint)
    {
        return _host.Packet.GetSingleton<IMachines>().Read(Level, Level.IdOf(Assert.Single(Level.FindByName(joint)))).Value!.Value;
    }

    private (double Most, double Around, double Highest) Drive(double seconds)
    {
        var (most, around, last, highest) = (0.0, 0.0, 0.0, 0.0);
        for (var i = 1; i <= seconds * 4; i++)
        {
            for (var part = 0; part < 10; part++)
            {
                Clock.RunTo(Level, (i - 1 + (part + 1) / 10.0) / 4);
                // Where the way is flat but for the bumps.
                highest = Bed.Middle.Z < 0 ? Math.Max(highest, Bed.Middle.Y) : highest;
            }

            Assert.Null(Level.Motion.Message);
            var (at, speed) = (Bed.Middle, Bed.Speed.Length);
            var angle = Math.Atan2(at.X, at.Z);
            around += i == 1 ? 0 : Math.IEEERemainder(angle - last, Math.Tau);
            (last, most) = (angle, Math.Max(most, Math.Abs(Aside(at))));
            if (i % 2 == 0)
            {
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{i / 4.0,5:0.0} s: at {at.X,6:0.0} {at.Y:0.00} {at.Z,6:0.0}, {speed:0.0} m/s, {Aside(at),5:0.00} m aside, steering {Value("steering"),5:0.0}° {Value("steering-right"),5:0.0}°"));
            }
        }

        return (most, around / Math.Tau, highest);
    }

    [Fact]
    public void ItDrivesARound()
    {
        Open(1);
        var report = _host.Packet.GetSingleton<IMachines>().Inspect(Level);
        Assert.Empty(report.Problems);
        var (most, around, highest) = Drive(26);
        output.WriteLine($"{around:0.00} rounds, at most {most:0.00} m aside, over the bumps the bed is at most {highest:0.000} m high.");
        Assert.True(Math.Abs(around) > 0.95);
        Assert.InRange(most, 0, 1);
        // It stands 0.56 m high, and the bumps are 0.05 m high.
        Assert.InRange(highest, 0.5, 0.65);
    }

    // The cart beside it. Whoever steers looks four times a second where it is and presses keys, as a person does.
    [Fact]
    public void KeysDriveTheOtherCartAroundABendAndPastTheCrates()
    {
        Open(1, false);
        var bed = Assert.Single(Level.FindByName("my bed"));
        var keys = _host.Packet.GetSingleton<ILevelKeys>();
        Assert.True(keys.Take(Level, new MotionId(Level.IdOf(bed))));
        var (around, last, most, fastest) = (0.0, Math.Atan2(-14, 12.5), 0.0, 0.0);
        for (var i = 1; i <= 100 && Math.Abs(around) < 0.55; i++)
        {
            Clock.RunTo(Level, i / 8.0 * 2);
            Assert.Null(Level.Motion.Message);
            var part = Level.Motion.PartOf(bed)!;
            var (at, front) = (part.Middle, part.Motion.Turned(new Double3(1, 0, 0)));
            var angle = Math.Atan2(at.X, at.Z);
            around += Math.IEEERemainder(angle - last, Math.Tau) / Math.Tau;
            (last, fastest) = (angle, Math.Max(fastest, part.Speed.Length));
            keys.Press(Level, KeyDriver.Steer(at, front, KeyDriver.Outside));
            most = Math.Max(most, Math.Abs(Aside(at) + 8 - KeyDriver.Outside));
        }

        output.WriteLine($"{around:0.00} rounds in {Level.Motion.Time:0} s, at most {most:0.00} m aside, {fastest:0.0} m/s, {Level.Motion.KeyMoments.Count} times other keys");
        Assert.True(Math.Abs(around) >= 0.55);
        Assert.InRange(most, 0, 3);

        // The script has driven its own meanwhile, and heard nothing.
        Assert.True(Math.Abs(Aside(Bed.Middle)) < 1);
    }

    [Fact]
    public void TwiceAsFastItLeavesTheBend()
    {
        Open(2.2);
        var (most, _, _) = Drive(10);
        output.WriteLine($"At most {most:0.00} m aside.");
        Assert.True(most > 2.5);
    }

    [Fact]
    public void FastOverTheBumpsItsSpringsKeepItOnTheGround()
    {
        Open(1.6);
        var (most, _, highest) = Drive(13);
        output.WriteLine($"At most {most:0.00} m aside, over the bumps the bed is at most {highest:0.000} m high.");
        Assert.InRange(highest, 0.5, 0.8);
    }
}
