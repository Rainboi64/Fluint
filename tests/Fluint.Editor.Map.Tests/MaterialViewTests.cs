//
// MaterialViewTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Rendering;
using Fluint.Editor.Map.Ui;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>The images of materials in the 3D view, with a graphics card that only remembers what it was given.</summary>
public sealed class MaterialViewTests : IDisposable
{
    private readonly ThemeTests.FakeGraphics _graphics = new();
    private readonly IMaterialImages _images;
    private readonly MapDriver _map = new();
    private readonly MapRenderer _renderer;

    public MaterialViewTests()
    {
        _images = _map.Host.Packet.GetSingleton<IMaterialImages>();
        _renderer = new MapRenderer(_graphics.Factory, _map.Host.Packet.GetSingleton<IMaterialPalette>(), new Palette(new ThemeValues()), _images);
    }

    public void Dispose()
    {
        _renderer.Dispose();
        _map.Dispose();
    }

    private void Material(string name, int side = 4)
    {
        var pixels = new byte[side * side * 4];
        Array.Fill(pixels, (byte)255);
        _map.Host.Project.Write($"textures/{name}.png", _map.Host.Renderer.ToPng(new LevelImage(side, side, pixels, [])));
        _map.Host.Project.Write($"materials/{name}.material",
            System.Text.Encoding.UTF8.GetBytes($$$"""{"fluint_material": 1, "surface": {"image": "textures/{{{name}}}.png", "width": 2, "height": 0.5}}"""));
    }

    private void Do(string edit)
    {
        var result = _map.Host.Editor.ExecuteJson(_map.Session, edit);
        Assert.True(result.Ok, result.Error?.Message);
    }

    private void Draw(int frames = 1)
    {
        for (var i = 0; i < frames; i++)
        {
            _map.Frame();
            _renderer.Update(_map.Map.Scene, new Palette(new ThemeValues()), [], [], StableId.None);
            _renderer.Draw(_map.Map.ViewOf(LevelView.Perspective.Id())!, new Vector2(1, 1), 1);
        }
    }

    private void DrawUntil(int textures)
    {
        Draw();
        Patient.Until(() => _renderer.Textures.Count == textures, () => Draw(), () => $"{_renderer.Textures.Count}", $"there are {textures} textures");
    }

    [Fact]
    public void OnlyFacesWithAnImageAreDrawnAnotherWay()
    {
        Do("""{"op":"create_box","name":"plain","min":[0,0,0],"max":[1,1,1],"material":"wood"}""");
        Draw();
        var before = _graphics.Faces();
        Assert.Empty(_graphics.Skins());

        Material("brick");
        Do("""{"op":"create_box","name":"wall","min":[3,0,0],"max":[4,1,1],"material":"brick"}""");
        DrawUntil(1);
        Assert.Equal(before, _graphics.Faces());
        Assert.Equal(36, _graphics.Skins().Length);
        Assert.Equal(Vector4.One, _renderer.Textures.Of("brick").Tint);
    }

    [Fact]
    public void NothingIsDrawnAgainWhenNothingChanges()
    {
        Material("brick");
        Do("""{"op":"create_box","min":[0,0,0],"max":[1,1,1],"material":"brick"}""");
        DrawUntil(1);
        Draw(3);
        var work = _renderer.Work;
        Draw(5);
        Assert.Equal(work, _renderer.Work);
    }

    [Fact]
    public void TexturesThatNothingShowsAreFreed()
    {
        Material("brick");
        Material("planks");
        Do("""{"op":"create_box","name":"a","min":[0,0,0],"max":[1,1,1],"material":"brick"}""");
        Do("""{"op":"create_box","name":"b","min":[2,0,0],"max":[3,1,1],"material":"planks"}""");
        DrawUntil(2);
        Do("""{"op":"delete","objects":["b"]}""");
        Draw(2);
        Assert.Equal(1, _renderer.Textures.Count);
        Do("""{"op":"set_material","objects":["a"],"material":"wood"}""");
        Draw(2);
        Assert.Equal(0, _renderer.Textures.Count);
        Assert.Empty(_graphics.Skins());
    }

    [Fact]
    public void ADamagedFileShowsTheColour_AndARepairedOneTheImage()
    {
        Material("brick");
        Do("""{"op":"create_box","min":[0,0,0],"max":[1,1,1],"material":"brick"}""");
        DrawUntil(1);
        _map.Host.Project.Write("textures/brick.png", [1, 2, 3]);
        DrawUntil(0);
        var color = _map.Host.Packet.GetSingleton<IMaterialPalette>().ColorOf(_map.Document, "brick");
        Assert.Equal(new Vector4(color.R, color.G, color.B, 255) / 255f, _renderer.Textures.Of("brick").Tint);
        Draw(2);
        Assert.Contains("brick.png", _map.Map.Message.Text);
        Material("brick", 8);
        DrawUntil(1);
        Assert.Equal(Vector4.One, _renderer.Textures.Of("brick").Tint);
    }

    [Fact]
    public void ManyLargeImagesArriveOverSeveralFrames()
    {
        for (var i = 0; i < 4; i++)
        {
            Material($"wall{i}", 1024);
            Do($$"""{"op":"create_box","min":[{{i * 2}},0,0],"max":[{{i * 2 + 1}},1,1],"material":"wall{{i}}"}""");
            _images.Load($"wall{i}");
        }

        Draw();
        Assert.Equal(2, _renderer.Textures.Count); // 4 MB each, 8 MB per frame.
        Draw();
        Assert.Equal(4, _renderer.Textures.Count);
    }

    [Fact]
    public void WallsSideBySideContinueThePattern_AndUndoBringsItBack()
    {
        Material("brick");
        Do("""{"op":"create_box","name":"a","min":[0.3,0,0],"max":[1.5,1,1],"material":"brick"}""");
        Do("""{"op":"create_box","name":"b","min":[1.5,0,0],"max":[4,2,1],"material":"brick"}""");
        DrawUntil(1);
        // Every corner of the south sides says the same about where the image is: two metres wide, half a metre high.
        var south = _graphics.Skins().Where(corner => corner.Normal == new Vector3(0, 0, 1)).ToList();
        Assert.Equal(12, south.Count);
        Assert.All(south, corner => Assert.True(IsWhole(corner.Texture.X - corner.Position.X / 2) && IsWhole(corner.Texture.Y + corner.Position.Y / 0.5f), $"{corner.Position} {corner.Texture}"));

        var before = Places();
        Do("""{"op":"group","objects":["a","b"],"name":"house"}""");
        var steps = _map.Session.History.Undo.Count;
        Do("""{"op":"rotate","objects":["house"],"axis":"y","degrees":90,"pivot":[0,0,0]}""");
        Draw(2);
        Assert.Equal(steps + 1, _map.Session.History.Undo.Count);
        Assert.Equal(before.Count, Places().Count);
        _map.Host.Editor.Undo(_map.Session);
        Draw(2);
        Assert.Equal(before, Places());
    }

    [Fact]
    public void WhatHasGrownShowsImagesInTheView_InPicturesAndInExports()
    {
        _map.Host.Project.Write("scripts/post.script", """
            {"fluint_script":1}
            {"name":"foot","box":"grow-from-point","then":"post"}
            {"name":"post","box":"make-block","set":{"long":4,"thick":1,"material":"bark"},"from":{"at":"foot.place"},"then":"arms"}
            {"name":"arms","box":"repeat","set":{"times":2},"then":{"each":"arm"}}
            {"name":"around","box":"times","set":{"b":180},"from":{"a":"arms.number"}}
            {"name":"aside","box":"turn","set":{"tilt":90},"from":{"from":"post.top","around":"around"}}
            {"name":"arm","box":"make-block","set":{"long":3,"thick":0.6,"material":"wood"},"from":{"at":"aside"}}
            """u8.ToArray());
        Do("""{"op":"grow","script":"post","name":"post","position":[0,0,0]}""");
        _map.Host.Packet.GetSingleton<IPrefabs>().Update(_map.Document, TimeSpan.MaxValue);
        var plain = Picture();
        Material("bark");
        DrawUntil(1);
        Assert.Equal(36, CornersWithImage());
        Assert.NotEqual(plain, Picture()); // Bark is brown by its name, and the image is white.

        // One that was changed by hand, and that leans.
        Do("""{"op":"change_piece","object":"post","pieces":["arm 1"],"material":"bark"}""");
        Draw(3);
        Assert.Equal(72, CornersWithImage());

        // The pattern goes along with each piece, two metres wide and half a metre high, however it leans.
        var arm = Assert.Single(_map.Document.PiecesOf(_map.Document.FindByName("post.arm 1")[0]));
        Assert.Equal(Pose.Identity, arm.TexturePose);

        var export = _map.Host.Packet.GetSingleton<ILevelExport>();
        var scene = export.BuildScene(_map.Document);
        Assert.Equal(["bark"], scene.Images.Keys);
        Assert.Contains(export.Export(_map.Document, "gltf").Files, file => file.Name.EndsWith(".png", StringComparison.Ordinal));

        byte[] Picture()
        {
            return _map.Host.Renderer.Render(_map.Document, new LevelViewOptions { View = LevelView.Front, Width = 100, Height = 100, Labels = LevelLabels.None }).Pixels;
        }
    }

    // Blocks by hand, and the boxes of everything else.
    private int CornersWithImage()
    {
        return _graphics.Skins().Length + _renderer.Geometry.Things.All.SelectMany(thing => thing.Shape.Boxes.Select(box => thing.Shape.Materials[box.Material]))
            .Count(material => _images.Find(material) != null) * 36;
    }

    private List<(float, float)> Places()
    {
        return [.. _graphics.Skins().Select(corner => (corner.Texture.X, corner.Texture.Y)).Order()];
    }

    private static bool IsWhole(float value)
    {
        return MathF.Abs(value - MathF.Round(value)) < 1e-4f;
    }
}
