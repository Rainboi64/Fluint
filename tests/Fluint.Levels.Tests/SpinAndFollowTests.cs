//
// SpinAndFollowTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using SharpGLTF.Schema2;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>Blocks from an outline that turns around a line, or goes along one.</summary>
public class SpinAndFollowTests
{
    // Upright, one side on the y axis: 1 m wide and 2 m high.
    private static readonly Vector3[] Plate = [V(0, 0, 0), V(1, 0, 0), V(1, 2, 0), V(0, 2, 0)];

    // The same beside the axis.
    private static readonly Vector3[] Beside = [.. Plate.Select(point => point + V(1, 0, 0))];

    private static readonly Vector3[] Vase = [V(0, 0, 0), V(0.4f, 0, 0), V(0.6f, 0.5f, 0), V(0.3f, 1, 0), V(0.4f, 1.2f, 0), V(0.34f, 1.2f, 0), V(0.24f, 1, 0), V(0.5f, 0.5f, 0), V(0.3f, 0.1f, 0), V(0, 0.1f, 0)];

    private static Vector3 V(float x, float y, float z)
    {
        return new Vector3(x, y, z);
    }

    private static string Spin(IEnumerable<Vector3> points, float angle = 360, int? steps = null, Vector3? from = null, Vector3? to = null, string name = "it")
    {
        return LevelJson.Serialize(new { op = "spin", name, points, from = from ?? V(0, 0, 0), to = to ?? V(0, 1, 0), angle, steps });
    }

    private static string Pipe(IEnumerable<Vector3> path, float radius, int sides = 8, bool closed = false, string name = "it")
    {
        return LevelJson.Serialize(new { op = "follow", name, path, radius, sides, closed });
    }

    private static string Along(IEnumerable<Vector3> points, IEnumerable<Vector3> path, bool closed = false, bool stay = false, string name = "it")
    {
        return LevelJson.Serialize(new { op = "follow", name, points, path, closed, stay });
    }

    /// <summary>It is closed, faces out and has no other problem. Its volume.</summary>
    private static double Sound(Level level, string name = "it")
    {
        var report = level.Check(name);
        Assert.True(report.IsClosed);
        Assert.True(report.IsManifold);
        Assert.True(report.IsPlanar);
        Assert.Empty(report.Problems);
        var solid = level.Solid(name);
        Assert.True(solid.SignedVolume() > 0);
        Assert.Equal(SolidOrientation.Outward, solid.Orientation);
        return report.Volume!.Value;
    }

    // The area of a circle with straight sides, as a part of its square radius.
    private static double Area(int sides, double degrees = 360)
    {
        return sides / 2.0 * Math.Sin(degrees * Math.PI / 180 / sides);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Spin
    // ---------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(360, 3)]
    [InlineData(360, 4)]
    [InlineData(-360, 24)]
    [InlineData(360, 128)]
    [InlineData(90, 1)]
    [InlineData(90, 6)]
    [InlineData(-90, 6)]
    [InlineData(180, 7)]
    [InlineData(270, 9)]
    [InlineData(-359, 24)]
    public void ASideOnTheAxis_GivesACylinderOrASliceOfOne(float angle, int steps)
    {
        foreach (var reversed in (bool[])[false, true])
        {
            using var level = new Level();
            level.Do(Spin(reversed ? Plate.Reverse() : Plate, angle, steps));
            Assert.Equal(2 * Area(steps, Math.Abs(angle)), Sound(level), 3);

            // Top and bottom are one face each, whatever the number of steps.
            var isWhole = Math.Abs(angle) == 360;
            Assert.Equal(steps + 2 + (isWhole ? 0 : 2), level.Solid("it").Faces.Length);
            Assert.Equal(isWhole ? 2 * steps : 2 * (steps + 1) + 2, level.Solid("it").Vertices.Length);
        }
    }

    [Theory]
    [InlineData(360, 16)]
    [InlineData(100, 5)]
    [InlineData(-300, 11)]
    public void BesideTheAxis_GivesARingOrAPartOfOne(float angle, int steps)
    {
        using var level = new Level();
        level.Do(Spin(Beside, angle, steps));
        Assert.Equal(2 * (4 - 1) * Area(steps, Math.Abs(angle)), Sound(level), 3);
        Assert.Equal(2 * steps + 2 + (Math.Abs(angle) == 360 ? 0 : 2), level.Solid("it").Faces.Length);
    }

    [Theory]
    [InlineData(360, 24)]
    [InlineData(200, 13)]
    public void AVase_ADome_AndACone(float angle, int steps)
    {
        using var level = new Level();
        level.Do(Spin(Vase, angle, steps, name: "vase"));
        Sound(level, "vase");
        level.Do(Spin([V(0, 0, 0), V(1, 0, 0), V(0, 2, 0)], angle, steps, name: "cone"));
        Assert.Equal(2 / 3.0 * Area(steps, angle), Sound(level, "cone"), 3);
        var dome = Enumerable.Range(0, 7).Select(i => V(MathF.Cos(i * MathF.PI / 12), MathF.Sin(i * MathF.PI / 12), 0)).Prepend(V(0, 0, 0));
        level.Do(Spin(dome, angle, steps, name: "dome"));
        Sound(level, "dome");
    }

    [Fact]
    public void OnTheGroundAndOnASlope_AndAroundAnAxisThatLeans()
    {
        using var level = new Level();
        level.Do(Spin([V(1, 0, 1), V(2, 0, 1), V(2, 0, 3)], 360, 12, V(0, 0, 0), V(1, 0, 2), "ground"));
        Sound(level, "ground");
        Vector3 across = V(1, 0, 0), up = Vector3.Normalize(V(0, 1, 1)), middle = V(7.3f, 2.1f, -40.7f);
        level.Do(Spin([middle, middle + across, middle + across + up, middle + up * 2], 75, 5, middle, middle + up, "slope"));
        Sound(level, "slope");
    }

    [Fact]
    public void WithoutSteps_OneIsAboutFifteenDegrees()
    {
        using var level = new Level();
        level.Do(Spin(Plate, 360));
        Assert.Equal(24 + 2, level.Solid("it").Faces.Length);
        level.Do(Spin(Plate, 40, name: "slice"));
        Assert.Equal(3 + 4, level.Solid("slice").Faces.Length);
    }

    [Theory]
    [InlineData("crosses_axis", 0.5f, 0, 0, 0.5f, 1, 0, 360, 24)]
    [InlineData("axis_not_in_plane", 0, 0, 1, 0, 1, 1, 360, 24)]
    [InlineData("axis_not_in_plane", 0, 0, 0, 0, 0, 1, 360, 24)]
    [InlineData("no_axis", 0, 1, 0, 0, 1, 0, 360, 24)]
    [InlineData("touches_axis", -1, 1, 0, 0, 0, 0, 360, 24)]
    [InlineData("too_few_steps", 0, 0, 0, 0, 1, 0, 360, 2)]
    [InlineData("out_of_range", 0, 0, 0, 0, 1, 0, 361, 24)]
    [InlineData("out_of_range", 0, 0, 0, 0, 1, 0, 0, 24)]
    [InlineData("out_of_range", 0, 0, 0, 0, 1, 0, 360, 129)]
    public void ASpinThatMakesNothingSoundIsRefused(string code, float ax, float ay, float az, float bx, float by, float bz, float angle, int steps)
    {
        using var level = new Level();
        Assert.Equal(code, level.Fail(Spin(Plate, angle, steps, V(ax, ay, az), V(bx, by, bz))).Code);
    }

    [Fact]
    public void AnOutlineThatTouchesTheAxisWithACorner_CanStillTurnAPart()
    {
        using var level = new Level();
        level.Do(Spin(Plate, 90, 6, V(-1, 1, 0), V(0, 0, 0)));
        Sound(level);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Follow
    // ---------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(16)]
    [InlineData(128)]
    public void AStraightPipe_InEveryDirection(int sides)
    {
        using var level = new Level();
        Vector3[] ways = [V(3, 0, 0), V(0, 3, 0), V(0, -3, 0), V(0, 0, -3), V(1, 2, 2)];
        for (var i = 0; i < ways.Length; i++)
        {
            level.Do(Pipe([V(1, 1, 1), V(1, 1, 1) + ways[i] / 2, V(1, 1, 1) + ways[i]], 0.5f, sides, name: $"pipe{i}"));
            Assert.Equal(3 * 0.25 * Area(sides), Sound(level, $"pipe{i}"), 3);
            Assert.Equal(sides + 2, level.Solid($"pipe{i}").Faces.Length); // The point in the middle says nothing.
        }
    }

    [Fact]
    public void Corners_AreMitred_SoTheMiddleLineGivesTheVolume()
    {
        using var level = new Level();
        level.Do(Pipe([V(0, 0, 0), V(4, 0, 0), V(4, 3, 0), V(4, 3, 5), V(6, 5, 7)], 0.2f));
        Assert.Equal((4 + 3 + 5 + Math.Sqrt(12)) * 0.04 * Area(8), Sound(level), 3);
        Assert.Equal(4 * 8 + 2, level.Solid("it").Faces.Length);
    }

    [Fact]
    public void ASquareDuct_StaysLevel()
    {
        // From the ground up and then along: every level piece has a flat top and bottom.
        using var level = new Level();
        level.Do(Pipe([V(0, 0, 0), V(0, 3, 0), V(4, 3, 0), V(4, 3, 4)], 0.5f, 4));
        Sound(level);
        var solid = level.Solid("it");
        Assert.All(solid.Faces, face =>
        {
            var normal = Vector3.Abs(solid.Normal(face).ToVector3());
            Assert.Equal(1, Math.Max(normal.X, Math.Max(normal.Y, normal.Z)), 4);
        });
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void AClosedLine_HasNoEnds(int way)
    {
        using var level = new Level();
        Vector3[] square = [V(0, 0, 0), V(4, 0, 0), V(4, 0, way * 4), V(0, 0, way * 4)];
        level.Do(Pipe(square, 0.25f, 12, true));
        Assert.Equal(16 * 0.0625 * Area(12), Sound(level), 3);
        Assert.Equal(4 * 12, level.Solid("it").Faces.Length);
        level.Do(Pipe([.. square, square[0]], 0.25f, 12, name: "same"));
        Assert.Equal(4 * 12, level.Solid("same").Faces.Length);
    }

    [Fact]
    public void AClosedLineInSpace_FitsWhenTheOutlineLooksTheSame()
    {
        // Along edges of a cube: it comes back turned by a quarter.
        Vector3[] edges = [V(0, 0, 0), V(4, 0, 0), V(4, 4, 0), V(4, 4, 4), V(0, 4, 4), V(0, 0, 4)];
        using var level = new Level();
        level.Do(Pipe(edges, 0.25f, 12, true));
        Assert.Equal(24 * 0.0625 * Area(12), Sound(level), 3);
        Vector3[] bent = [V(0, 0, 0), V(4, 1, 0), V(4, 0, 4), V(0, 2, 5)];
        Assert.Equal("comes_back_turned", level.Fail(Pipe(bent, 0.25f, 5, true, "other")).Code);
    }

    [Fact]
    public void AnOutline_IsPutUprightAtTheBeginning()
    {
        // Drawn on the ground: 0.4 m wide, 1 m to the north, which is up when it stands.
        using var level = new Level();
        Vector3[] outline = [V(9, 0, 9), V(9.4f, 0, 9), V(9.4f, 0, 8.6f), V(9, 0, 8)];
        level.Do(Along(outline, [V(0, 1, 0), V(5, 1, 0), V(5, 1, 5)]));
        Assert.Equal(0.4 * 0.7 * 10, Sound(level), 1);
        var box = level.Document.BoundsOf(level.Document.FindByName("it")[0])!.Value;
        Assert.Equal(0.5f, box.Min.Y, 3);
        Assert.Equal(1.5f, box.Max.Y, 3);

        // To the left of who goes along the line it is highest, as in the drawing.
        var solid = level.Solid("it");
        var highest = solid.Vertices.Select(vertex => vertex.Position + box.Center).Where(point => point.Y > 1.49f && point.X < 0.1f).ToList();
        Assert.All(highest, point => Assert.True(point.Z < 0));
    }

    [Fact]
    public void AnOutline_CanStay()
    {
        using var level = new Level();
        level.Do(Along(Plate, [V(0.5f, 1, 0), V(0.5f, 1, -3), V(4, 1, -3)], stay: true));
        Assert.Equal(2 * 6.5, Sound(level), 3);
        Assert.Equal("in_plane", level.Fail(Along(Plate, [V(0.5f, 1, 0), V(3, 1, 0)], stay: true, name: "other")).Code);
    }

    [Fact]
    public void AConcaveOutline_AroundARoom()
    {
        using var level = new Level();
        Vector3[] cornice = [V(0, 0, 0), V(0.3f, 0, 0), V(0.3f, 0.1f, 0), V(0.1f, 0.1f, 0), V(0.1f, 0.3f, 0), V(0, 0.3f, 0)];
        level.Do(Along(cornice, [V(0, 3, 0), V(6, 3, 0), V(6, 3, 4), V(3, 3, 4), V(3, 3, 7), V(0, 3, 7)], true));
        Sound(level);
        Assert.Equal(6 * 6, level.Solid("it").Faces.Length);
    }

    [Fact]
    public void ABend_AsTightAsThePipeAllows()
    {
        Vector3[] Bend(float radius)
        {
            return [V(-3, 0, 0), .. Enumerable.Range(0, 7).Select(i => V(radius * MathF.Sin(i * MathF.PI / 12), 0, radius - radius * MathF.Cos(i * MathF.PI / 12))), V(radius, 0, radius + 3)];
        }

        using var level = new Level();
        level.Do(Pipe(Bend(0.6f), 0.5f, 16));
        Sound(level);
        var error = level.Fail(Pipe(Bend(0.3f), 0.5f, 16, name: "tight"));
        Assert.Equal("too_tight", error.Code);

        // What it says fits does fit, and a little more does not.
        var fits = float.Parse(error.Hint!.Split(' ')[2], System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(fits, 0.25f, 0.35f);
        level.Do(Pipe(Bend(0.3f), fits, 16, name: "fits"));
        Sound(level, "fits");
        level.Fail(Pipe(Bend(0.3f), fits + 0.005f, 16, name: "more"));
    }

    [Fact]
    public void ALineThatMeetsItselfIsRefused()
    {
        using var level = new Level();
        Assert.Equal("crosses_itself", level.Fail(Pipe([V(0, 0, 0), V(4, 0, 0), V(4, 0, 4), V(2, 0, 4), V(2, 0, -4)], 0.1f)).Code);
        Assert.Equal("crosses_itself", level.Fail(Pipe([V(0, 0, 0), V(4, 0, 0), V(4, 0, 2), V(2, 0, 2), V(2, 0, 0.5f)], 0.5f * MathF.Sqrt(2), 4)).Code);
        Assert.Equal("turns_back", level.Fail(Pipe([V(0, 0, 0), V(4, 0, 0), V(1, 0, 0)], 0.1f)).Code);
        Assert.Equal("no_line", level.Fail(Pipe([V(0, 0, 0), V(0, 0, 0)], 0.1f)).Code);

        // Over itself is fine.
        level.Do(Pipe([V(0, 0, 0), V(4, 0, 0), V(4, 1, 4), V(2, 1, 4), V(2, 1, -4)], 0.1f));
        Sound(level);
    }

    [Theory]
    [InlineData("""{"op": "follow", "path": [[0,0,0],[1,0,0]]}""")]
    [InlineData("""{"op": "follow", "path": [[0,0,0],[1,0,0]], "radius": 0.1, "points": [[0,0,0],[1,0,0],[0,1,0]]}""")]
    [InlineData("""{"op": "follow", "path": [[0,0,0],[1,0,0]], "radius": 0.1, "stay": true}""")]
    [InlineData("""{"op": "spin", "from": [0,0,0], "to": [0,1,0]}""")]
    [InlineData("""{"op": "spin", "from": [0,0,0], "to": [0,1,0], "object": "box"}""")]
    public void HalfARequestIsRefused(string json)
    {
        using var level = new Level();
        level.Do("""{"op": "create_box", "name": "box", "min": [0,0,0], "max": [1,1,1]}""");
        Assert.Equal("missing_parameter", level.Fail(json).Code);
    }

    // ---------------------------------------------------------------------------------------------------------
    // A face as the outline, and what one can do with the result
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void AFaceWithAHole_KeepsItsHoleAndItsMaterial()
    {
        using var level = new Level();
        level.Do("""
                 [{"op": "create_box", "name": "box", "min": [0,0,0], "max": [2,2,2], "material": "brick"},
                  {"op": "subtract", "min": [0.5,0.5,-1], "max": [1.5,1.5,3], "objects": ["box"]},
                  {"op": "rotate", "objects": ["box"], "degrees": 30}]
                 """);
        // The top, and the bottom of the hole.
        Assert.Equal("one_face", level.Fail("""{"op": "follow", "name": "duct", "object": "box", "face": "up", "path": [[0,2,0],[0,4,0]], "stay": true}""").Code);
        var before = level.Check("box").Volume;
        var solid = level.Solid("box");
        var pose = level.Document.PoseOf(level.Document.FindByName("box")[0]);
        var side = solid.Faces.First(face => solid.Loops(face).Length == 2);
        var way = pose.DirectionToWorld(solid.Normal(side)).ToVector3();
        var start = pose.ToWorld(PolygonMath.Center(solid.Corners(side with { Vertices = solid.Loops(side)[0] }))).ToVector3();
        level.Do(LevelJson.Serialize(new { op = "follow", name = "tube", @object = "box", face = side.Id, stay = true, path = new[] { start, start + way * 3, start + way * 3 + V(0, 4, 0) } }));
        Assert.Equal(3 * 7, Sound(level, "tube"), 2);
        Assert.All(level.Solid("tube").Faces, face => Assert.Equal("brick", face.Material));

        // Around its lower side it becomes a bend with a hole.
        var low = solid.Loops(side)[0].Select(id => pose.ToWorld(solid.Position(id)).ToVector3()).OrderBy(point => point.Y).Take(2).ToArray();
        level.Do(LevelJson.Serialize(new { op = "spin", name = "bend", @object = "box", face = side.Id, from = low[0], to = low[1], angle = 90 }));
        Sound(level, "bend");
        level.Do(LevelJson.Serialize(new { op = "spin", name = "wheel", @object = "box", face = side.Id, from = low[0], to = low[1] }));
        Sound(level, "wheel");
        Assert.Equal(before, level.Check("box").Volume);
    }

    [Fact]
    public void TheResult_CanBeCutAndEdited_AndUndoneInOneStep()
    {
        using var level = new Level();
        var empty = level.State();
        level.Do(Pipe([V(0, 0, 0), V(4, 0, 0), V(4, 0, 4)], 0.5f, 16));
        level.Host.Editor.Undo(level.Session);
        Assert.Equal(empty, level.State());
        level.Do(Pipe([V(0, 0, 0), V(4, 0, 0), V(4, 0, 4)], 0.5f, 16));
        level.Do(Spin(Vase, name: "vase", from: V(0, 0, 0)));
        var volume = Sound(level);
        level.Do("""{"op": "subtract", "objects": ["it"], "min": [1,-1,-0.1], "max": [1.2,1,0.1]}""");
        Assert.True(Sound(level) < volume);
        // The end, and not the side of the cut that looks the same way.
        var end = level.Solid("it").Faces.MinBy(face => level.Solid("it").Corners(face).Max(corner => corner.X))!.Id;
        level.Do($$"""{"op": "extrude_faces", "object": "it", "faces": [{{end}}], "distance": 1}""");
        Sound(level);
        level.Do("""{"op": "inset_faces", "object": "vase", "faces": "down", "distance": 0.1}""");
        Sound(level, "vase");
        var model = ModelRoot.ReadGLB(new MemoryStream(Assert.Single(level.Host.Export.Export(level.Document, "glb").Files).Content));
        Assert.Equal(2, model.LogicalMeshes.Count);
    }
}
