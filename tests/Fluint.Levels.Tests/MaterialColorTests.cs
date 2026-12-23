//
// MaterialColorTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text;
using Fluint.Layer.Levels;
using SharpGLTF.Schema2;
using Xunit;

namespace Fluint.Levels.Tests;

public class MaterialColorTests
{
    private static MaterialColor Guess(string name)
    {
        using var host = new TestHost();
        return host.Packet.GetSingleton<IMaterialPalette>().Guess(name);
    }

    [Theory]
    [InlineData("grass", "green")]
    [InlineData("Grass_01", "green")]
    [InlineData("wood", "brown")]
    [InlineData("darkOak", "brown")]
    [InlineData("wooden-floor", "brown")]
    [InlineData("red brick", "red")]
    [InlineData("roof tiles", "red")]
    [InlineData("water", "blue")]
    [InlineData("stone", "grey")]
    [InlineData("sandstone", "grey")]
    [InlineData("metal", "grey")]
    [InlineData("white plaster", "white")]
    [InlineData("blue paint", "blue")]
    public void CommonWordsLookLikeWhatTheyMean(string name, string expected)
    {
        var (r, g, b) = Guess(name);
        Assert.True(expected switch
        {
            "green" => g > r && g > b,
            "brown" => r > g && g > b,
            "red" => r > 1.3 * g && r > b,
            "blue" => b > r,
            "grey" => Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) < 24,
            _ => Math.Min(r, Math.Min(g, b)) > 210
        }, $"{name}: {r} {g} {b}");
    }

    [Fact]
    public void TheColorDependsOnTheNameAlone()
    {
        Assert.Equal(Guess("wood"), Guess("wood"));
        Assert.NotEqual(Guess("m1"), Guess("m2"));
        Assert.NotEqual(Guess("wood"), Guess("dark wood"));

        // The old renderer handed out colours in turn, so a new material changed those of others.
        using var level = new Level();
        level.Do("""{"op": "create_box", "min": [0,0,0], "max": [1,1,1], "material": "xyz"}""");
        var options = new LevelViewOptions { Width = 100, Height = 100, Labels = LevelLabels.None, CameraPosition = new(3, 3, 3), CameraTarget = new(0.5f, 0.5f, 0.5f) };
        var before = level.Host.Renderer.Render(level.Document, options).Pixels.ToArray();
        level.Do("""{"op": "create_box", "min": [90,0,0], "max": [91,1,1], "material": "abc"}""");
        var after = level.Host.Renderer.Render(level.Document, options).Pixels.ToArray();
        var middle = 4 * (50 * 100 + 50);
        Assert.Equal(before[middle..(middle + 3)], after[middle..(middle + 3)]);
    }

    [Fact]
    public void AColorCanBeSetIsSavedExportedAndUndone()
    {
        var folder = Directory.CreateTempSubdirectory("fluint-colors-").FullName;
        using var level = new Level(new TestHost(workspace: new LevelWorkspace(folder)));
        level.Do("""{"op": "create_box", "name": "lawn", "min": [0,0,0], "max": [1,1,1], "material": "grass"}""");
        var result = level.Do("""{"op": "set_material_color", "material": "grass", "color": "#ff8000"}""");
        Assert.Equal("material grass", Assert.Single(result.Created).Name);
        Assert.Single(level.Document.Objects()); // The entry is not an object: nothing to select or export.
        Assert.Equal("invalid_color", level.Fail("""{"op": "set_material_color", "material": "grass", "color": "green"}""").Code);

        level.Host.Documents.Save(level.Document, "a.level");
        Assert.Equal("#ff8000", level.Host.Documents.Open("a.level").ColorSetFor("grass").ToString());

        var mtl = Encoding.UTF8.GetString(level.Host.Export.Export(level.Document, "obj").Files[1].Content);
        Assert.Contains("Kd 1 0.502 0", mtl);
        var glb = level.Host.Export.Export(level.Document, "glb").Files[0].Content;
        var color = ModelRoot.ReadGLB(new MemoryStream(glb)).LogicalMaterials[0].FindChannel("BaseColor")!.Value.Color;
        Assert.Equal((1, 0.2159, 0), (color.X, Math.Round(color.Y, 4), color.Z)); // glTF calculates with light.

        level.Do("""{"op": "set_material_color", "material": "grass", "color": "#0000ff"}""");
        Assert.Equal("#0000ff", level.Document.ColorSetFor("grass").ToString());
        level.Host.Editor.Undo(level.Session);
        Assert.Equal("#ff8000", level.Document.ColorSetFor("grass").ToString());
        Assert.Single(level.Do("""{"op": "set_material_color", "material": "grass", "color": ""}""").Deleted);
        Assert.Null(level.Document.ColorSetFor("grass"));
        Assert.Single(level.Document.Everything());
        Directory.Delete(folder, true);
    }
}
