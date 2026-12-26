//
// PlaneTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.IO;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Scripts.Tests;

/// <summary>The sample samples/air/plane.json: blocks, a motor and a tail that a script moves. That it flies comes from its shape alone.</summary>
public sealed class PlaneTests(ITestOutputHelper output) : IDisposable
{
    private readonly ScriptHost _host = new();

    private LevelDocument Level => _host.Level;

    public void Dispose()
    {
        _host.Dispose();
    }

    private void Open()
    {
        var samples = Path.Combine(AppContext.BaseDirectory, "samples", "air");
        foreach (var folder in new[] { "materials", "scripts" })
        {
            foreach (var file in Directory.GetFiles(Path.Combine(samples, folder)))
            {
                _host.Write($"{folder}/{Path.GetFileName(file)}", File.ReadAllText(file));
            }
        }

        _host.Do(File.ReadAllText(Path.Combine(samples, "plane.json")));
    }

    private MovingPart At(double seconds)
    {
        _host.Packet.GetSingleton<ILevelRunner>().RunTo(Level, seconds);
        Assert.Null(Level.Motion.Message);
        var part = Level.Motion.PartOf(Assert.Single(Level.FindByName("body")))!;
        output.WriteLine(FormattableString.Invariant($"{seconds:0} s: {part.Middle.X:0.0} {part.Middle.Y:0.00} {part.Middle.Z:0.0}, {part.Speed.Length:0.0} m/s"));
        return part;
    }

    [Fact]
    public void ItTakesOffAndStaysAtItsHeight()
    {
        Open();
        Assert.Empty(_host.Packet.GetSingleton<IMachines>().Inspect(Level).Problems);
        // At first it only rolls.
        Assert.InRange(At(4).Middle.Y, 0.4, 0.6);
        Assert.InRange(At(10).Middle.Y, 5, 10);
        foreach (var seconds in new[] { 16, 18, 20 })
        {
            Assert.InRange(At(seconds).Middle.Y, 10, 14);
        }
    }

    [Fact]
    public void WithoutAirItNeverLeavesTheGround()
    {
        Open();
        _host.Do("""{"op": "set_air", "air": false}""");
        Assert.InRange(At(4).Speed.Length, 0, 0.1);
    }

    [Fact]
    public void WithAShortWingItStaysOnTheGround()
    {
        Open();
        _host.Do("""{"op": "scale", "objects": ["wing-left", "wing-right"], "factor": [1, 1, 0.35], "pivot": [0, 0.5, 0]}""");
        Assert.InRange(At(9).Middle.Y, 0.3, 0.9);
    }
}
