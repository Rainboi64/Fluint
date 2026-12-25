//
// RandomEditTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Globalization;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>
///     Random edits, checked against what must always be true (a "property-based" test). The seeds are fixed, so a
///     failure can be repeated.
/// </summary>
public class RandomEditTests
{
    [Theory]
    [MemberData(nameof(Seeds))]
    public void SolidsStayClosedAndUndoReturnsToTheStart(int seed)
    {
        using var level = new Level();
        var random = new Random(seed);
        var start = level.State();
        var states = new List<string>();
        var done = new List<string>();
        for (var i = 0; i < 60; i++)
        {
            var names = level.Document.Objects().Where(entity => level.Document.KindOf(entity) == LevelObjectKind.Solid)
                .Select(level.Document.NameOf).ToList();
            var json = Next(random, names, level);
            var steps = level.Session.History.Undo.Count;
            var before = level.State();
            var result = level.Host.Editor.ExecuteJson(level.Session, json);
            if (!result.Ok)
            {
                // Being refused is fine, a crash is not.
                Assert.True(result.Error!.Code != "operation_failed", $"seed {seed}, step {i}: {json}\n{result.Error}");
                Assert.Equal(before, level.State());
                continue;
            }

            done.Add(json);
            if (level.Session.History.Undo.Count > steps)
            {
                states.Add(before);
            }

            foreach (var entity in level.Document.Objects())
            {
                if (!level.Document.TryGetSolid(entity, out var solid))
                {
                    continue;
                }

                var problems = level.Host.Queries.Validate(solid).Problems
                    .Where(problem => problem.Kind is SolidProblemKind.Open or SolidProblemKind.NonManifold or SolidProblemKind.InconsistentWinding or SolidProblemKind.InsideOut).ToList();
                Assert.True(problems.Count == 0, $"seed {seed}, step {i}, {level.Document.NameOf(entity)}: {string.Join("; ", problems)}\n{string.Join('\n', done.TakeLast(6))}");
                Assert.All(solid.Vertices, vertex => Assert.True(float.IsFinite(vertex.Position.X + vertex.Position.Y + vertex.Position.Z)));
            }
        }

        Assert.True(done.Count > 25, $"Only {done.Count} edits were possible.");
        var end = level.State();
        for (var i = states.Count - 1; i >= 0; i--)
        {
            level.Host.Editor.Undo(level.Session);
            Assert.Equal(states[i], level.State());
        }

        Assert.Equal(start, level.State());
        while (level.Session.History.Redo.Count > 0)
        {
            level.Host.Editor.Redo(level.Session);
        }

        Assert.Equal(end, level.State());
    }

    public static TheoryData<int> Seeds()
    {
        return [.. Enumerable.Range(1, int.Parse(Environment.GetEnvironmentVariable("FLUINT_RANDOM_SEEDS") ?? "40"))];
    }

    private static string Next(Random random, List<string> names, Level level)
    {
        if (names.Count < 3 || random.Next(6) == 0)
        {
            var box = $"\"min\": {Point(-6, 6)}, \"max\": {Point(-6, 6)}";
            return random.Next(6) switch
            {
                0 => $$"""{"op": "create_box", {{box}}}""",
                1 => $$"""{"op": "create_wedge", "rises": "{{Side()}}", {{box}}}""",
                2 => $$"""{"op": "create_stairs", "rises": "{{Side()}}", "steps": {{random.Next(1, 7)}}, {{box}}}""",
                3 => $$"""{"op": "create_cylinder", "sides": {{random.Next(3, 20)}}, {{box}}}""",
                4 => $$"""{"op": "create_arch", "segments": {{random.Next(2, 10)}}, "thickness": 0.3, {{box}}}""",
                _ => $$"""{"op": "create_room", {{box}}}"""
            };
        }

        var name = names[random.Next(names.Count)];
        var solid = level.Solid(name);
        var face = solid.Faces[random.Next(solid.Faces.Length)].Id;
        return random.Next(18) switch
        {
            0 => $$"""{"op": "translate", "objects": ["{{name}}"], "by": {{Point(-3, 3)}}}""",
            1 => $$"""{"op": "rotate", "objects": ["{{name}}"], "axis": "{{"xyz"[random.Next(3)]}}", "degrees": {{(random.Next(2) == 0 ? 90 * random.Next(-3, 4) : random.Next(-180, 180))}}}""",
            2 => $$"""{"op": "scale", "objects": ["{{name}}"], "factor": [{{Number(-2, 2)}}, {{Number(0.5, 2)}}, {{Number(0.5, 2)}}]}""",
            3 => $$"""{"op": "duplicate", "objects": ["{{name}}"], "offset": {{Point(-3, 3)}}}""",
            4 => $$"""{"op": "delete", "objects": ["{{name}}"]}""",
            5 => $$"""{"op": "extrude_faces", "object": "{{name}}", "faces": {{face}}, "distance": {{Number(-1, 1)}}}""",
            6 => $$"""{"op": "inset_faces", "object": "{{name}}", "faces": {{face}}, "distance": {{Number(0.01, 0.4)}}}""",
            7 or 8 => $$"""{"op": "clip", "objects": ["{{name}}"], "point": {{Center(level, name)}}, "normal": {{Point(-1, 1)}}, "keep": "{{(random.Next(3) == 0 ? "front" : "both")}}"}""",
            9 or 10 => $$"""{"op": "subtract", "min": {{Point(-4, 0)}}, "max": {{Point(0, 4)}}}""",
            11 => $$"""{"op": "move_elements", "object": "{{name}}", "faces": {{face}}, "by": {{Point(-0.2, 0.2)}}}""",
            12 => $$"""{"op": "flip", "objects": ["{{name}}"]}""",
            13 => $$"""{"op": "triangulate_faces", "object": "{{name}}", "faces": {{(random.Next(2) == 0 ? "\"all\"" : face)}}}""",
            14 => $$"""{"op": "rotate_elements", "object": "{{name}}", "faces": {{face}}, "axis": "{{"xyz"[random.Next(3)]}}", "degrees": {{Number(-40, 40)}}}""",
            15 => $$"""{"op": "scale_elements", "object": "{{name}}", "faces": {{face}}, "factor": [{{Number(-1, 2)}}, {{Number(0, 2)}}, {{Number(0.5, 2)}}]}""",
            16 => $$"""{"op": "round_edges", "object": "{{name}}", "size": {{Number(0.05, 1)}}, "steps": {{random.Next(1, 5)}}{{(random.Next(3) == 0 ? "" : $", \"faces\": {face}")}}}""",
            _ => $$"""{"op": "set_material", "objects": ["{{name}}"], "faces": {{face}}, "material": "m{{random.Next(5)}}"}"""
        };

        string Side()
        {
            return new[] { "north", "south", "east", "west" }[random.Next(4)];
        }

        string Number(double from, double to)
        {
            // Mostly round numbers, as in real levels: coincidences are where geometry code breaks.
            var value = from + random.NextDouble() * (to - from);
            return (random.Next(3) == 0 ? value : Math.Round(value * 2) / 2).ToString("0.######", CultureInfo.InvariantCulture);
        }

        string Point(double from, double to)
        {
            return $"[{Number(from, to)}, {Number(from, to)}, {Number(from, to)}]";
        }
    }

    private static string Center(Level level, string name)
    {
        var center = level.Info(name).Bounds!.Value.Center;
        return string.Create(CultureInfo.InvariantCulture, $"[{center.X}, {center.Y}, {center.Z}]");
    }
}
