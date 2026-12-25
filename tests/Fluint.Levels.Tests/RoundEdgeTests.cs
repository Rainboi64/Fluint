//
// RoundEdgeTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>Round and bevelled edges: single ones, chains, corners of every kind, and sizes that do not fit.</summary>
public class RoundEdgeTests
{
    private const string Box = """{"op": "create_box", "name": "a", "min": [0,0,0], "max": [2,2,2], "material": "stone"}""";

    private static Level With(string json)
    {
        var level = new Level();
        level.Do(json);
        return level;
    }

    private static Level WithPillar()
    {
        var level = With("""[{"op": "create_box", "name": "a", "min": [0,0,0], "max": [4,1,4]}, {"op": "inset_faces", "object": "a", "faces": "up", "distance": 1.5}]""");
        var top = level.Info("a").Faces!.Single(face => face.Side == LevelDirection.Up && Math.Abs(face.Area - 1) < 1e-3).Id;
        level.Do($$"""{"op": "extrude_faces", "object": "a", "faces": {{top}}, "distance": 2}""");
        return level;
    }

    private static string Edges(Level level, Func<Double3, Double3, bool> isWanted)
    {
        var solid = level.Solid("a");
        var pose = level.Document.PoseOf(level.Document.FindByName("a").Single());
        var edges = solid.Topology.Edges.Where(edge => isWanted(pose.ToWorld(solid.Position(edge.A)), pose.ToWorld(solid.Position(edge.B)))).ToList();
        Assert.NotEmpty(edges);
        return LevelJson.Serialize(edges);
    }

    // Closed, facing outwards, and flat enough to be cut.
    private static SolidReport IsSound(Level level, string name = "a")
    {
        var report = level.Check(name);
        Assert.True(report.Problems.IsEmpty, string.Join("; ", report.Problems));
        Assert.True(report.IsClosed);
        Assert.True(report.IsPlanar);
        return report;
    }

    // What a square edge loses per metre: the corner without the piece of the circle that is left.
    private static double Lost(double size, int steps)
    {
        return size * size * (1 - steps / 2.0 * Math.Sin(Math.PI / 2 / steps));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(32)]
    public void OneEdgeIsCutOffByTheFacesAtItsEnds(int steps)
    {
        using var level = With(Box);
        var edge = Edges(level, (a, b) => a.X == 2 && b.X == 2 && a.Y == 2 && b.Y == 2);
        level.Do($$"""{"op": "round_edges", "object": "a", "edges": {{edge}}, "size": 0.5, "steps": {{steps}}}""");
        Assert.Equal(8 - 2 * Lost(0.5, steps), IsSound(level).Volume!.Value, 4);
        Assert.Equal(6 + steps, level.Solid("a").Faces.Length);
        Assert.All(level.Solid("a").Faces, face => Assert.Equal("stone", face.Material));
        Assert.Equal(steps == 1 ? 0 : steps, level.Solid("a").Faces.Count(face => face.Smooth != 0));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(7)]
    [InlineData(16)]
    public void AllEdgesOfABoxBecomeStripsAndPartsOfABall(int steps)
    {
        using var level = With(Box);
        level.Do($$"""{"op": "round_edges", "object": "a", "size": 0.5, "steps": {{steps}}}""");
        IsSound(level);
        var solid = level.Solid("a");
        foreach (var vertex in solid.Vertices)
        {
            // From the box inside, every corner of the surface is as far away as the size.
            var at = (Double3)vertex.Position;
            Double3 inside = new(Math.Clamp(at.X, -0.5, 0.5), Math.Clamp(at.Y, -0.5, 0.5), Math.Clamp(at.Z, -0.5, 0.5));
            Assert.Equal(0.5, (at - inside).Length, 4);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    [InlineData(9)]
    public void WhatDoesNotFitGetsTheLargestSize_AndAWholeCubeBecomesABall(int steps)
    {
        using var level = With(Box);
        var result = level.Do($$"""{"op": "round_edges", "object": "a", "size": 7, "steps": {{steps}}}""");
        Assert.Contains("1 m is the largest", Assert.Single(result.Warnings));
        IsSound(level);
        Assert.All(level.Solid("a").Vertices, vertex => Assert.Equal(1, vertex.Position.Length(), 3));
    }

    [Theory]
    [InlineData(-0.9, 1.6, -0.5)]
    [InlineData(0.1, 0.7, 12.3)]
    [InlineData(-101.7, 33.1, 0.3)]
    public void HalfOfTheWidthAlwaysFits_WhereverTheBlockIs(double x, double y, double z)
    {
        using var level = With(FormattableString.Invariant($$"""{"op": "create_box", "name": "a", "min": [{{x}},{{y}},{{z}}], "max": [{{x + 1}},{{y + 1}},{{z + 1}}]}"""));
        var result = level.Do("""{"op": "round_edges", "object": "a", "size": 0.5, "steps": 6}""");
        Assert.Empty(result.Warnings);
        IsSound(level);
        Assert.All(level.Solid("a").Vertices, vertex => Assert.Equal(0.5, vertex.Position.Length(), 3));
    }

    [Fact]
    public void ALongBlockCanBecomeAPill()
    {
        using var level = With("""{"op": "create_box", "name": "a", "min": [0,0,0], "max": [1,1,4]}""");
        level.Do("""{"op": "round_edges", "object": "a", "size": 0.5, "steps": 8}""");
        var volume = IsSound(level).Volume!.Value;
        Assert.InRange(volume, 0.95 * (Math.PI / 4 * 3 + Math.PI / 6), Math.PI / 4 * 3 + Math.PI / 6);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void ARimMeetsInMitres(int steps)
    {
        using var level = With(Box);
        level.Do($$"""{"op": "round_edges", "object": "a", "faces": "up", "size": 0.5, "steps": {{steps}}}""");
        IsSound(level);
        Assert.Equal(6 + 4 * steps, level.Solid("a").Faces.Length);
        Assert.Contains(level.Info("a").Faces!, face => face.Side == LevelDirection.Up && Math.Abs(face.Area - 1) < 1e-3);

        // Seen from the side a mitre is an edge, also in the shading.
        if (steps > 1)
        {
            var solid = level.Solid("a");
            var shading = SolidShading.Of(solid)!;
            var strips = solid.Faces.Where(face => face.Smooth != 0).GroupBy(face => face.Smooth).ToList();
            Assert.True(strips.Count >= 2);
            Assert.True(solid.Topology.Edges.Count(edge => !shading.IsSoft(edge)) >= 8);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(5)]
    public void InnerEdgesAreFilledUp(int steps)
    {
        using var level = WithPillar();
        var foot = Edges(level, (a, b) => a.Y == 1 && b.Y == 1 && Math.Abs(a.X - 2) < 0.6 && Math.Abs(b.X - 2) < 0.6 && Math.Abs(a.Z - 2) < 0.6 && Math.Abs(b.Z - 2) < 0.6);
        var before = IsSound(level).Volume!.Value;
        level.Do($$"""{"op": "round_edges", "object": "a", "edges": {{foot}}, "size": 0.5, "steps": {{steps}}}""");
        Assert.True(IsSound(level).Volume > before + 4 * Lost(0.5, steps));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(8)]
    public void EverythingAtOnce_WithInnerAndOuterEdgesAtOneCorner(int steps)
    {
        using var level = WithPillar();
        level.Do($$"""{"op": "round_edges", "object": "a", "size": 0.2, "steps": {{steps}}}""");
        IsSound(level);

        // The foot of the round edge of the pillar turns around it in twice the size.
        var pose = level.Document.PoseOf(level.Document.FindByName("a").Single());
        var solid = level.Solid("a");
        var foot = solid.Vertices.Select(vertex => pose.ToWorld(vertex.Position)).Where(at => Math.Abs(at.Y - 1) < 1e-4 && at.X is > 2.2999 and < 3.3 && at.Z is > 2.2999 and < 3.3).ToList();
        Assert.Equal(steps + 1, foot.Count);
        Assert.All(foot, at => Assert.Equal(0.4, Math.Sqrt((at.X - 2.3) * (at.X - 2.3) + (at.Z - 2.3) * (at.Z - 2.3)), 3));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(8)]
    [InlineData(32)]
    [InlineData(128)]
    public void TheEndsOfRoundBodies(int sides)
    {
        using var level = With($$"""{"op": "create_cylinder", "name": "a", "min": [0,0,0], "max": [4,2,4], "sides": {{sides}}}""");
        level.Do("""{"op": "round_edges", "object": "a", "faces": ["up", "down"], "size": 0.3, "steps": 3}""");
        IsSound(level);
        if (sides >= 32)
        {
            // All around it is one surface.
            Assert.Single(level.Solid("a").Faces.Where(face => face.Smooth != 0).Select(face => face.Smooth).Distinct());
        }
    }

    [Fact]
    public void AllEdgesOfARoundBody_AlsoTheNearlyFlatOnes()
    {
        using var level = With("""{"op": "create_cylinder", "name": "a", "min": [0,0,0], "max": [4,2,4], "sides": 16}""");
        level.Do("""{"op": "round_edges", "object": "a", "size": 0.4, "steps": 3}""");
        IsSound(level);
    }

    [Fact]
    public void OneEdgeInAChainStopsAtASmallWall()
    {
        using var level = With("""{"op": "create_cylinder", "name": "a", "min": [0,0,0], "max": [4,2,4], "sides": 24}""");
        var solid = level.Solid("a");
        var edge = solid.Topology.Edges.First(edge => solid.Position(edge.A).Y > 0.9f && solid.Position(edge.B).Y > 0.9f);
        level.Do($$"""{"op": "round_edges", "object": "a", "edges": [[{{edge.A}}, {{edge.B}}]], "size": 0.2, "steps": 4}""");
        IsSound(level);
        Assert.Equal(26 + 4 + 2, level.Solid("a").Faces.Length);
    }

    [Theory]
    [InlineData("""{"op": "create_wedge", "name": "a", "min": [0,0,0], "max": [2,1,3]}""")]
    [InlineData("""{"op": "create_cylinder", "name": "a", "min": [0,0,0], "max": [2,2,2], "sides": 5}""")]
    [InlineData("""{"op": "create_prism", "name": "a", "points": [[0,0,0],[0,0,4],[2,0,4],[2,0,2],[4,0,2],[4,0,0]], "by": [0,1,0]}""")]
    [InlineData("""[{"op": "create_box", "name": "a", "min": [0,0,0], "max": [4,3,0.5]}, {"op": "subtract", "objects": ["a"], "min": [1,1,-1], "max": [2,2,1]}]""")]
    [InlineData("""[{"op": "create_box", "name": "a", "min": [0,0,0], "max": [4,3,0.5]}, {"op": "subtract", "objects": ["a"], "min": [1,-1,-1], "max": [2,2,1]}]""")]
    [InlineData("""[{"op": "create_box", "name": "a", "min": [0,0,0], "max": [2,2,2]}, {"op": "scale_elements", "object": "a", "faces": "up", "factor": [0.3, 1, 0.3]}]""")]
    [InlineData("""[{"op": "create_box", "name": "a", "min": [0,0,0], "max": [2,2,2]}, {"op": "move_elements", "object": "a", "faces": "up", "by": [1.5, 0, 0.75]}]""")]
    [InlineData("""[{"op": "create_box", "name": "a", "min": [0,0,0], "max": [2,2,2]}, {"op": "rotate", "objects": ["a"], "axis": "x", "degrees": 33}]""")]
    public void AllEdgesOfOtherShapes_WithEverySizeUpToTheLargest(string shape)
    {
        foreach (var steps in (int[])[1, 2, 5])
        {
            using var level = With(shape);
            var rounder = level.Host.Packet.GetSingleton<ISolidRounder>();
            var solid = level.Solid("a");
            var largest = rounder.Largest(solid, solid.Topology.Edges);
            Assert.True(largest > 0.02, $"{largest}");
            foreach (var part in (double[])[0.05, 0.5, 0.97, 1])
            {
                var result = rounder.Round(solid, solid.Topology.Edges, largest * part, steps);
                Assert.Equal(largest * part, result.Size, 6);
                var report = level.Host.Queries.Validate(result.Solid);
                Assert.True(report.IsClosed && report.IsPlanar && report.Problems.IsEmpty, $"{steps} steps, {part} of {largest}: {report.IsPlanar} {string.Join("; ", report.Problems)}");
            }
        }
    }

    // Every choice of edges, so that every kind of corner comes up.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void AnyEdgesOfAnyShape(int seed)
    {
        string[] shapes =
        [
            Box,
            """[{"op": "create_box", "name": "a", "min": [0,0,0], "max": [3,1,2]}, {"op": "inset_faces", "object": "a", "faces": ["up", "east"], "distance": 0.3}]""",
            """{"op": "create_cylinder", "name": "a", "min": [0,0,0], "max": [3,1,3], "sides": 7}""",
            """{"op": "create_prism", "name": "a", "points": [[0,0,0],[0,0,4],[2,0,4],[2,0,2],[4,0,2],[4,0,0]], "by": [0,1,0]}""",
            """[{"op": "create_box", "name": "a", "min": [0,0,0], "max": [4,3,1]}, {"op": "subtract", "objects": ["a"], "min": [1,1,-1], "max": [2,2,2]}]""",
            """[{"op": "create_box", "name": "a", "min": [0,0,0], "max": [4,1,4]}, {"op": "inset_faces", "object": "a", "faces": "up", "distance": 1}]""",
            """[{"op": "create_box", "name": "a", "min": [0,0,0], "max": [4,1,4]}, {"op": "extrude_faces", "object": "a", "faces": ["up", "east"], "distance": 1}]"""
        ];
        var random = new Random(seed);
        var levels = shapes.Select(With).ToList();
        levels.Add(WithPillar());
        for (var i = 0; i < 60; i++)
        {
            var level = levels[i % levels.Count];
            var rounder = level.Host.Packet.GetSingleton<ISolidRounder>();
            var solid = level.Solid("a");
            var edges = solid.Topology.Edges.Where(_ => random.Next(3) == 0).ToList();
            var steps = random.Next(1, 6);
            var size = 0.02 + random.NextDouble() * 0.6;
            var what = $"seed {seed}, {i}: {string.Join(' ', edges)}, {size}, {steps}";
            try
            {
                var result = rounder.Round(solid, edges, size, steps);
                var report = level.Host.Queries.Validate(result.Solid);
                Assert.True(report.IsClosed && report.IsPlanar && report.Problems.IsEmpty, $"{what} -> {result.Size}: {report.IsPlanar} {string.Join("; ", report.Problems)}");
            }
            catch (LevelEditException exception)
            {
                Assert.True(exception.Code == "flat_edge", $"{what}: {exception.Message}");
            }
        }

        levels.ForEach(level => level.Dispose());
    }

    [Fact]
    public void FacesKeepTheirIdsMaterialsAndImages_AndUndoIsOneStep()
    {
        using var level = With(Box);
        level.Do("""{"op": "set_material", "objects": ["a"], "faces": "up", "material": "wood"}""");
        var (before, solid, steps) = (level.State(), level.Solid("a"), level.Session.History.Undo.Count);
        level.Do("""{"op": "round_edges", "object": "a", "size": 0.3, "material": "brass"}""");
        var after = level.Solid("a");
        foreach (var face in solid.Faces)
        {
            Assert.Equal((face.Material, face.Mapping, 0), (after.Face(face.Id).Material, after.Face(face.Id).Mapping, after.Face(face.Id).Smooth));
        }

        Assert.All(after.Faces.Where(face => solid.Faces.All(old => old.Id != face.Id)), face => Assert.Equal("brass", face.Material));
        Assert.Equal(steps + 1, level.Session.History.Undo.Count);
        level.Host.Editor.Undo(level.Session);
        Assert.Equal(before, level.State());
    }

    [Fact]
    public void ItSaysWhyNot()
    {
        using var level = With(Box);
        Assert.Equal("out_of_range", level.Fail("""{"op": "round_edges", "object": "a", "size": 0}""").Code);
        Assert.Equal("out_of_range", level.Fail("""{"op": "round_edges", "object": "a", "size": 0.1, "steps": 33}""").Code);
        Assert.Equal("out_of_range", level.Fail("""{"op": "round_edges", "object": "a", "size": 0.1, "steps": 0}""").Code);
        Assert.Equal("too_many_steps", level.Fail("""{"op": "round_edges", "object": "a", "size": 0.002, "steps": 32}""").Code);
        level.Fail("""{"op": "round_edges", "object": "a", "edges": [[0, 99]], "size": 0.1}""");
        level.Do("""{"op": "triangulate_faces", "object": "a", "faces": "up"}""");
        var flat = Edges(level, (a, b) => a.Y == 2 && b.Y == 2 && a.X != b.X && a.Z != b.Z);
        Assert.Equal("flat_edge", level.Fail($$"""{"op": "round_edges", "object": "a", "edges": {{flat}}, "size": 0.1}""").Code);
        level.Do("""{"op": "delete_faces", "object": "a", "faces": "east"}""");
        Assert.Equal("open_edge", level.Fail("""{"op": "round_edges", "object": "a", "size": 0.1}""").Code);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    public void WhatIsRoundCanBeWorkedOnFurther(int steps)
    {
        using var level = With("""{"op": "create_box", "name": "a", "min": [0,0,0], "max": [4,2,4]}""");
        level.Do($$"""{"op": "round_edges", "object": "a", "size": 0.5, "steps": {{steps}}}""");
        level.Do("""{"op": "subtract", "objects": ["a"], "min": [3, 1, 3], "max": [5, 3, 5]}""");
        IsSound(level);
        level.Do("""{"op": "subtract", "objects": ["a"], "min": [1, -1, 1], "max": [2, 3, 2]}""");
        IsSound(level);
        var top = level.Info("a").Faces!.Where(face => face.Side == LevelDirection.Up).MaxBy(face => face.Area)!.Id;
        level.Do($$"""{"op": "extrude_faces", "object": "a", "faces": {{top}}, "distance": 0.4}""");
        IsSound(level);
        level.Do($$"""{"op": "round_edges", "object": "a", "faces": {{top}}, "size": 0.1, "steps": {{steps}}}""");
        IsSound(level);
        level.Do("""{"op": "clip", "objects": ["a"], "point": [2, 1, 2], "normal": [1, 0.3, 0.2], "keep": "both"}""");
        Assert.Equal(steps > 1, level.Solid("a").Faces.Any(face => face.Smooth != 0));
        IsSound(level);
    }

    [Fact]
    public void ARoundEdgeGoesOnIntoTheFacesBesideIt()
    {
        using var level = With(Box);
        level.Do("""{"op": "round_edges", "object": "a", "size": 1, "steps": 8}""");
        var ball = level.Solid("a");
        var shading = SolidShading.Of(ball)!;
        Assert.All(ball.Topology.Edges, edge => Assert.True(shading.IsSoft(edge)));
        Assert.All(ball.Faces, face =>
        {
            foreach (var (corner, normal) in ball.Corners(face).Zip(shading.NormalsOf(face)!.Value))
            {
                Assert.True(Double3.Dot(corner.Normalized(), normal) > 0.99);
            }
        });

        level.Host.Editor.Undo(level.Session);
        Assert.Null(SolidShading.Of(level.Solid("a")));
        level.Do("""{"op": "round_edges", "object": "a", "faces": "up", "size": 0.5}""");
        var solid = level.Solid("a");
        shading = SolidShading.Of(solid)!;
        foreach (var face in solid.Faces.Where(face => face.Smooth != 0))
        {
            foreach (var (corner, normal) in solid.Corners(face).Zip(shading.NormalsOf(face)!.Value))
            {
                if (Math.Abs(corner.Y - 1) < 1e-4)
                {
                    Assert.Equal(1, normal.Y, 5); // As the top, so that nobody sees where that ends.
                }
                else if (Math.Abs(corner.Y - 0.5) < 1e-4)
                {
                    Assert.Equal(0, normal.Y, 5);
                }
            }
        }

        // It is written into the file, and only where something is round.
        var text = LevelJson.Serialize(solid);
        Assert.Contains("\"smooth\"", text);
        Assert.Equal(text, LevelJson.Serialize(LevelJson.Deserialize<Solid>(text)));
        Assert.DoesNotContain("smooth", LevelJson.Serialize(With(Box).Solid("a")));
    }

    [Fact]
    public void ExportedNormalsAreRoundToo()
    {
        using var level = With(Box);
        Assert.Equal(6, Normals());
        level.Do("""{"op": "round_edges", "object": "a", "faces": "up", "size": 0.5, "steps": 4}""");
        Assert.True(Normals() > 6 + 4 * 4);

        int Normals()
        {
            var file = level.Host.Export.Export(level.Document, "obj").Files.First(file => file.Name.EndsWith(".obj", StringComparison.Ordinal));
            return System.Text.Encoding.UTF8.GetString([.. file.Content]).Split('\n').Count(line => line.StartsWith("vn ", StringComparison.Ordinal));
        }
    }
}
