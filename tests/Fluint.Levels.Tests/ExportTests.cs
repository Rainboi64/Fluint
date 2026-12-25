//
// ExportTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Globalization;
using System.Text;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using SharpGLTF.Schema2;
using Xunit;
using V3 = System.Numerics.Vector3;

namespace Fluint.Levels.Tests;

/// <summary>Exports, read back with readers that share no code with the exporters.</summary>
public class ExportTests
{
    private static Level Sample()
    {
        var level = new Level();
        level.Do(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "two-rooms.json")));
        level.Do("""[{"op": "create_arch", "name": "arch", "min": [2, 0, 6], "max": [5, 2.5, 6.5], "thickness": 0.4}, {"op": "rotate", "objects": ["stairs"], "degrees": 25}, {"op": "rotate", "objects": ["arch"], "degrees": 30, "axis": "x"}]""");
        return level;
    }

    private static ModelRoot Read(Level level, string format)
    {
        var files = level.Host.Export.Export(level.Document, format).Files;
        if (format == "glb")
        {
            return ModelRoot.ReadGLB(new MemoryStream(Assert.Single(files).Content));
        }

        var folder = Directory.CreateTempSubdirectory("fluint-export-").FullName;
        foreach (var file in files)
        {
            File.WriteAllBytes(Path.Combine(folder, file.Name), file.Content);
        }

        var model = ModelRoot.Load(Path.Combine(folder, "level.gltf")); // Validates strictly by default.
        Directory.Delete(folder, true);
        return model;
    }

    [Theory]
    [InlineData("glb")]
    [InlineData("gltf")]
    public void GltfKeepsHierarchyNamesMaterialsPlacesAndVolumes(string format)
    {
        using var level = Sample();
        var model = Read(level, format);
        var nodes = model.LogicalNodes.ToDictionary(node => node.Name);
        var objects = level.Host.Queries.Describe(level.Document).Objects.Where(info => info.Kind != LevelObjectKind.Layer).ToList();
        Assert.Equal(objects.Select(info => info.Name).Order(), nodes.Keys.Order());

        foreach (var info in objects)
        {
            var node = nodes[info.Name];
            Assert.Equal(info.Group, node.VisualParent?.Name);
            Assert.Equal(info.Id.ToString(), node.Extras!["fluint_id"]!.GetValue<string>());
            if (info.Kind != LevelObjectKind.Solid)
            {
                Assert.Null(node.Mesh);
                continue;
            }

            Assert.Equal(info.Materials!.Select(name => name == "" ? "default" : name).Order(), node.Mesh.Primitives.Select(primitive => primitive.Material.Name).Order());
            var (min, max, volume) = Measure(node);
            Assert.InRange((min - new V3(info.Bounds!.Value.Min.X, info.Bounds.Value.Min.Y, info.Bounds.Value.Min.Z)).Length(), 0, 1e-4);
            Assert.InRange((max - new V3(info.Bounds.Value.Max.X, info.Bounds.Value.Max.Y, info.Bounds.Value.Max.Z)).Length(), 0, 1e-4);

            // The volume from the triangles is right only if every one is there once and wound outwards.
            Assert.Equal(info.Volume!.Value, volume, 3);
        }
    }

    [Theory]
    [InlineData("glb")]
    [InlineData("gltf")]
    public void EvenShapesAndDividedOnesArriveWhole(string format)
    {
        using var level = new Level();
        foreach (var corners in new[] { 1, 2, 3, 5, 8, 128 })
        {
            level.Do($$"""[{"op":"create_prism","name":"a{{corners}}","points":[[0,0,0],[0,0,2],[3,0,2],[3,0,0]],"by":[0,1.3,0],"corners":{{corners}}},{"op":"divide","objects":["@created"],"parts":[4,3,2]}]""");
        }

        foreach (var node in Read(level, format).LogicalNodes.Where(node => node.Mesh != null))
        {
            Assert.Equal(level.Check(node.Name).Volume!.Value, Measure(node).Volume, 3);
        }
    }

    internal static (V3 Min, V3 Max, double Volume) Measure(Node node)
    {
        var (min, max, volume) = (new V3(float.MaxValue), new V3(float.MinValue), 0.0);
        foreach (var primitive in node.Mesh.Primitives)
        {
            var positions = primitive.GetVertexAccessor("POSITION").AsVector3Array().Select(p => V3.Transform(p, node.WorldMatrix)).ToArray();
            var normals = primitive.GetVertexAccessor("NORMAL").AsVector3Array().Select(n => V3.TransformNormal(n, node.WorldMatrix)).ToArray();
            foreach (var (a, b, c) in primitive.GetTriangleIndices())
            {
                volume += V3.Dot(positions[a], V3.Cross(positions[b], positions[c])) / 6.0;
                var flat = V3.Normalize(V3.Cross(positions[b] - positions[a], positions[c] - positions[a]));
                Assert.True(V3.Dot(flat, normals[a]) > 0.95f, node.Name); // At the corners of something round it looks a little away from the flat part.
            }

            min = positions.Aggregate(min, V3.Min);
            max = positions.Aggregate(max, V3.Max);
        }

        return (min, max, volume);
    }

    [Fact]
    public void EntityPropertiesArriveInExtras()
    {
        using var level = Sample();
        var light = Read(level, "glb").LogicalNodes.Single(node => node.Name == "hall-light");
        Assert.Equal("light", light.Extras!["fluint_class"]!.GetValue<string>());
        Assert.Equal(5, light.Extras["intensity"]!.GetValue<double>());
        Assert.Equal(3, light.Extras["color"]!.AsArray().Count);
        Assert.Equal(new V3(2, 2.6f, 2), light.WorldMatrix.Translation);
        Assert.Equal("gameplay", Read(level, "glb").LogicalNodes.Single(node => node.Name == "spawn").Extras!["fluint_layer"]!.GetValue<string>());
    }

    [Fact]
    public void AnEntityLooksTheSameWayInGltf()
    {
        using var level = new Level();
        level.Do("""{"op": "create_entity", "name": "eye", "class": "camera", "position": [0,0,0], "rotation": [0, 90, 0]}""");
        var forward = V3.TransformNormal(new V3(0, 0, -1), Read(level, "glb").LogicalNodes[0].WorldMatrix);
        Assert.InRange((forward - new V3(-1, 0, 0)).Length(), 0, 1e-5); // West.
    }

    [Fact]
    public void TextureCoordinatesCountDownwardsInGltf()
    {
        using var level = new Level();
        level.Do("""{"op": "create_box", "name": "box", "min": [0,0,0], "max": [2,1,1]}""");
        var node = Read(level, "glb").LogicalNodes[0];
        var primitive = node.Mesh.Primitives[0];
        var positions = primitive.GetVertexAccessor("POSITION").AsVector3Array().Select(p => V3.Transform(p, node.WorldMatrix)).ToArray();
        var normals = primitive.GetVertexAccessor("NORMAL").AsVector3Array();
        var uvs = primitive.GetVertexAccessor("TEXCOORD_0").AsVector2Array();
        for (var i = 0; i < positions.Length; i++)
        {
            if (normals[i].Z > 0.9f) // The south side, seen from the front: 1 m is one repeat, x to the right.
            {
                Assert.Equal(positions[i].X, uvs[i].X, 5);
                Assert.Equal(-positions[i].Y, uvs[i].Y, 5);
            }
        }
    }

    [Fact]
    public void HiddenObjectsAreExportedOnlyWhenAskedFor()
    {
        using var level = Sample();
        level.Do("""{"op": "arrange", "objects": ["hall"], "hidden": true}""");
        var scene = level.Host.Export.BuildScene(level.Document);
        Assert.DoesNotContain(scene.Nodes, node => node.Name.StartsWith("hall.", StringComparison.Ordinal));
        scene = level.Host.Export.BuildScene(level.Document, new LevelExportOptions { IncludeHidden = true });
        Assert.Contains(scene.Nodes, node => node.Name == "hall.floor");
    }

    [Theory]
    [InlineData("glb")]
    [InlineData("gltf")]
    [InlineData("obj")]
    public void AnEmptyLevelCanBeExported(string format)
    {
        using var level = new Level();
        Assert.NotEmpty(level.Host.Export.Export(level.Document, format).Files);
        if (format != "obj")
        {
            Assert.Empty(Read(level, format).LogicalNodes);
        }
    }

    [Fact]
    public void ObjIsClosedNamedAndHasTheRightVolumes()
    {
        using var level = Sample();
        var result = level.Host.Export.Export(level.Document, "obj");
        Assert.Collection(result.Warnings, warning => Assert.Contains("entities", warning), warning => Assert.Contains("hole", warning));
        var materials = Encoding.UTF8.GetString(result.Files[1].Content).Split('\n').Where(line => line.StartsWith("newmtl ")).Select(line => line[7..]).ToHashSet();

        var positions = new List<V3>();
        var (texts, normals) = (0, 0);
        var volumes = new Dictionary<string, double>();
        var edges = new Dictionary<string, List<(int, int)>>();
        var name = "";
        foreach (var words in Encoding.UTF8.GetString(result.Files[0].Content).Split('\n').Select(line => line.Split(' ')))
        {
            switch (words[0])
            {
                case "v":
                    positions.Add(new V3(Number(words[1]), Number(words[2]), Number(words[3])));
                    break;
                case "vt":
                    texts++;
                    break;
                case "vn":
                    normals++;
                    break;
                case "o":
                    name = words[1];
                    volumes[name] = 0;
                    edges[name] = [];
                    break;
                case "usemtl":
                    Assert.Contains(words[1], materials);
                    break;
                case "f":
                    var corners = words.Skip(1).Select(word => word.Split('/').Select(int.Parse).ToArray()).ToArray();
                    Assert.All(corners, corner => Assert.True(corner[1] <= texts && corner[2] <= normals));
                    var ids = corners.Select(corner => corner[0]).ToArray();
                    for (var i = 0; i < ids.Length; i++)
                    {
                        edges[name].Add((ids[i], ids[(i + 1) % ids.Length]));
                    }

                    for (var i = 2; i < ids.Length; i++)
                    {
                        volumes[name] += V3.Dot(positions[ids[0] - 1], V3.Cross(positions[ids[i - 1] - 1], positions[ids[i] - 1])) / 6.0;
                    }

                    break;
            }
        }

        foreach (var info in level.Host.Queries.Describe(level.Document).Objects.Where(info => info.Kind == LevelObjectKind.Solid))
        {
            Assert.InRange(volumes[info.Name] - info.Volume!.Value, -1e-3, 1e-3);
            Assert.All(edges[info.Name], edge => Assert.Contains((edge.Item2, edge.Item1), edges[info.Name]));
        }

        static float Number(string text)
        {
            return float.Parse(text, CultureInfo.InvariantCulture);
        }
    }

    [Fact]
    public void ABentFaceStaysOneFaceInObjUnlessThePersonWantsTriangles()
    {
        using var level = new Level();
        level.Do("""{"op": "create_box", "name": "box", "min": [0, 0, 0], "max": [4, 2, 2]}""");
        Bend(level, "box", new V3(4, 2, 2));
        Assert.False(level.Check("box").IsPlanar);
        Assert.Equal(Enumerable.Repeat(4, 6), ObjFaces(level).Select(face => face.Length));
        Assert.Equal(Enumerable.Repeat(3, 12), ObjFaces(level, true).Select(face => face.Length));
    }

    [Fact]
    public void AConcaveBentFaceStaysOneFaceInObj()
    {
        // An L-shaped floor, built directly because no operation makes one in a single step.
        using var level = new Level();
        level.Do("""{"op": "create_box", "name": "floor", "min": [-2, -0.5, -2], "max": [2, 0.5, 2]}""");
        var builder = new SolidBuilder { Material = "stone" };
        (float X, float Z)[] outline = [(-2, 2), (2, 2), (2, 0), (0, 0), (0, -2), (-2, -2)]; // Counter-clockwise from above.
        var low = outline.Select(p => builder.AddVertex(new Fluint.Layer.Mathematics.Vector3(p.X, -0.5f, p.Z))).ToArray();
        var high = outline.Select(p => builder.AddVertex(new Fluint.Layer.Mathematics.Vector3(p.X, p is (-2, -2) ? 1 : 0.5f, p.Z))).ToArray();
        var top = builder.AddFace(high);
        builder.AddFace(low.Reverse().ToArray());
        for (var i = 0; i < outline.Length; i++)
        {
            var next = (i + 1) % outline.Length;
            builder.AddFace(low[i], low[next], high[next], high[i]);
        }

        level.Document.Registry.Set(level.Document.FindByName("floor")[0], new SolidShape(builder.Build()));
        var report = level.Check("floor");
        Assert.True(report is { IsClosed: true, IsPlanar: false, IsSound: true });

        var faces = ObjFaces(level);
        Assert.Equal([4, 4, 4, 4, 4, 4, 6, 6], faces.Select(face => face.Length).Order());
        Assert.Empty(level.Host.Export.Export(level.Document, "obj").Warnings);
        var expected = level.Solid("floor").Face(top).Vertices.Select(id => level.Info("floor").Vertices![id]).Select(p => new V3(p.X, p.Y, p.Z));
        Assert.Contains(faces, face => face.SequenceEqual(expected));
        Assert.Equal(4 + 4 + 6 * 2, ObjFaces(level, true).Count);
    }

    [Fact]
    public void TheEndOfACylinderIsOneFaceInObj()
    {
        using var level = new Level();
        level.Do("""{"op": "create_cylinder", "name": "pillar", "sides": 12, "min": [0,0,0], "max": [2,3,2]}""");
        Assert.Equal([.. Enumerable.Repeat(4, 12), 12, 12], ObjFaces(level).Select(face => face.Length).Order());
    }

    [Fact]
    public void OnlyFacesWithAHoleAreCutInObjAndTheAnswerSaysSo()
    {
        using var level = new Level();
        level.Do("""
                 [{"op": "create_box", "name": "wall", "min": [0,0,0], "max": [4,3,0.2]},
                  {"op": "subtract", "objects": ["wall"], "min": [1,1,-1], "max": [2,2,1]}]
                 """);
        var result = level.Host.Export.Export(level.Document, "obj");
        Assert.Contains("2 faces were cut", Assert.Single(result.Warnings));

        // Two sides with a hole have 8 corners and 2 more for the bridge: 8 triangles each. 4 sides, 4 in the hole.
        Assert.Equal([.. Enumerable.Repeat(3, 16), .. Enumerable.Repeat(4, 8)], ObjFaces(level).Select(face => face.Length).Order());
        Assert.Empty(level.Host.Export.Export(level.Document, "obj", new LevelExportOptions { Triangulate = true }).Warnings);
        Assert.Empty(level.Host.Export.Export(level.Document, "glb").Warnings);

        // A doorway down to the floor is no hole but a notch, so the side of that wall is one concave face.
        level.Do("""
                 [{"op": "delete", "objects": ["wall"]}, {"op": "create_box", "name": "front", "min": [0,0,0], "max": [4,3,0.2]},
                  {"op": "subtract", "objects": ["front"], "min": [1,-1,-1], "max": [2,2,1]}]
                 """);
        Assert.Empty(level.Host.Export.Export(level.Document, "obj").Warnings);
        Assert.Equal(2, ObjFaces(level).Count(face => face.Length == 8));
    }

    [Fact]
    public void GltfHasTheSameTrianglesBeforeAndAfterTriangulating()
    {
        using var level = new Level();
        level.Do("""{"op": "create_box", "name": "box", "min": [0, 0, 0], "max": [4, 2, 2]}""");
        Bend(level, "box", new V3(4, 2, 2));
        var before = Triangles();
        Assert.Equal(12, before.Count);
        level.Do("""{"op": "triangulate_faces", "object": "box"}""");
        Assert.Equal(before, Triangles());

        HashSet<string> Triangles()
        {
            var node = Read(level, "glb").LogicalNodes[0];
            return node.Mesh.Primitives.SelectMany(primitive =>
            {
                var positions = primitive.GetVertexAccessor("POSITION").AsVector3Array();
                return primitive.GetTriangleIndices().Select(t =>
                    string.Join(' ', new[] { positions[t.A], positions[t.B], positions[t.C] }.Select(p => p.ToString()).Order()));
            }).ToHashSet();
        }
    }

    private static void Bend(Level level, string name, V3 at)
    {
        var corner = level.Info(name).Vertices!.First(pair => pair.Value.X == at.X && pair.Value.Y == at.Y && pair.Value.Z == at.Z).Key;
        level.Do($$"""{"op": "move_elements", "object": "{{name}}", "vertices": [{{corner}}], "by": [0, 1, 0]}""");
    }

    /// <summary>The corners of every face in the OBJ file.</summary>
    private static List<V3[]> ObjFaces(Level level, bool triangulate = false)
    {
        var file = level.Host.Export.Export(level.Document, "obj", new LevelExportOptions { Triangulate = triangulate }).Files[0];
        var lines = Encoding.UTF8.GetString(file.Content).Split('\n').Select(line => line.Split(' ')).ToList();
        var positions = lines.Where(words => words[0] == "v")
            .Select(words => words.Skip(1).Select(word => float.Parse(word, CultureInfo.InvariantCulture)).ToArray())
            .Select(p => new V3(p[0], p[1], p[2])).ToList();
        return lines.Where(words => words[0] == "f")
            .Select(words => words.Skip(1).Select(word => positions[int.Parse(word.Split('/')[0], CultureInfo.InvariantCulture) - 1]).ToArray()).ToList();
    }

    [Fact]
    public void UnknownFormatsAndBadNamesSayWhatIsValid()
    {
        using var level = Sample();
        var unknown = Assert.Throws<LevelEditException>(() => level.Host.Export.Export(level.Document, "fbx"));
        Assert.Contains("glb", unknown.Hint);
        Assert.Throws<LevelEditException>(() => level.Host.Export.Export(level.Document, "glb", new LevelExportOptions { Name = "../x" }));
    }

    // ------------------------------------------------------------------------------------------------ triangles

    [Theory]
    [InlineData("0,0 4,0 4,4 0,4")]
    [InlineData("0,0 4,0 4,1 1,1 1,4 0,4")] // L
    [InlineData("0,0 6,0 6,4 5,4 5,1 4,1 4,4 3,4 3,1 2,1 2,4 0,4")] // Comb
    [InlineData("0,0 1,0 2,0 3,0 3,3 0,3")] // Corners in the middle of a side
    [InlineData("0,0 5,2 10,0 7,5 10,10 5,7 0,10 3,5")] // Star
    [InlineData("0,0 10,0 10,10 0,10 0,0 3,3 3,7 7,7 7,3 3,3")] // A hole, joined by a line that goes there and back
    [InlineData("0,0 100,0 100,0.01 50,0.01 50,50 49.99,50 49.99,0.01 0,0.01")] // Very thin
    public void ConcavePolygonsAreCutIntoTrianglesThatCoverThemOnce(string text)
    {
        using var host = new TestHost();
        var polygon = text.Split(' ').Select(pair => pair.Split(',')).Select(pair => new Double2(
            double.Parse(pair[0], CultureInfo.InvariantCulture), double.Parse(pair[1], CultureInfo.InvariantCulture))).ToArray();
        var triangles = host.Packet.GetSingleton<ISolidTriangulator>().Triangulate(polygon);
        Assert.Equal((polygon.Length - 2) * 3, triangles.Length);
        var area = 0.0;
        for (var i = 0; i < triangles.Length; i += 3)
        {
            var twice = Double2.Turn(polygon[triangles[i]], polygon[triangles[i + 1]], polygon[triangles[i + 2]]);
            Assert.True(twice >= -1e-9); // All wound the same way, so the sum of areas finds overlaps.
            area += twice / 2;
        }

        Assert.Equal(PolygonMath.SignedArea(polygon), area, 6);
    }
}
