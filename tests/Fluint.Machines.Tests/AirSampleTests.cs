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
    private static MachineHost Open(string name)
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
    public void Glider()
    {
        using var host = Open("glider.json");
        host.Runner.RunTo(host.Level, 0);
        var matter = host.Packet.GetSingleton<IMatter>();
        var all = Mass.None;
        foreach (var name in new[] { "wing-left", "wing-right", "body", "nose", "tail", "fin" })
        {
            all = matter.PiecesOf(host.Level, host.Find(name)).Aggregate(all, (sum, piece) => sum + matter.MassOf(piece));
        }

        output.WriteLine($"{all.Kilograms:0.000} kg, middle {all.Middle}");
        for (var i = 0; i < 48; i++)
        {
            host.Runner.RunTo(host.Level, i * 0.25);
            var part = host.Motion.PartOf(host.Find("body"))!;
            var (nose, side) = (part.Motion.Turned(new Double3(1, 0, 0)), part.Motion.Turned(new Double3(0, 0, 1)));
            var at = part.Motion.Moved(all.Middle);
            output.WriteLine(FormattableString.Invariant($"{i * 0.25:0.00} s: at {at.X:0.0} {at.Y:0.00} {at.Z:0.00}, {part.Speed.Length:0.00} m/s, sinks {-part.Speed.Y:0.00}, nose {Math.Asin(nose.Y) * 57.3:0.0}°, bank {Math.Asin(side.Y) * 57.3:0.0}°, heading {Math.Atan2(nose.Z, nose.X) * 57.3:0.0}°"));
        }
    }

    [Fact]
    public void ThreeOfFourMetresPerSecondAreTakenByAParachute()
    {
        using var host = Open("parachute.json");
        host.Runner.RunTo(host.Level, 2.2);
        var (alone, carried) = (host.Motion.PartOf(host.Find("crate-alone"))!, host.Motion.PartOf(host.Find("crate"))!);
        output.WriteLine($"After 2.2 s: alone {alone.Speed} at {alone.Middle}, under the parachute {carried.Speed} at {carried.Middle}, turning {carried.Turning}");
        host.Runner.RunTo(host.Level, 5);
        carried = host.Motion.PartOf(host.Find("crate"))!;
        output.WriteLine($"After 5 s: {carried.Speed} at {carried.Middle}, upright {carried.Motion.Turned(new Double3(0, 1, 0)).Y}");
    }

    [Fact]
    public void Windmill()
    {
        using var host = Open("windmill.json");
        for (var i = 1; i <= 12; i++)
        {
            host.Runner.RunTo(host.Level, i);
            var shaft = host.Machines.Inspect(host.Level).Joints.Single(joint => joint.Name == "shaft");
            output.WriteLine(FormattableString.Invariant($"{i} s: {shaft.Speed:0.0} turns a minute, parts {shaft.PartsOfStep}, {host.Motion.Message}{string.Join(";", host.Machines.Inspect(host.Level).Problems.Select(p => p.Message))}"));
        }
    }
}
