//
// MaterialScriptTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>Materials that a script calculates, in the library, the commands and the pictures that are drawn without a graphics card.</summary>
public sealed class MaterialScriptTests : IDisposable
{
    private static readonly CommandCaller Ann = CommandCaller.Agent("ann", "1");

    private readonly string _folder = Directory.CreateTempSubdirectory("fluint-material-scripts-").FullName;
    private readonly ICommandGateway _gateway;
    private readonly TestHost _host;

    public MaterialScriptTests()
    {
        _host = new TestHost("base-scripts", new LevelWorkspace(_folder));
        _gateway = _host.Packet.GetSingleton<ICommandGateway>();
    }

    private IMaterials Materials => _host.Packet.GetSingleton<IMaterials>();

    private IMaterialScripts Scripts => _host.Packet.GetSingleton<IMaterialScripts>();

    private IMaterialPalette Palette => _host.Packet.GetSingleton<IMaterialPalette>();

    public void Dispose()
    {
        _host.Dispose();
        Directory.Delete(_folder, true);
    }

    private JsonElement Do(string name, object? arguments = null)
    {
        var result = _gateway.Invoke(Ann, name, JsonSerializer.SerializeToElement(arguments ?? new { }));
        Assert.True(result.Status == CommandStatus.Success, result.Message);
        return Assert.IsType<JsonElement>(result.Data);
    }

    private string Fail(string name, object? arguments = null)
    {
        var result = _gateway.Invoke(Ann, name, JsonSerializer.SerializeToElement(arguments ?? new { }));
        Assert.Equal(CommandStatus.Failure, result.Status);
        return result.Message;
    }

    // One colour on what faces up and another on the rest, with a setting for the first.
    private static string Script(string side = "#0000ff", string kind = "mix", string top = "#ff0000", string more = "", string boxes = "")
    {
        return $$$"""
                 {"fluint_script":1}
                 {"variable":"Top","type":"color","default":"{{{top}}}","setting":true}
                 {"name":"color","box":"{{{kind}}}","set":{"a":"{{{side}}}"},"from":{"by":"way.up","b":"top"}}
                 {"name":"point","box":"point"}
                 {"name":"surface","box":"surface","from":{"color":"color"{{{more}}}}}
                 {"name":"top","box":"get:Top"}
                 {"name":"way","box":"parts-of-place","from":{"place":"point.facing"}}{{{boxes}}}

                 """;
    }

    private void Write(string name, string script)
    {
        Do("file-write", new { path = $"materials/{name}.script", content = script, overwrite = true });
    }

    private ScriptLook At(string material, Vector3 facing)
    {
        var looks = new ScriptLook[1];
        Assert.True(Scripts.Calculate(material, [new ScriptPoint(default, default, facing)], looks));
        return looks[0];
    }

    [Fact]
    public void AScriptInTheFolderIsAMaterial()
    {
        Write("moss", Script());
        var material = Assert.Single(Materials.All, found => found.Name == "moss");
        Assert.Equal("materials/moss.script", material.Script);
        Assert.Empty(material.Problems);
        Assert.Contains(Do("materials").GetProperty("materials").EnumerateArray(), found => found.GetProperty("name").GetString() == "moss" && found.GetProperty("script").GetString() == material.Script);

        Assert.Equal("#ff0000", At("moss", Vector3.UnitY).Color.ToMaterialColor().ToString());
        Assert.Equal("#0000ff", At("moss", Vector3.UnitX).Color.ToMaterialColor().ToString());
        Assert.True(Do("material-check", new { name = "moss" }).GetProperty("works").GetBoolean());
    }

    [Fact]
    public void ASettingBelongsToTheMaterialAndNeverMakesAnotherShader()
    {
        Write("moss", Script());
        Do("material-make", new { name = "dry", values = new[] { "surface.script=materials/moss.script", "settings.Top=#00ff00", "fire" } });
        Assert.Equal("#00ff00", At("dry", Vector3.UnitY).Color.ToMaterialColor().ToString());
        Assert.Equal("#ff0000", At("moss", Vector3.UnitY).Color.ToMaterialColor().ToString());
        Assert.Equal(Scripts.Load("moss")!.Shader.Text, Scripts.Load("dry")!.Shader.Text);
        Assert.NotEqual(Scripts.Load("moss")!.Settings, Scripts.Load("dry")!.Settings);

        // The first setting of a material that is only a script writes the file beside it.
        Assert.Equal("Top", Assert.Single(Do("material", new { name = "moss" }).GetProperty("settings").EnumerateArray()).GetProperty("name").GetString());
        Do("material-set", new { name = "moss", values = new[] { "settings.Top=#ffffff" } });
        Assert.True(File.Exists(Path.Combine(_folder, "materials/moss.material")));
        Assert.Equal("#ffffff", At("moss", Vector3.UnitY).Color.ToMaterialColor().ToString());
        Assert.Contains("Nothing", Fail("material-set", new { name = "moss", values = new[] { "settings.Nothing=1" } }));

        Do("material-undo");
        Assert.False(File.Exists(Path.Combine(_folder, "materials/moss.material")));
        Assert.Equal("#ff0000", At("moss", Vector3.UnitY).Color.ToMaterialColor().ToString());
    }

    [Fact]
    public void AMistakeKeepsTheLastVersionThatWorkedAndNamesTheBox()
    {
        Write("moss", Script());
        var before = Scripts.Load("moss");
        Write("moss", Script(kind: "no such box"));
        Assert.Same(before, Scripts.Load("moss"));
        Assert.Contains(Scripts.ProblemsOf("moss"), problem => problem is { Box: "color", IsError: true });
        Assert.Equal("#ff0000", At("moss", Vector3.UnitY).Color.ToMaterialColor().ToString());
        var check = Do("material-check", new { name = "moss" });
        Assert.False(check.GetProperty("works").GetBoolean());
        Assert.True(check.GetProperty("shows_older_version").GetBoolean());

        Write("moss", Script(top: "#00ff00"));
        Assert.Equal("#00ff00", At("moss", Vector3.UnitY).Color.ToMaterialColor().ToString());
        Assert.Empty(Scripts.ProblemsOf("moss"));
    }

    [Fact]
    public void OneThatNeverWorkedHasItsPlainColour()
    {
        Write("moss", Script(kind: "no such box"));
        Assert.Null(Scripts.Load("moss"));
        Do("level-new");
        Do("level-edit", new { operations = new { op = "create_box", name = "stone", min = new[] { 0, 0, 0 }, max = new[] { 1, 1, 1 }, material = "moss" } });
        Assert.Contains("color", Assert.Single(Scripts.ProblemsIn(_host.Workspace.Current!, true)));
        Assert.Contains("moss.script", Assert.Single(Do("level-check", new { rules = new[] { "material" } }).GetProperty("findings").EnumerateArray()).GetProperty("message").GetString());
        Assert.True(Do("level-picture", new { file = "a.png" }).GetProperty("notes").GetArrayLength() > 0);
    }

    [Fact]
    public void ReadingAFrameNeverWaits()
    {
        Write("moss", Script());
        var version = Scripts.Version;
        Patient.Until(() => Scripts.Find("moss") != null); // Begins the work, or finds it already done by the command that wrote the file.
        Assert.True(Scripts.Version >= version);
    }

    [Fact]
    public void WhatItLooksLikeOnTheWholeIsItsColour()
    {
        Write("moss", Script());
        Do("level-new");
        Do("level-edit", new { operations = new { op = "create_box", name = "stone", min = new[] { 0, 0, 0 }, max = new[] { 1, 1, 1 }, material = "moss" } });
        Scripts.Load("moss");
        var average = Scripts.Load("moss")!.Average.Color!.Value;
        Assert.Equal(average, Palette.ColorOf(_host.Workspace.Current!, "moss"));
        Assert.NotEqual("#ff0000", average.ToString());
        Assert.NotEqual("#0000ff", average.ToString());
    }

    [Fact]
    public void APictureShowsWhatTheScriptCalculates()
    {
        Write("moss", Script());
        var picture = Do("material-picture", new { name = "moss", size = 128 });
        Assert.Equal("pictures/moss.png", picture.GetProperty("file").GetString());

        using var level = new Level(_host);
        level.Do("""{"op":"create_box","name":"stone","min":[0,0,0],"max":[1,1,1],"material":"moss"}""");
        var top = Center(LevelView.Top);
        var front = Center(LevelView.Front);
        Assert.True(top.Red > top.Blue + 50, $"{top}");
        Assert.True(front.Blue > front.Red + 50, $"{front}");

        (int Red, int Blue) Center(LevelView view)
        {
            var image = _host.Renderer.Render(level.Document, new LevelViewOptions { View = view, Width = 64, Height = 64, Labels = LevelLabels.None });
            var at = (image.Height / 2 * image.Width + image.Width / 2) * 4;
            return (image.Pixels[at], image.Pixels[at + 2]);
        }
    }

    [Fact]
    public void DeletingItTakesBothFilesAndUndoBringsThemBack()
    {
        Write("moss", Script());
        Do("material-set", new { name = "moss", values = new[] { "settings.Top=#ffffff" } });
        Do("material-delete", new { name = "moss" });
        Assert.DoesNotContain(Materials.All, material => material.Name == "moss");
        Assert.Null(Scripts.Load("moss"));
        Do("material-undo");
        Assert.Equal("#ffffff", At("moss", Vector3.UnitY).Color.ToMaterialColor().ToString());
    }

    [Fact]
    public void AScriptWithoutASurfaceIsNoMaterial()
    {
        Write("walk", "{\"fluint_script\":1}\n{\"name\":\"start\",\"box\":\"start\"}\n");
        Assert.Contains("surface", Assert.Single(Scripts.ProblemsOf("walk"), problem => problem.IsError).Message);
    }

    [Fact]
    public void AnExportHasPicturesOfItInsteadOfTheScript()
    {
        Write("moss", Script(more: ",\"roughness\":\"wet\",\"bumps\":\"wet\"", boxes: "\n{\"name\":\"wet\",\"box\":\"noise\",\"from\":{\"at\":\"point.on\"},\"set\":{\"size\":0.5}}"));
        Assert.Empty(Scripts.ProblemsOf("moss"));
        using var level = new Level(_host);
        level.Do("""{"op":"create_box","name":"stone","min":[0,0,0],"max":[8,1,1],"material":"moss"}""");
        var scene = _host.Export.BuildScene(level.Document);
        Assert.Equal(["moss", "moss down", "moss up"], scene.Materials);
        Assert.All(scene.Materials, name => Assert.True(scene.Images.ContainsKey(name) && scene.Reflections.ContainsKey(name) && scene.Normals.ContainsKey(name)));

        // Eight metres long, so the picture is on it twice.
        var top = Assert.Single(scene.Nodes.SelectMany(node => node.Mesh?.Polygons ?? []), polygon => polygon.Material == "moss up");
        Assert.Equal(2, top.Corners.Max(corner => corner.Uv.X) - top.Corners.Min(corner => corner.Uv.X), 4);

        var color = StbImageSharp.ImageResult.FromMemory(scene.Images["moss up"].Content, StbImageSharp.ColorComponents.RedGreenBlueAlpha);
        Assert.Equal((255, 0, 0), (color.Data[0], color.Data[1], color.Data[2]));

        // Where it repeats, one side goes on where the other ends.
        var rough = StbImageSharp.ImageResult.FromMemory(scene.Reflections["moss"].Content, StbImageSharp.ColorComponents.RedGreenBlueAlpha);
        for (var i = 0; i < rough.Height; i++)
        {
            Assert.InRange(Math.Abs(Green(0, i) - Green(rough.Width - 1, i)), 0, 6);
            Assert.InRange(Math.Abs(Green(i, 0) - Green(i, rough.Height - 1)), 0, 6);
        }

        Assert.True(Enumerable.Range(0, rough.Width).Select(x => Green(x, 100)).Distinct().Count() > 50);
        foreach (var format in new[] { "glb", "obj" })
        {
            var whole = _host.Export.Export(level.Document, format);
            Assert.Contains(whole.Warnings, warning => warning.Contains("4 x 4 m"));

            // Beside a window it is made in small pieces, and comes out the same to the last bit.
            var (steps, count) = (_host.Export.Begin(level.Document.CopyToRead(), format), 0);
            while (steps.Next())
            {
                count++;
            }

            Assert.True(count > 50, $"Only {count} pieces.");
            Assert.Equal(whole.Files.Select(file => file.Name), steps.Result.Files.Select(file => file.Name));
            Assert.All(whole.Files.Zip(steps.Result.Files), pair => Assert.True(pair.First.Content.AsSpan().SequenceEqual(pair.Second.Content), pair.First.Name));
        }

        int Green(int x, int y)
        {
            return rough.Data[(y * rough.Width + x) * 4 + 1];
        }
    }
}
