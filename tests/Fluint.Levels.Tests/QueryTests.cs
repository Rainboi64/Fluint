//
// QueryTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Levels.Tests;

public class QueryTests
{
    [Fact]
    public void ARayReportsWhatItHitsInOrder()
    {
        using var level = new Level();
        level.Do("""[{"op": "create_box", "name": "near", "min": [2,0,0], "max": [3,1,1]}, {"op": "create_box", "name": "far", "min": [6,0,0], "max": [7,1,1]}, {"op": "rotate", "objects": ["far"], "degrees": 180}]""");
        var hits = level.Host.Queries.Raycast(level.Document, new Vector3(0, 0.5f, 0.5f), new Vector3(10, 0, 0));
        Assert.Equal(["near", "far"], hits.Select(hit => hit.Name));
        Assert.Equal((2.0, 6.0), (Math.Round(hits[0].Distance, 4), Math.Round(hits[1].Distance, 4)));
        Assert.All(hits, hit => Assert.Equal(LevelDirection.West, hit.Side));
        Assert.Single(level.Host.Queries.Raycast(level.Document, new Vector3(0, 0.5f, 0.5f), new Vector3(1, 0, 0), 4));
        Assert.Throws<LevelEditException>(() => level.Host.Queries.Raycast(level.Document, Vector3.Zero, Vector3.Zero));
    }

    [Fact]
    public void ABoxFindsWhatIsInItOrReachesIn()
    {
        using var level = new Level();
        level.Do("""[{"op": "create_box", "name": "in", "min": [1,1,1], "max": [2,2,2]}, {"op": "create_box", "name": "partly", "min": [3,0,0], "max": [9,1,1]}, {"op": "create_box", "name": "out", "min": [20,0,0], "max": [21,1,1]}, {"op": "create_entity", "name": "point", "class": "x", "position": [0.5, 0.5, 0.5]}]""");
        var box = new LevelBounds(Vector3.Zero, new Vector3(4, 4, 4));
        Assert.Equal(["in", "partly", "point"], Names(false));
        Assert.Equal(["in", "point"], Names(true));

        IEnumerable<string> Names(bool whole)
        {
            return level.Host.Queries.InBox(level.Document, box, whole).Select(level.Document.NameOf).Order();
        }
    }

    [Theory]
    [InlineData("[3,0,0]", "[4,1,1]", SolidRelation.Apart, 1, 0)]
    [InlineData("[2,0,0]", "[4,1,1]", SolidRelation.Touching, 0, 0)]
    [InlineData("[1.5,0.5,0]", "[4,3,0.5]", SolidRelation.Overlapping, 0, 0.375)]
    [InlineData("[0.5,0.5,0.5]", "[1,1,1]", SolidRelation.Overlapping, 0, 0.125)]
    [InlineData("[5,4,0]", "[6,5,1]", SolidRelation.Apart, 3.605551, 0)]
    public void SolidsAreApartTouchingOrOverlapping(string min, string max, SolidRelation relation, double gap, double volume)
    {
        using var level = new Level();
        level.Do($$"""[{"op": "create_box", "name": "a", "min": [0,0,0], "max": [2,2,1]}, {"op": "create_box", "name": "b", "min": {{min}}, "max": {{max}}}]""");
        foreach (var (first, second) in new[] { ("a", "b"), ("b", "a") })
        {
            var info = level.Host.Queries.Compare(level.Document, level.Document.FindByName(first)[0], level.Document.FindByName(second)[0]);
            Assert.Equal(relation, info.Relation);
            Assert.Equal(gap, info.Gap, 3);
            if (relation == SolidRelation.Overlapping)
            {
                Assert.Equal(volume, info.OverlapVolume!.Value, 4);
            }
        }
    }

    [Fact]
    public void OverlapsOfConcaveAndTurnedSolidsAreMeasured()
    {
        using var level = new Level();
        level.Do("""[{"op": "create_arch", "name": "arch", "min": [0,0,0], "max": [4,3,1], "thickness": 0.5}, {"op": "create_box", "name": "inside", "min": [1,0,0.2], "max": [3,1,0.8]}, {"op": "create_cylinder", "name": "pin", "min": [1,-1,0.4], "max": [1.2,5,0.6]}]""");
        // The box's bounds are inside the arch's, but it stands in the opening.
        Assert.Equal(SolidRelation.Apart, Compare("arch", "inside").Relation);
        // From the box's corner to the straight piece between 15° and 30° of the inner curve, worked out by hand.
        Assert.InRange(Compare("arch", "inside").Gap, 0.3504, 0.3506);
        Assert.Equal(SolidRelation.Overlapping, Compare("arch", "pin").Relation);

        // The part of the pin that is in the arch, measured a second way: by cutting it out.
        var before = level.Check("pin").Volume!.Value;
        level.Do("""[{"op": "create_box", "name": "cube", "min": [0.9, 1, 0.3], "max": [1.3, 2, 0.7]}, {"op": "rotate", "objects": ["cube"], "degrees": 45}]""");
        Assert.Equal(before / 6, Compare("cube", "pin").OverlapVolume!.Value, 3);

        SolidRelationInfo Compare(string a, string b)
        {
            return level.Host.Queries.Compare(level.Document, level.Document.FindByName(a)[0], level.Document.FindByName(b)[0]);
        }
    }

    [Fact]
    public void TheDescriptionIsJsonThatCanBeReadOnItsOwn()
    {
        using var level = new Level();
        level.Do("""{"op": "create_room", "name": "room", "min": [0,0,0], "max": [4,3,4], "material": "brick"}""");
        using var json = System.Text.Json.JsonDocument.Parse(LevelJson.Serialize(level.Host.Queries.Describe(level.Document)));
        var root = json.RootElement;
        Assert.Contains("y up", root.GetProperty("axes").GetString());
        Assert.Equal(7, root.GetProperty("objects").GetArrayLength());
        Assert.Equal(36, root.GetProperty("materials").GetProperty("brick").GetInt32());
        Assert.False(root.GetProperty("objects")[1].TryGetProperty("faces", out _));
    }

    [Theory]
    [InlineData("InsideOut")]
    [InlineData("InconsistentWinding")]
    [InlineData("Degenerate")]
    [InlineData("SelfCrossing")]
    [InlineData("NonManifold")]
    [InlineData("Open")]
    [InlineData("NotPlanar")]
    public void EachKindOfProblemIsFound(string kindName)
    {
        var kind = Enum.Parse<SolidProblemKind>(kindName);
        using var level = new Level();
        level.Do("""{"op": "create_box", "name": "box", "min": [0,0,0], "max": [2,2,2]}""");
        var box = level.Solid("box");
        var broken = kind switch
        {
            SolidProblemKind.InsideOut => box.Reversed(SolidOrientation.Outward),
            SolidProblemKind.InconsistentWinding => box.WithFaces(face => face.Id == 0 ? face with { Vertices = [.. face.Vertices.Reverse()] } : face),
            SolidProblemKind.Degenerate => box.WithPositions(vertex => vertex.Position with { Y = 0 }),
            SolidProblemKind.SelfCrossing => box.WithPositions(vertex => vertex.Id == box.Faces[0].Vertices[0] ? Beyond(box) : vertex.Position),
            SolidProblemKind.NotPlanar => box.WithPositions(vertex => vertex.Id == 0 ? vertex.Position * 1.5f : vertex.Position),
            _ => null
        };
        if (broken == null)
        {
            var builder = new SolidBuilder(box);
            if (kind == SolidProblemKind.Open)
            {
                builder.RemoveFace(0);
            }
            else
            {
                var corners = box.Faces[0].Vertices;
                builder.AddFace(corners[0], corners[1], builder.AddVertex(new Vector3(9, 9, 9)));
            }

            broken = builder.Build();
        }

        // In the plane of face 0, but past its far side, so that an edge crosses another one.
        static Vector3 Beyond(Solid box)
        {
            var corners = box.Faces[0].Vertices.Select(box.Position).ToArray();
            return corners[0] + (corners[1] - corners[0]) * 2 + (corners[3] - corners[0]) * 0.5f;
        }

        Assert.Empty(level.Host.Queries.Validate(box).Problems);
        Assert.Contains(level.Host.Queries.Validate(broken).Problems, problem => problem.Kind == kind);
    }

    [Fact]
    public void ConvexityIsAQuestionNotARule()
    {
        using var level = new Level();
        level.Do("""[{"op": "create_box", "name": "box", "min": [0,0,0], "max": [1,1,1]}, {"op": "create_stairs", "name": "stairs", "min": [0,0,0], "max": [3,3,3], "steps": 3}]""");
        Assert.True(level.Check("box").IsConvex);
        Assert.False(level.Check("stairs").IsConvex);
        Assert.Empty(level.Check("stairs").Problems);
    }
}
