//
// CombineRandomTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Globalization;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>Random solids are joined, compared and cut with each other. Points say whether the result is what it should be.</summary>
public class CombineRandomTests
{
    private const string Join = """{"op": "join", "objects": ["a", "b"]}""";
    private const string Overlap = """{"op": "overlap", "objects": ["a", "b"]}""";
    private const string Subtract = """{"op": "subtract", "objects": ["a"], "with": ["b"]}""";

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomSolidsAreExactlyWhatTheyShouldBe(int seed)
    {
        var random = new Random(seed);
        var (done, refused) = (0, new List<string>());
        for (var round = 0; round < 12; round++)
        {
            using var level = new Level();
            string[] steps = [Shape("a"), .. Turn("a"), Shape("b"), .. Turn("b")];
            foreach (var step in steps)
            {
                level.Do(step);
            }

            var parts = ((string[])["a", "b"]).Select(name => (Solid: level.Solid(name), Pose: level.Document.PoseOf(Assert.Single(level.Document.FindByName(name))))).ToArray();
            foreach (var operation in (string[])[Join, Overlap, Subtract])
            {
                var result = level.Host.Editor.ExecuteJson(level.Session, operation);
                var text = $"seed {seed}\n{string.Join('\n', steps)}\n{operation}\n{result.Error}";
                if (!result.Ok)
                {
                    Assert.True(result.Error!.Code is "cannot_cut" or "cannot_join" or "cannot_overlap" or "misses" or "apart", text);
                    if (result.Error.Code.StartsWith("cannot", StringComparison.Ordinal))
                    {
                        refused.Add(text);
                    }

                    continue;
                }

                done++;
                var solids = level.Document.Objects().Select(entity =>
                {
                    Assert.True(level.Document.TryGetSolid(entity, out var solid));
                    var problems = level.Host.Queries.Validate(solid).Problems;
                    Assert.True(problems.IsEmpty, $"{text}\n{string.Join("; ", problems)}");
                    return (Solid: solid, Pose: level.Document.PoseOf(entity));
                }).ToList();
                for (var sample = 0; sample < 80; sample++)
                {
                    var point = new Double3(random.NextDouble() * 6 - 3, random.NextDouble() * 6 - 3, random.NextDouble() * 6 - 3);
                    var (inA, inB) = (Holds(parts[0]), Holds(parts[1]));
                    var expected = operation == Join ? inA || inB : operation == Overlap ? inA && inB : inA && !inB;
                    Assert.True(expected == solids.Exists(Holds), $"{text}\n{point.X} {point.Y} {point.Z}");

                    bool Holds((Solid Solid, Pose Pose) part)
                    {
                        return part.Solid.Contains(part.Pose.ToLocal(point));
                    }
                }

                level.Host.Editor.Undo(level.Session);
            }
        }

        Assert.True(done >= 14 && refused.Count <= 3, $"{done} done, refused:\n{string.Join("\n\n", refused)}");
        return;

        string Shape(string name)
        {
            var box = $"\"name\": \"{name}\", \"min\": {Point(-2.5, 0)}, \"max\": {Point(0.5, 2.5)}";
            var side = new[] { "north", "south", "east", "west" }[random.Next(4)];
            return random.Next(6) switch
            {
                0 or 1 => $$"""{"op": "create_box", {{box}}}""",
                2 => $$"""{"op": "create_wedge", "rises": "{{side}}", {{box}}}""",
                3 => $$"""{"op": "create_stairs", "rises": "{{side}}", "steps": {{random.Next(2, 6)}}, {{box}}}""",
                4 => $$"""{"op": "create_cylinder", "axis": "{{"xyz"[random.Next(3)]}}", "sides": {{(random.Next(4) == 0 ? 128 : random.Next(3, 24))}}, {{box}}}""",
                _ => $$"""{"op": "create_arch", "segments": {{random.Next(3, 16)}}, "thickness": 0.25, {{box}}}"""
            };
        }

        IEnumerable<string> Turn(string name)
        {
            for (var i = random.Next(3); i > 0; i--)
            {
                yield return $$"""{"op": "rotate", "objects": ["{{name}}"], "axis": "{{"xyz"[random.Next(3)]}}", "degrees": {{(random.Next(2) == 0 ? 45 * random.Next(-3, 4) : random.Next(-180, 180))}}}""";
            }
        }

        // Mostly round numbers: coincidences are where geometry breaks.
        string Point(double from, double to)
        {
            return $"[{Number()}, {Number()}, {Number()}]";

            string Number()
            {
                var value = from + random.NextDouble() * (to - from);
                return (random.Next(3) == 0 ? value : Math.Round(value * 2) / 2).ToString("0.####", CultureInfo.InvariantCulture);
            }
        }
    }

    public static TheoryData<int> Seeds()
    {
        return RandomEditTests.Seeds();
    }
}
