//
// AirSampleTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Machines.Tests;

/// <summary>The levels in samples/air fly.</summary>
public class AirSampleTests(ITestOutputHelper output)
{
    internal static MachineHost Open(string name)
    {
        var host = new MachineHost();
        var from = Path.Combine(AppContext.BaseDirectory, "samples", "air");
        var materials = Directory.CreateDirectory(Path.Combine(host.Workspace.ProjectFolder, "materials"));
        foreach (var file in Directory.GetFiles(Path.Combine(from, "materials")))
        {
            File.Copy(file, Path.Combine(materials.FullName, Path.GetFileName(file)));
        }

        host.Do(File.ReadAllText(Path.Combine(from, name)));
        return host;
    }

    [Fact]
    public void AGliderFliesSixMetresForEachThatItSinks()
    {
        using var host = Open("glider.json");
        host.Runner.RunTo(host.Level, 2.5);
        var from = host.Motion.PartOf(host.Find("body"))!.Middle; // It has just left the ramp.
        var most = 0.0;
        for (var i = 1; i <= 34; i++)
        {
            host.Runner.RunTo(host.Level, 2.5 + i * 0.25);
            var part = host.Motion.PartOf(host.Find("body"))!;
            most = Math.Max(most, Math.Abs(Math.Asin(part.Motion.Turned(new Double3(0, 0, 1)).Y) * 180 / Math.PI));
        }

        var to = host.Motion.PartOf(host.Find("body"))!.Middle;
        var ratio = (to.X - from.X) / (from.Y - to.Y);
        output.WriteLine(FormattableString.Invariant($"From {from.X:0.0} {from.Y:0.0} to {to.X:0.0} {to.Y:0.0}: {ratio:0.0} metres for each. At most {most:0.0}° to a side."));
        // Its lift is 5 to 6 times its drag at the angles that it flies at, and that is how far it comes.
        Assert.InRange(ratio, 4.5, 7.5);
        Assert.InRange(most, 0, 10);
    }

    [Fact]
    public void AParachuteSlowsACrate()
    {
        using var host = Open("parachute.json");
        // Until the one without a parachute arrives.
        var (fastest, time) = (0.0, 0.0);
        for (var speed = 0.0; speed >= fastest; time += 1 / 60.0)
        {
            fastest = speed;
            host.Runner.RunTo(host.Level, time);
            speed = -host.Motion.PartOf(host.Find("crate-alone"))!.Speed.Y;
        }

        output.WriteLine($"Alone it arrives after {time:0.00} s with {fastest:0.0} m/s.");
        Assert.InRange(fastest, 18, 22);
        host.Runner.RunTo(host.Level, 5);
        var carried = host.Motion.PartOf(host.Find("crate"))!;
        output.WriteLine($"{carried.Speed} at {carried.Middle}");
        Assert.InRange(-carried.Speed.Y, 4.5, 7);
        Assert.True(carried.Motion.Turned(new Double3(0, 1, 0)).Y > 0.95);
    }

    [Fact]
    public void AWindmillTurnsWhereItsBladesLeanAndFasterInAGust()
    {
        using var host = Open("windmill.json");
        var speeds = new List<double>();
        for (var i = 1; i <= 16; i++)
        {
            host.Runner.RunTo(host.Level, i);
            speeds.Add(host.Machines.Inspect(host.Level).Joints.Single(joint => joint.Name == "shaft").Speed!.Value);
        }

        output.WriteLine(string.Join(" ", speeds.Select(speed => $"{speed:0}")));
        // The upper blade leans so that the wind to the east pushes it to the north, and that is backwards around an axis to the east.
        Assert.All(speeds, speed => Assert.True(speed < 0));
        Assert.True(speeds.Skip(6).Min() < speeds.Skip(6).Max() * 1.3);
    }
}
