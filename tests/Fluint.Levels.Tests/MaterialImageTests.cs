//
// MaterialImageTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Mathematics;
using SharpGLTF.Schema2;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>Reading the images of materials, and how they lie on walls in pictures.</summary>
public sealed class MaterialImageTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("fluint-images-").FullName;
    private readonly TestHost _host;
    private readonly Level _level;

    public MaterialImageTests()
    {
        _host = new TestHost("base", new LevelWorkspace(_folder));
        _level = new Level(_host);
    }

    private IMaterialImages Images => _host.Packet.GetSingleton<IMaterialImages>();

    private IMaterials Materials => _host.Packet.GetSingleton<IMaterials>();

    public void Dispose()
    {
        _host.Dispose();
        Directory.Delete(_folder, true);
    }

    // ---- files ----

    [Fact]
    public void AnImageIsReadOnAnotherThreadAndIsThereSoon()
    {
        Make("wall", Corners(), 2, 0.5f);
        var first = Images.Find("wall");
        Assert.NotNull(first); // Whether it is read already or not, that there is one is known at once.
        var image = WaitFor(() => Images.Find("wall") is { Pixels: not null } ready ? ready : null);
        Assert.Equal(("textures/wall.png", 2f, 0.5f, null), (image.Name, image.Width, image.Height, image.Problem));
        Assert.Equal((64, 64), (image.Pixels!.Width, image.Pixels.Height));
        Assert.Equal(image, Images.Load("wall"));
        Assert.Null(Images.Find("nothing"));
        Assert.Empty(Images.ProblemsIn(_level.Document, true));
    }

    [Fact]
    public void AMaterialWithoutAnImageHasNone()
    {
        Materials.Make(Values("paint", ("surface.color", "#112233")), "tester");
        Assert.Null(Images.Load("paint"));
        Assert.Null(Images.FileOf("paint"));
    }

    [Fact]
    public void TwoMaterialsWithOneFileShareItsPixels()
    {
        Make("wall", Corners());
        Materials.Make(Values("other", ("surface.image", "textures/wall.png"), ("surface.width", "3")), "tester");
        Assert.Same(Images.Load("wall")!.Pixels, Images.Load("other")!.Pixels);
        Assert.Equal(3, Images.Load("other")!.Width);
    }

    [Fact]
    public void AChangedARemovedAndANewFileShowUpByThemselves()
    {
        Make("wall", Plain(255, 0, 0));
        Box("wall");
        Assert.Equal([255, 0, 0, 255], Images.Load("wall")!.Pixels!.Data[..4]);
        var version = Images.Version;

        Write("wall", Plain(0, 0, 255));
        WaitFor(() => Images.Find("wall") is { Pixels: { } pixels } && pixels.Data[2] == 255 ? this : null);
        Assert.NotEqual(version, Images.Version);

        File.Delete(Path.Combine(_folder, "textures/wall.png"));
        var gone = WaitFor(() => Images.Find("wall") is { Problem: not null } image ? image : null);
        Assert.Null(gone.Pixels);
        Assert.Contains("no file \"textures/wall.png\"", gone.Problem);
        Assert.Empty(Images.ProblemsIn(_level.Document)); // The material says it already.
        Assert.Contains("no file \"textures/wall.png\"", Assert.Single(Materials.ProblemsIn(_level.Document)));

        Write("wall", Plain(0, 255, 0));
        WaitFor(() => Images.Find("wall") is { Pixels: { } pixels, Problem: null } && pixels.Data[1] == 255 ? this : null);
        Assert.Empty(Images.ProblemsIn(_level.Document));
    }

    [Fact]
    public void AMissingImageThatIsThereNow_IsNoProblemEvenBeforeItIsRead()
    {
        Make("wall", Plain(255, 0, 0));
        Box("wall");
        var file = Path.Combine(_folder, "textures", "wall.png");
        var bytes = File.ReadAllBytes(file);
        File.Delete(file);
        WaitFor(() => Images.Find("wall") is { Problem: not null } missing ? missing : null);
        File.WriteAllBytes(file, bytes);
        // Whoever looks meanwhile sees that it is missing, or nothing yet, or the image: never the image that is being read and the problem.
        WaitFor(() =>
        {
            var image = Images.Find("wall")!;
            Assert.False(image.Problem != null && _host.Workspace.MaterialImages.Images["textures/wall.png"].Reading != null);
            return image.Pixels != null ? image : null;
        });
    }

    [Fact]
    public void AFileThatIsWrittenAgainWithTheSameContentIsNotAnotherImage()
    {
        Make("wall", Corners());
        var (before, version) = (Images.Load("wall")!.Pixels, Images.Version);
        File.SetLastWriteTimeUtc(Path.Combine(_folder, "textures/wall.png"), DateTime.UtcNow.AddMinutes(1));
        var revision = _host.Project.Revision;
        WaitFor(() => _host.Project.Revision != revision ? this : null);
        Assert.Same(before, Images.Load("wall")!.Pixels);
        Assert.Equal(version, Images.Version);
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("half")]
    [InlineData("empty")]
    public void ADamagedFileFallsBackToTheColourAndSaysSo(string kind)
    {
        Make("wall", kind switch { "nonsense" => "not a picture"u8.ToArray(), "half" => Corners()[..60], _ => [] }, color: "#336699");
        var image = Images.Load("wall")!;
        Assert.Null(image.Pixels);
        Assert.Contains("textures/wall.png\" is damaged", image.Problem);
        Assert.Null(Images.FileOf("wall"));

        Box("wall");
        Assert.Equal(image.Problem, Assert.Single(Images.ProblemsIn(_level.Document)));
        var picture = Front();
        Assert.Contains(image.Problem, picture.Notes);
        Materials.Set("wall", [new("surface.image", "")], "tester");
        Assert.Equal(Front().Pixels, picture.Pixels);
    }

    [Theory]
    [InlineData(10_000, "10000 x 10000 pixels, which is too large")]
    [InlineData(1_000_000, "far too large")]
    public void AFileThatClaimsAWildSizeIsNotRead(int size, string problem)
    {
        var file = Corners();
        BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(16), size);
        BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(20), size);
        Make("wall", file);
        MaterialImage? image = null;
        Assert.InRange(Measured.Bytes(() => image = Images.Load("wall")), 0, 1_000_000);
        Assert.Null(image!.Pixels);
        Assert.Contains(problem, image.Problem);
    }

    [Fact]
    public void ALargeImageIsShownSmallerButExportedWhole()
    {
        var file = Png(4000, 1000, (x, _) => x < 2000 ? (255, 0, 0, 255) : (0, 0, 255, 255));
        Make("wall", file);
        var image = Images.Load("wall")!;
        Assert.Equal((2048, 512), (image.Pixels!.Width, image.Pixels.Height));
        Assert.Contains("4000 x 1000", image.Problem);
        Assert.Equal(file, Images.FileOf("wall")!.Content);
    }

    [Fact]
    public void ManyLargeImagesStayWithinTheLimitAndGrowWhenThereIsRoom()
    {
        for (var i = 0; i < 20; i++)
        {
            var shade = i;
            Make($"wall{i}", Png(2048, 2048, (_, _) => (shade, 0, 0, 255)));
        }

        var all = Enumerable.Range(0, 20).Select(i => Images.Load($"wall{i}")!).ToList();
        Assert.All(all, image => Assert.NotNull(image.Pixels));
        Assert.True(all.Sum(image => (long)image.Pixels!.Data.Length) <= 260L << 20);
        var small = all.First(image => image.Pixels!.Width < 2048);
        Assert.Contains("so many large pictures", small.Problem);

        for (var i = 0; i < 15; i++)
        {
            Materials.Delete($"wall{i}", "tester");
            File.Delete(Path.Combine(_folder, $"textures/wall{i}.png"));
        }

        WaitFor(() => Images.Version != 0 && Images.Find(small.Name[9..^4]) is { Pixels.Width: 2048, Problem: null } ? this : null);
    }

    [Fact]
    public void WhatIsTransparentIsPaintedWhiteForViewsAndExports()
    {
        Make("wall", Png(2, 1, (x, _) => x == 0 ? (0, 0, 0, 0) : (255, 0, 0, 128)));
        Assert.Equal([255, 255, 255, 255, 255, 127, 127, 255], Images.Load("wall")!.Pixels!.Data);
        var file = Images.FileOf("wall")!;
        Assert.Equal(("wall", ".png"), (file.Name, file.Ending));
        Assert.Equal([255, 255, 255, 255, 255, 127, 127, 255], new Fluint.Graphics.API.Common.ImageReader().Read(file.Content).Data);
    }

    // ---- colour ----

    [Fact]
    public void TheColourTintsTheImageAndAGuessDoesNot()
    {
        Make("brick", Plain(200, 100, 50));
        Box("brick");
        Assert.Equal((200, 100, 50), Shown());

        Materials.Set("brick", [new("surface.color", "#ffffff")], "tester");
        Assert.Equal((200, 100, 50), Shown());
        Materials.Set("brick", [new("surface.color", "#80ff00")], "tester");
        Assert.Equal((100, 100, 0), Shown());
        _level.Do("""{"op": "set_material_color", "material": "brick", "color": "#ff0000"}""");
        Assert.Equal((200, 0, 0), Shown());

        // Without the shade of the view.
        (int, int, int) Shown()
        {
            var image = Front();
            var at = (77 * image.Width + 77) * 4;
            return (Back(image.Pixels[at]), Back(image.Pixels[at + 1]), Back(image.Pixels[at + 2]));
        }

        static int Back(byte value)
        {
            return (int)Math.Round((value - 255 * 0.55) / 0.45 / 5) * 5;
        }
    }

    // ---- placement ----

    // An image that covers a face once: red at the upper left as seen from outside, green right of it, blue below.
    [Theory]
    [InlineData(0, 0, 10, 0, 1, 0)]
    [InlineData(0, 0, -10, 0, 1, 0)]
    [InlineData(10, 0, 0, 0, 1, 0)]
    [InlineData(-10, 0, 0, 0, 1, 0)]
    [InlineData(0, 10, 0, 0, 0, -1)]
    [InlineData(0, -10, 0, 0, 0, -1)]
    public void AnImageStandsUprightOnEverySideOfABox(float x, float y, float z, float upX, float upY, float upZ)
    {
        Make("wall", Corners(), 4, 4);
        _level.Do("""{"op": "create_box", "name": "box", "min": [-2,-2,-2], "max": [2,2,2], "material": "wall"}""");
        _level.Do("""{"op": "set_uv", "objects": ["box"], "offset": [2, 2]}""");
        var (outside, up) = (Vector3.Normalize(new Vector3(x, y, z)), new Vector3(upX, upY, upZ));
        var right = Vector3.Cross(up, outside);
        Assert.Equal("red", SeenAt(up - right));
        Assert.Equal("green", SeenAt(up + right));
        Assert.Equal("blue", SeenAt(-up - right));
        Assert.Equal("white", SeenAt(-up + right));

        string SeenAt(Vector3 corner)
        {
            // Looking straight at the point, so it is in the middle of the picture. Not quite, because straight down has no "up".
            var target = outside * 2 + corner;
            return Seen(target + outside * 3 + up * 0.01f, target);
        }
    }

    [Fact]
    public void AnImageRepeatsAndGoesOnAcrossTwoBlocks()
    {
        Make("wall", Corners(), 2, 2);
        _level.Do("""
                  [{"op": "create_box", "name": "a", "min": [0,0,0], "max": [3,4,1], "material": "wall"},
                   {"op": "create_box", "name": "b", "min": [3,0,0], "max": [8,4,1], "material": "wall"}]
                  """);
        for (var x = 0.5f; x < 8; x++)
        {
            Assert.Equal((int)x % 2 == 0 ? "red" : "green", Seen(new(x, 1.5f, 5), new(x, 1.5f, 1)));
            Assert.Equal((int)x % 2 == 0 ? "blue" : "white", Seen(new(x, 2.5f, 5), new(x, 2.5f, 1)));
        }
    }

    [Fact]
    public void ASlopeIsLaidOutFromTheFrontOrAlongItself()
    {
        Make("wall", Corners(), 2, 2);
        _level.Do("""{"op": "create_wedge", "name": "ramp", "min": [0,0,0], "max": [4,3,4], "rises": "north", "material": "wall"}""");
        var solid = _level.Solid("ramp");
        var slope = solid.Faces.Single(face => solid.Normal(face) is var normal && normal.Y > 0.1 && normal.Z > 0.1);
        var length = 5.0; // 3 up and 4 along.
        Assert.Equal(4.0, Height(solid, slope), 4); // Seen from above, which it is closest to.
        _level.Do($$"""{"op": "set_uv", "objects": ["ramp"], "faces": {{slope.Id}}, "align": "face"}""");
        Assert.Equal(length, Height(_level.Solid("ramp"), _level.Solid("ramp").Face(slope.Id)), 4);

        double Height(Solid of, SolidFace face)
        {
            var all = of.Corners(face).Select(corner => face.Mapping.Project(corner, of.Normal(face), _level.Document.PoseOf(_level.Document.FindByName("ramp")[0])).V).ToList();
            return all.Max() - all.Min();
        }
    }

    [Fact]
    public void ATurnedCopyOfAPrefabTurnsItsImage()
    {
        Make("wall", Corners(), 2, 2);
        _level.Do("""{"op": "create_box", "name": "block", "min": [0,0,0], "max": [2,2,2], "material": "wall"}""");
        Assert.Equal("red", Seen(new(0.5f, 1.5f, 6), new(0.5f, 1.5f, 2)));
        _level.Do("""{"op": "make_prefab", "objects": ["block"], "prefab": "block", "origin": [0,0,0]}""");
        Assert.Equal("red", Seen(new(0.5f, 1.5f, 6), new(0.5f, 1.5f, 2)));
        _level.Do("""{"op": "rotate", "objects": ["block"], "axis": "y", "degrees": 90, "pivot": [0,0,0]}""");

        // The south side looks east now; what was at x = 0.5 is at z = -0.5.
        Assert.Equal("red", Seen(new(6, 1.5f, -0.5f), new(2, 1.5f, -0.5f)));
        Assert.Equal("green", Seen(new(6, 1.5f, -1.5f), new(2, 1.5f, -1.5f)));
        Assert.Equal("blue", Seen(new(6, 0.5f, -0.5f), new(2, 0.5f, -0.5f)));
    }

    [Fact]
    public void PicturesAreTheSameWithAndWithoutTheFilesOfMaterialsThatHaveNoImage()
    {
        _level.Do("""{"op": "create_room", "name": "room", "min": [0,0,0], "max": [4,3,4], "material": "brick", "floor_material": "wood"}""");
        var before = Enum.GetValues<LevelView>().Select(view => Draw(new LevelViewOptions { View = view, Width = 300, Height = 300 }).Pixels).ToList();
        Make("other", Corners());
        Assert.Equal(before, Enum.GetValues<LevelView>().Select(view => Draw(new LevelViewOptions { View = view, Width = 300, Height = 300 }).Pixels));
    }

    [Fact]
    public void FarAwayAFinePatternIsItsAverage()
    {
        Make("wall", Png(64, 64, (x, y) => (x + y) % 2 == 0 ? (255, 255, 255, 255) : (0, 0, 0, 255)), 0.1f, 0.1f);
        _level.Do("""{"op": "create_box", "name": "box", "min": [0,0,0], "max": [40,40,1], "material": "wall"}""");
        var image = Draw(new LevelViewOptions { CameraPosition = new(20, 20, 60), CameraTarget = new(20, 20, 0), Width = 200, Height = 200, Labels = LevelLabels.None });
        var shades = Enumerable.Range(0, 60 * 60).Select(i => image.Pixels[((70 + i / 60) * 200 + 70 + i % 60) * 4]).ToList();
        Assert.True(shades.Max() - shades.Min() < 12, $"{shades.Min()} to {shades.Max()}");
    }

    // ---- changing the placement ----

    [Fact]
    public void AnImageIsMovedTurnedScaledAndFittedInOneStepEach()
    {
        Make("wall", Corners(), 2, 2);
        _level.Do("""{"op": "create_box", "name": "box", "min": [0,0,0], "max": [4,4,1], "material": "wall"}""");
        var state = _level.State();
        Assert.Equal("red", At(0.5f, 1.5f));

        Step("""{"op": "move_image", "objects": ["box"], "faces": "south", "by": [1, 0]}""");
        Assert.Equal(("green", "red"), (At(0.5f, 1.5f), At(1.5f, 1.5f)));
        Step("""{"op": "move_image", "objects": ["box"], "faces": "south", "by": [0, -1]}""");
        Assert.Equal(("red", "blue"), (At(1.5f, 0.5f), At(1.5f, 1.5f)));
        Step("""{"op": "set_uv", "objects": ["box"], "faces": "south", "offset": [0, 0]}""");

        // Around the middle, (2, 2): where red was right above it, it is left of it.
        Assert.Equal("blue", At(2.5f, 2.5f));
        Step("""{"op": "turn_image", "objects": ["box"], "faces": "south", "degrees": 90}""");
        Assert.Equal("blue", At(1.5f, 2.5f));
        Step("""{"op": "turn_image", "objects": ["box"], "faces": "south", "degrees": -90}""");
        Assert.Equal("blue", At(2.5f, 2.5f));

        Step("""{"op": "scale_image", "objects": ["box"], "faces": "south", "factor": [2, 2]}""");
        Assert.Equal(("blue", "blue"), (At(2.5f, 2.5f), At(3.5f, 3.5f)));
        Step("""{"op": "scale_image", "objects": ["box"], "faces": "south", "factor": [-0.5, 0.5]}""");
        Assert.Equal(("white", "blue"), (At(2.5f, 2.5f), At(1.5f, 2.5f)));

        Step("""{"op": "fit_image", "objects": ["box"], "faces": "south"}""");
        Step("""{"op": "scale_image", "objects": ["box"], "faces": "south", "factor": [-1, 1]}""");
        Assert.Equal(("red", "green", "blue", "white"), (At(0.5f, 3.5f), At(3.5f, 3.5f), At(0.5f, 0.5f), At(3.5f, 0.5f)));
        Step("""{"op": "fit_image", "objects": ["box"], "faces": "south", "across": 2}""");
        Assert.Equal(("red", "green", "red"), (At(0.5f, 1.5f), At(1.5f, 1.5f), At(2.5f, 1.5f)));

        // It moves with the block now.
        Step("""{"op": "translate", "objects": ["box"], "by": [0.7, 0, 0]}""");
        Assert.Equal(("red", "green"), (At(1.2f, 1.5f), At(2.2f, 1.5f)));

        while (_level.Session.History.Undo.Count > 1)
        {
            _host.Editor.Undo(_level.Session);
        }

        Assert.Equal(state, _level.State());

        string At(float x, float y)
        {
            return Seen(new(x, y, 5), new(x, y, 1));
        }

        void Step(string operation)
        {
            var before = _level.Session.History.Undo.Count;
            _level.Do(operation);
            Assert.Equal(before + 1, _level.Session.History.Undo.Count);
        }
    }

    [Theory]
    [InlineData("""{"op": "fit_image", "objects": ["box"], "across": 0}""")]
    [InlineData("""{"op": "scale_image", "objects": ["box"], "factor": [0, 1]}""")]
    [InlineData("""{"op": "scale_image", "objects": ["box"], "factor": [1e30, 1]}""")]
    public void AnImageCannotBecomeNothing(string operation)
    {
        Box("wall");
        Assert.Equal("out_of_range", _level.Fail(operation).Code);
    }

    [Theory]
    [InlineData("east", 25, 0)]
    [InlineData("south", 0, 0)]
    [InlineData("up", 40, 30)]
    public void FixingTheImageToTheObjectLeavesItWhereItIs(string side, float turn, float rotation)
    {
        _level.Do($$"""
                    [{"op": "create_box", "name": "box", "min": [1,2,3], "max": [4,4,5], "material": "wall"},
                     {"op": "rotate", "objects": ["box"], "axis": "y", "degrees": {{turn}}},
                     {"op": "set_uv", "objects": ["box"], "align": "face", "scale": [0.7, 1.3], "offset": [0.2, 0.3], "rotation": {{rotation}}}]
                    """);
        var face = _level.Info("box").Faces!.First(found => found.Side.ToString().Equals(side, StringComparison.OrdinalIgnoreCase)).Id;
        var before = Coordinates(face);
        _level.Do("""{"op": "set_uv", "objects": ["box"], "space": "object"}""");
        Assert.All(Coordinates(face).Zip(before), pair => Assert.InRange(Math.Abs(pair.First.U - pair.Second.U) + Math.Abs(pair.First.V - pair.Second.V), 0, 1e-3));
        _level.Do("""{"op": "rotate", "objects": ["box"], "axis": "y", "degrees": 33}""");
        Assert.All(Coordinates(face).Zip(before), pair => Assert.InRange(Math.Abs(pair.First.U - pair.Second.U) + Math.Abs(pair.First.V - pair.Second.V), 0, 1e-3));
        _level.Do("""{"op": "set_uv", "objects": ["box"], "space": "world"}""");
        Assert.All(Coordinates(face).Zip(before), pair => Assert.InRange(Math.Abs(pair.First.U - pair.Second.U) + Math.Abs(pair.First.V - pair.Second.V), 0, 1e-3));
    }

    [Theory]
    [InlineData("[2, 3, 0.5]")]
    [InlineData("[-1, 1, 1]")]
    [InlineData("[1, -2, 1]")]
    public void AnImageThatIsFixedToAnObjectIsStretchedWithIt(string factor)
    {
        _level.Do("""
                  [{"op": "create_box", "name": "box", "min": [0,0,0], "max": [4,2,1], "material": "wall"},
                   {"op": "fit_image", "objects": ["box"]},
                   {"op": "turn_image", "objects": ["box"], "faces": "south", "degrees": 90}]
                  """);
        var before = _level.Solid("box").Faces.ToDictionary(face => face.Id, face => Coordinates(face.Id));
        _level.Do("""[{"op": "make_prefab", "objects": ["box"], "prefab": "box"}, {"op": "scale", "objects": ["box"], "factor": FACTOR}]""".Replace("FACTOR", factor));
        var copy = Assert.Single(_level.Document.PiecesOf(_level.Document.FindByName("box")[0]));
        Assert.All(copy.Solid!.Faces, face => Assert.All(before[face.Id].OrderBy(at => at.U).ThenBy(at => at.V).Zip(copy.Solid.Corners(face)
            .Select(corner => face.Mapping.Project(corner, copy.Solid.Normal(face), copy.TexturePose)).OrderBy(at => Math.Round(at.U, 3)).ThenBy(at => at.V)), pair =>
            Assert.InRange(Math.Abs(pair.First.U - pair.Second.U) + Math.Abs(pair.First.V - pair.Second.V), 0, 1e-3)));
    }

    [Fact]
    public void ABentFaceShowsTheImageWithoutATear()
    {
        Make("wall", Corners(), 2, 2);
        _level.Do("""{"op": "create_box", "name": "box", "min": [0,0,0], "max": [4,4,2], "material": "wall"}""");
        var corner = _level.Info("box").Vertices!.First(pair => pair.Value == new Vector3(4, 4, 2)).Key;
        _level.Do($$"""{"op": "move_elements", "object": "box", "vertices": [{{corner}}], "by": [0, 0, 1]}""");
        Assert.False(_level.Check("box").IsPlanar);

        // Seen from the south it is still laid out from the front, in both of its triangles.
        foreach (var (x, y) in new[] { (0.5f, 1.5f), (2.5f, 3.5f), (2.5f, 1.5f) })
        {
            Assert.Equal("red", Seen(new(x, y, 50), new(x, y, 1)));
        }
    }

    [Fact]
    public void WhatEditModeMakesContinuesTheImage()
    {
        Make("wall", Corners(), 2, 2);
        _level.Do("""{"op": "create_box", "name": "box", "min": [0,0,0], "max": [4,4,2], "material": "wall"}""");
        _level.Do("""{"op": "inset_faces", "object": "box", "faces": "south", "distance": 1}""");
        Assert.Equal(("red", "red"), (Seen(new(0.5f, 1.5f, 9), new(0.5f, 1.5f, 2)), Seen(new(2.5f, 1.5f, 9), new(2.5f, 1.5f, 2))));
    }

    private List<(double U, double V)> Coordinates(int face)
    {
        var solid = _level.Solid("box");
        var pose = _level.Document.PoseOf(_level.Document.FindByName("box")[0]);
        return [.. solid.Corners(solid.Face(face)).Select(corner => solid.Face(face).Mapping.Project(corner, solid.Normal(solid.Face(face)), pose))];
    }

    // ---- exports ----

    [Theory]
    [InlineData("glb")]
    [InlineData("gltf")]
    public void GltfHasEveryImageOnceAndShowsItInTheSamePlace(string format)
    {
        Rooms();
        var result = _host.Export.Export(_level.Document, format, new LevelExportOptions("my level"));
        Assert.Empty(result.Warnings);
        Assert.Equal(format == "glb" ? ["my level.glb"] : ["my level.gltf", "my level.bin", "my level.floor.png", "my level.a_b.png"], result.Files.Select(file => file.Name));
        var model = Save(result, folder => ModelRoot.Load(Path.Combine(folder, $"my level.{format}")));

        // "wall" and "twin" have the same picture.
        Assert.Equal(2, model.LogicalImages.Count);
        Assert.Equal(2, model.LogicalTextures.Count);
        var materials = model.LogicalMaterials.ToDictionary(material => material.Name);
        Assert.Same(ImageOf("wall"), ImageOf("twin"));
        Assert.Equal(Corners(), ImageOf("wall").Content.Content.ToArray());
        Assert.Null(materials["paint"].FindChannel("BaseColor")!.Value.Texture);
        Assert.Equal(new System.Numerics.Vector4(1), materials["wall"].FindChannel("BaseColor")!.Value.Color);
        Assert.Equal(new System.Numerics.Vector4(1, 0, 0, 1), materials["twin"].FindChannel("BaseColor")!.Value.Color);
        Assert.Equal(TextureWrapMode.REPEAT, materials["wall"].FindChannel("BaseColor")!.Value.Texture.Sampler.WrapS);

        // What each corner shows, by its place in the world.
        var seen = 0;
        foreach (var node in model.LogicalNodes.Where(node => node.Mesh != null))
        {
            foreach (var primitive in node.Mesh.Primitives.Where(primitive => primitive.Material.Name == "wall"))
            {
                var (positions, normals, uvs) = (primitive.GetVertexAccessor("POSITION").AsVector3Array(), primitive.GetVertexAccessor("NORMAL").AsVector3Array(), primitive.GetVertexAccessor("TEXCOORD_0").AsVector2Array());
                for (var i = 0; i < positions.Count; i++)
                {
                    var at = System.Numerics.Vector3.Transform(positions[i], node.WorldMatrix);
                    if (System.Numerics.Vector3.TransformNormal(normals[i], node.WorldMatrix).Z > 0.9f && node.Name == "a")
                    {
                        Assert.Equal((at.X / 2, -at.Y / 0.5f), (uvs[i].X, uvs[i].Y)); // glTF counts from the top of the image down.
                        seen++;
                    }
                }
            }
        }

        Assert.Equal(4, seen);

        Image ImageOf(string material)
        {
            return materials[material].FindChannel("BaseColor")!.Value.Texture.PrimaryImage;
        }
    }

    [Fact]
    public void ObjNamesTheImagesThatAreWrittenBesideIt()
    {
        Rooms();
        var result = _host.Export.Export(_level.Document, "obj", new LevelExportOptions("house"));
        Assert.Equal(["house.obj", "house.mtl", "house.floor.png", "house.a_b.png"], result.Files.Select(file => file.Name));
        var library = System.Text.Encoding.UTF8.GetString(result.Files[1].Content);
        Assert.Equal(["house.floor.png", "house.a_b.png", "house.a_b.png"], library.Split('\n').Where(line => line.StartsWith("map_Kd ")).Select(line => line[7..]));
        Assert.Contains("newmtl wall\nKd 1 1 1\nillum 1\nmap_Kd", library);
        Assert.Contains("newmtl twin\nKd 1 0 0\nillum 1\nmap_Kd", library);
        Assert.Contains("newmtl paint\nKd 0.0667 0.1333 0.2\nillum 1\n", library);

        // The south side of "a" is 4 x 2 m, and the image 2 x 0.5 m.
        var lines = System.Text.Encoding.UTF8.GetString(result.Files[0].Content).Split('\n');
        var positions = lines.Where(line => line.StartsWith("v ")).Select(Numbers).ToList();
        var uvs = lines.Where(line => line.StartsWith("vt ")).Select(Numbers).ToList();
        var normals = lines.Where(line => line.StartsWith("vn ")).Select(Numbers).ToList();
        var south = lines.SkipWhile(line => line != "o a").TakeWhile(line => line != "o b").Where(line => line.StartsWith("f "))
            .Select(line => line.Split(' ')[1..].Select(corner => corner.Split('/').Select(int.Parse).ToArray()).ToList()).Single(face => normals[face[0][2] - 1][2] > 0.9);
        Assert.All(south, corner => Assert.Equal((positions[corner[0] - 1][0] / 2, positions[corner[0] - 1][1] / 0.5), (uvs[corner[1] - 1][0], uvs[corner[1] - 1][1])));

        static double[] Numbers(string line)
        {
            return [.. line.Split(' ')[1..].Select(number => double.Parse(number, System.Globalization.CultureInfo.InvariantCulture))];
        }
    }

    [Fact]
    public void DifferentPicturesWithTheSameNameGetDifferentFiles()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "textures/old"));
        File.WriteAllBytes(Path.Combine(_folder, "textures/old/Wall.png"), Plain(1, 2, 3));
        Make("wall", Corners());
        Materials.Make(Values("other", ("surface.image", "textures/old/Wall.png")), "tester");
        _level.Do("""[{"op": "create_box", "name": "a", "min": [0,0,0], "max": [1,1,1], "material": "wall"}, {"op": "create_box", "name": "b", "min": [2,0,0], "max": [3,1,1], "material": "other"}]""");
        var files = _host.Export.Export(_level.Document, "obj").Files;
        Assert.Equal(["level.Wall.png", "level.wall-2.png"], files.Skip(2).Select(file => file.Name));
        Assert.Equal(Corners(), files[3].Content);
    }

    [Fact]
    public void AnExportWithoutAnImageThatIsMissingSaysSoAndUsesTheColour()
    {
        Make("wall", "not a picture"u8.ToArray(), color: "#112233");
        Box("wall");
        foreach (var format in new[] { "glb", "gltf", "obj" })
        {
            var result = _host.Export.Export(_level.Document, format);
            Assert.Contains("textures/wall.png", Assert.Single(result.Warnings));
            Assert.DoesNotContain(result.Files, file => file.Name.EndsWith(".png"));
        }

        var scene = _host.Export.BuildScene(_level.Document);
        Assert.Equal("#112233", scene.Colors["wall"].ToString());
    }

    // Four materials: two with the same picture, one with another and one with none.
    private void Rooms()
    {
        Make("wall", Corners(), 2, 0.5f);
        File.Move(Path.Combine(_folder, "textures/wall.png"), Path.Combine(_folder, "textures/a b.png"));
        Materials.Set("wall", [new("surface.image", "textures/a b.png")], "tester");
        Materials.Make(Values("twin", ("surface.image", "textures/a b.png"), ("surface.color", "#ff0000")), "tester");
        Make("floor", Plain(10, 20, 30));
        Materials.Make(Values("paint", ("surface.color", "#112233")), "tester");
        _level.Do("""
                  [{"op": "create_box", "name": "a", "min": [0,0,0], "max": [4,2,1], "material": "wall"},
                   {"op": "set_material", "objects": ["a"], "faces": "up", "material": "floor"},
                   {"op": "create_box", "name": "b", "min": [5,0,0], "max": [6,2,1], "material": "twin"},
                   {"op": "set_material", "objects": ["b"], "faces": "up", "material": "paint"}]
                  """);
    }

    [Fact]
    public void GltfAndObjSayHowAMaterialReflectsAndGlows()
    {
        Write("bumps", Png(2, 2, (_, _) => (128, 128, 255, 255)));
        Materials.Make(Values("lamp", ("surface.color", "#ff0000"), ("surface.roughness", "0.25"), ("surface.metalness", "1"), ("surface.glow", "4"), ("surface.transparency", "0.5"),
            ("surface.normal", "textures/bumps.png"), ("surface.width", "2"), ("surface.height", "0.5")), "tester");
        _level.Do("""{"op": "create_box", "name": "lamp", "min": [0,0,0], "max": [2,2,2], "material": "lamp"}""");
        _level.Do("""{"op": "create_box", "name": "plain", "min": [4,0,0], "max": [6,2,2], "material": "paint"}""");

        var result = _host.Export.Export(_level.Document, "gltf", new LevelExportOptions("level"));
        Assert.Empty(result.Warnings);
        Assert.Equal(["level.gltf", "level.bin", "level.bumps.png"], result.Files.Select(file => file.Name));
        var materials = Save(result, folder => ModelRoot.Load(Path.Combine(folder, "level.gltf"))).LogicalMaterials.ToDictionary(material => material.Name);
        var lamp = materials["lamp"];
        Assert.Equal((1f, 0.25f), ((float)lamp.FindChannel("MetallicRoughness")!.Value.Parameters[0].Value, (float)lamp.FindChannel("MetallicRoughness")!.Value.Parameters[1].Value));
        Assert.Equal((AlphaMode.BLEND, 0.5f), (lamp.Alpha, lamp.FindChannel("BaseColor")!.Value.Color.W));
        Assert.NotNull(lamp.FindChannel("Normal")!.Value.Texture);
        Assert.Null(lamp.FindChannel("BaseColor")!.Value.Texture);
        var json = System.Text.Encoding.UTF8.GetString(result.Files[0].Content);
        Assert.Contains("\"emissiveStrength\"", json);

        // As before for everything that says nothing.
        var paint = materials["paint"];
        Assert.Equal((0f, 1f), ((float)paint.FindChannel("MetallicRoughness")!.Value.Parameters[0].Value, (float)paint.FindChannel("MetallicRoughness")!.Value.Parameters[1].Value));
        Assert.Equal(AlphaMode.OPAQUE, paint.Alpha);

        var library = System.Text.Encoding.UTF8.GetString(_host.Export.Export(_level.Document, "obj").Files[1].Content);
        Assert.Contains("norm level.bumps.png\nPr 0.25\nPm 1\nd 0.5\nKe 4 0 0\n", library);
        Assert.Single(library.Split('\n'), line => line.StartsWith("Pr "));
    }

    [Fact]
    public void AnImageOfBumpsIsReadLikeOneOfColours()
    {
        Write("bumps", Png(2, 2, (_, _) => (128, 128, 255, 255)));
        Materials.Make(Values("wall", ("surface.normal", "textures/bumps.png")), "tester");
        Assert.Null(Images.Load("wall"));
        Assert.Equal((2, 2), (Images.Load("wall", MaterialImageKind.Normal)!.Pixels!.Width, Images.Load("wall", MaterialImageKind.Normal)!.Pixels!.Height));

        File.Delete(Path.Combine(_folder, "textures/bumps.png"));
        Assert.Contains("textures/bumps.png", WaitFor(() => Images.Find("wall", MaterialImageKind.Normal) is { Problem: not null } image ? image : null).Problem);
    }

    private static T Save<T>(LevelExportResult result, Func<string, T> read)
    {
        var folder = Directory.CreateTempSubdirectory("fluint-export-").FullName;
        foreach (var file in result.Files)
        {
            File.WriteAllBytes(Path.Combine(folder, file.Name), file.Content);
        }

        var read1 = read(folder);
        Directory.Delete(folder, true);
        return read1;
    }

    // ---- the samples ----

    [Fact]
    public void TheSamplesWork_AndTheirImagesRepeatWithoutASeam()
    {
        var folder = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(folder, "samples/materials")))
        {
            folder = Path.GetDirectoryName(folder)!;
        }

        foreach (var file in Directory.EnumerateFiles(Path.Combine(folder, "samples/materials"), "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(_folder, Path.GetRelativePath(Path.Combine(folder, "samples/materials"), file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy, true);
        }

        foreach (var name in (string[])["brick", "planks", "grass"])
        {
            Assert.Empty(Materials.Find(name)!.Problems);
            var image = Images.Load(name)!;
            Assert.Null(image.Problem);
            var pixels = image.Pixels!;
            // From the last column to the first it changes no more than between two columns inside, and the same for rows.
            Assert.True(Step(pixels.Width - 1, true) <= Enumerable.Range(0, pixels.Width - 1).Max(x => Step(x, true)) * 1.1);
            Assert.True(Step(pixels.Height - 1, false) <= Enumerable.Range(0, pixels.Height - 1).Max(y => Step(y, false)) * 1.1);

            double Step(int at, bool across)
            {
                return Enumerable.Range(0, across ? pixels.Height : pixels.Width).Average(other =>
                    Math.Abs(across ? Red(at, other) - Red((at + 1) % pixels.Width, other) : Red(other, at) - Red(other, (at + 1) % pixels.Height)));
            }

            int Red(int x, int y)
            {
                return pixels.Data[(y * pixels.Width + x) * 4];
            }
        }
    }

    // ---- helpers ----

    /// <summary>Red, green / blue, white.</summary>
    internal static byte[] Corners()
    {
        return Png(64, 64, (x, y) => (x < 32, y < 32) switch { (true, true) => (255, 0, 0, 255), (false, true) => (0, 255, 0, 255), (true, false) => (0, 0, 255, 255), _ => (255, 255, 255, 255) });
    }

    private static byte[] Plain(int r, int g, int b)
    {
        return Png(4, 4, (_, _) => (r, g, b, 255));
    }

    // Only writes files, so one is enough for all of them.
    private static readonly Lazy<TestHost> Painter = new(() => new TestHost());

    internal static byte[] Png(int width, int height, Func<int, int, (int R, int G, int B, int A)> pixel)
    {
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < width * height; i++)
        {
            var (r, g, b, a) = pixel(i % width, i / width);
            (pixels[i * 4], pixels[i * 4 + 1], pixels[i * 4 + 2], pixels[i * 4 + 3]) = ((byte)r, (byte)g, (byte)b, (byte)a);
        }

        return Painter.Value.Renderer.ToPng(new LevelImage(width, height, pixels, []));
    }

    private static Dictionary<string, IReadOnlyList<KeyValuePair<string, string>>> Values(string name, params (string Name, string Value)[] values)
    {
        return new() { [name] = [.. values.Select(value => new KeyValuePair<string, string>(value.Name, value.Value))] };
    }

    private void Write(string name, byte[] file)
    {
        Directory.CreateDirectory(Path.Combine(_folder, "textures"));
        File.WriteAllBytes(Path.Combine(_folder, $"textures/{name}.png"), file);
    }

    private void Make(string name, byte[] file, float width = 1, float height = 1, string? color = null)
    {
        Write(name, file);
        Materials.Make(Values(name, [("surface.image", $"textures/{name}.png"), ("surface.width", FormattableString.Invariant($"{width}")),
            ("surface.height", FormattableString.Invariant($"{height}")), .. color == null ? [] : new[] { ("surface.color", color) }]), "tester");
    }

    private void Box(string material)
    {
        _level.Do($$"""{"op": "create_box", "name": "box", "min": [0,0,0], "max": [2,2,2], "material": "{{material}}"}""");
    }

    private LevelImage Front()
    {
        return Draw(new LevelViewOptions { View = LevelView.Front, Width = 200, Height = 200, Labels = LevelLabels.None, Focus = new LevelBounds(new(0.1f, 0.1f, 0), new(1.1f, 1.1f, 1)) });
    }

    private LevelImage Draw(LevelViewOptions options)
    {
        return _host.Renderer.Render(_level.Document, options);
    }

    /// <summary>Which of the four colours is in the middle of a picture.</summary>
    private string Seen(Vector3 from, Vector3 at)
    {
        var image = Draw(new LevelViewOptions { CameraPosition = from, CameraTarget = at, Width = 64, Height = 64, FieldOfView = 5, Labels = LevelLabels.None });
        var i = (32 * 64 + 32) * 4;
        var (r, g, b) = (image.Pixels[i] > 90, image.Pixels[i + 1] > 90, image.Pixels[i + 2] > 90);
        return (r, g, b) switch { (true, true, true) => "white", (true, false, false) => "red", (false, true, false) => "green", (false, false, true) => "blue", _ => $"{image.Pixels[i]} {image.Pixels[i + 1]} {image.Pixels[i + 2]}" };
    }

    private static T WaitFor<T>(Func<T?> find, [CallerArgumentExpression(nameof(find))] string what = "") where T : class
    {
        T? found = null;
        Patient.Until(() => (found = find()) != null, what: what);
        return found!;
    }
}
