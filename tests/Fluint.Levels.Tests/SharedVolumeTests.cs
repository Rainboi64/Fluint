//
// SharedVolumeTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Levels.Tests;

/// <summary>Thousands of pairs of solids: what they share is the same as when it is calculated slowly, see <see cref="ColumnsOneByOne" />.</summary>
public class SharedVolumeTests(ITestOutputHelper output)
{
    // Of what the slow way itself is off: it takes corners as cut that are closer than 1e-10 m.
    private const double Margin = 1e-8;

    private static readonly string[] Forms =
    [
        """{"op": "create_box", "min": [-0.5, -0.5, -0.5], "max": [0.5, 0.5, 0.5]}""",
        """{"op": "create_box", "min": [-2, -0.05, -1], "max": [2, 0.05, 1]}""",
        """{"op": "create_cylinder", "min": [-0.4, -0.7, -0.4], "max": [0.4, 0.7, 0.4], "sides": 24}""",
        """{"op": "create_wedge", "min": [-0.6, -0.5, -0.4], "max": [0.6, 0.5, 0.4]}""",
        // A piston: hollow, with a groove.
        """{"op": "spin", "points": [[0,0.3,0], [0.4,0.3,0], [0.4,0.2,0], [0.35,0.2,0], [0.35,0.1,0], [0.4,0.1,0], [0.4,-0.5,0], [0.3,-0.5,0], [0.3,0.1,0], [0,0.15,0]], "from": [0,0,0], "to": [0,1,0], "steps": 24}""",
        // A ring that a pin fits into.
        """{"op": "spin", "points": [[0.4,-0.2,0], [0.7,-0.2,0], [0.7,0.2,0], [0.4,0.2,0]], "from": [0,0,0], "to": [0,1,0], "steps": 24}""",
        // The letter L.
        """{"op": "create_prism", "points": [[-0.5,-0.5,-0.3], [0.5,-0.5,-0.3], [0.5,-0.2,-0.3], [-0.2,-0.2,-0.3], [-0.2,0.6,-0.3], [-0.5,0.6,-0.3]], "by": [0,0,0.6]}"""
    ];

    public static TheoryData<int> Seeds => [.. Enumerable.Range(1, int.TryParse(Environment.GetEnvironmentVariable("FLUINT_PAIRS"), out var many) ? many : 8)];

    [Theory]
    [MemberData(nameof(Seeds))]
    public void ItIsTheSameAsColumnByColumn(int seed)
    {
        using var level = new Level();
        var solids = Make(level);
        var triangulator = level.Host.Packet.GetSingleton<ISolidTriangulator>();
        var random = new Random(seed);
        var (sharing, nothing, others, most) = (0, 0, 0, 0.0);
        for (var round = 0; round < 250; round++)
        {
            var (a, b) = (solids[random.Next(solids.Length)], solids[random.Next(solids.Length)]);
            var (first, second) = Places(random, round);
            var expected = ColumnsOneByOne.SharedVolume(triangulator, a, first, b, second);
            var found = level.Host.Queries.Compare(a, first, b, second).OverlapVolume!.Value;
            var text = $"seed {seed}, round {round}: {first} and {second}, {expected} m³ before and {found} now";
            Assert.True(Math.Abs(found - expected) <= 0.5e-6 + Margin, text);
            // One that is halfway between two millionths can go to either.
            others += found.Equals(Math.Round(expected, 6)) ? 0 : 1;
            most = Math.Max(most, Math.Abs(found - expected));
            (sharing, nothing) = found > 0 ? (sharing + 1, nothing) : (sharing, nothing + 1);
            Assert.True(Math.Abs(found - level.Host.Queries.Compare(b, second, a, first).OverlapVolume!.Value) < 1.01e-6, text);
        }

        output.WriteLine($"{sharing} pairs share something and {nothing} do not. {others} were rounded to the other side, the most is {most:0.0e0} m³.");
        Assert.True(sharing > 50 && nothing > 20, $"{sharing} and {nothing}");
        Assert.InRange(others, 0, 2);
    }

    internal static Solid[] Make(Level level)
    {
        return
        [
            .. Forms.Select((form, i) =>
            {
                level.Do(form.Insert(1, $"\"name\": \"form-{i}\", "));
                return level.Solid($"form-{i}");
            }),
            WithHoles(level)
        ];
    }

    // Anywhere, side by side so that they touch, one in the other on the same axis, and the same but turned only about the axis.
    internal static (Pose, Pose) Places(Random random, int round)
    {
        var turn = Pose.RotationFromDegrees(new Vector3(random.Next(360), random.Next(360), random.Next(360)));
        var straight = Pose.RotationFromDegrees(new Vector3(random.Next(4) * 90, random.Next(4) * 90, 0));
        var near = new Vector3(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f);
        var frame = new Pose(near * 10, turn);
        return (round % 5) switch
        {
            0 => (new Pose(near, turn), new Pose(-near, Pose.RotationFromDegrees(new Vector3(random.Next(360), random.Next(360), random.Next(360))))),
            1 => (Pose.Identity, new Pose(new Vector3(random.Next(-2, 3) * 0.5f, random.Next(-2, 3) * 0.5f, random.Next(-2, 3) * 0.5f), straight)),
            2 => (Pose.Identity, new Pose(new Vector3(0, random.Next(-4, 5) * 0.25f, 0), Pose.About(LevelAxis.Y, random.Next(24) * 15))),
            3 => (frame, frame.ToWorld(new Pose(new Vector3(0, near.Y, 0), Pose.About(LevelAxis.Y, random.Next(360))))),
            _ => (frame, frame.ToWorld(new Pose(new Vector3(random.Next(-2, 3) * 0.5f, random.Next(-2, 3) * 0.5f, 0), straight)))
        };
    }

    private static Solid WithHoles(Level level)
    {
        level.Do("""{"op": "create_box", "name": "block", "min": [-0.6, -0.6, -0.6], "max": [0.6, 0.6, 0.6]}""");
        level.Do("""{"op": "subtract", "objects": ["block"], "points": [[-0.4,-0.7,-0.4], [0.4,-0.7,-0.4], [0.4,-0.7,0.4], [-0.4,-0.7,0.4]], "by": [0,1.4,0], "corners": 24}""");
        return level.Solid("block");
    }
}
