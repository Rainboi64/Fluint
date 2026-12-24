//
// RenderingTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Levels.Tests;

public class RenderingTests
{
    private const string Corner = """{"op": "create_box", "name": "box", "min": [0,0,0], "max": [1,2,3], "material": "red"}""";

    private static LevelImage Draw(Level level, LevelViewOptions options)
    {
        return level.Host.Renderer.Render(level.Document, options);
    }

    private static bool IsColored(LevelImage image, int x, int y)
    {
        var i = (y * image.Width + x) * 4;
        return Math.Abs(image.Pixels[i] - image.Pixels[i + 1]) > 12 || Math.Abs(image.Pixels[i + 1] - image.Pixels[i + 2]) > 12;
    }

    // Without a frame the focus fills 92 % of the picture. The box is put into one corner of a 10 m cube.
    [Theory]
    [InlineData(LevelView.Top, 40, 60)] // x to the right, z down: the box is at the upper left
    [InlineData(LevelView.Front, 40, 200)] // x to the right, y up: lower left
    [InlineData(LevelView.Left, 40, 200)] // z to the right, y up: lower left
    [InlineData(LevelView.Bottom, 40, 200)] // from below, x to the right, z up: lower left
    [InlineData(LevelView.Back, 200, 200)] // from behind, x to the left, y up: lower right
    [InlineData(LevelView.Right, 200, 200)] // z to the left, y up: lower right
    public void ViewsAreTheRightWayRound(LevelView view, int x, int y)
    {
        using var level = new Level();
        level.Do("""{"op": "create_box", "name": "box", "min": [0,0,0], "max": [4,4,4], "material": "red"}""");
        var image = Draw(level, new LevelViewOptions { View = view, Width = 240, Height = 240, Focus = new LevelBounds(Vector3.Zero, new Vector3(10, 10, 10)) });
        Assert.True(IsColored(image, x, y));
        Assert.False(IsColored(image, 240 - x, 240 - y));
        Assert.False(IsColored(image, 240 - x, y));
        Assert.False(IsColored(image, x, 240 - y));
    }

    [Fact]
    public void ASectionOpensTheRoom()
    {
        using var level = new Level();
        level.Do("""{"op": "create_room", "name": "room", "min": [0,0,0], "max": [4,3,4], "material": "", "floor_material": "wood"}""");
        var closed = Draw(level, new LevelViewOptions { View = LevelView.Top, Width = 200, Height = 200 });
        var open = Draw(level, new LevelViewOptions { View = LevelView.Top, Width = 200, Height = 200, Section = 1 });
        Assert.False(IsColored(closed, 90, 70));
        Assert.True(IsColored(open, 90, 70));
    }

    [Fact]
    public void TheSameLevelGivesTheSamePictureInAnotherContainer()
    {
        using var level = new Level();
        level.Do(Corner);
        using var other = new Level();
        other.Do(Corner);
        foreach (var view in Enum.GetValues<LevelView>())
        {
            Assert.Equal(Draw(level, new LevelViewOptions { View = view, Width = 300, Height = 300 }).Pixels,
                Draw(other, new LevelViewOptions { View = view, Width = 300, Height = 300 }).Pixels);
        }
    }

    [Fact]
    public void ThePngHoldsExactlyThePixels()
    {
        using var level = new Level();
        level.Do(Corner);
        var image = Draw(level, new LevelViewOptions { Width = 320, Height = 100 });
        var png = level.Host.Renderer.ToPng(image);

        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10], png[..8]);
        var data = new MemoryStream();
        for (var at = 8; at < png.Length;)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));
            var type = Encoding.ASCII.GetString(png, at + 4, 4);
            if (type == "IHDR")
            {
                Assert.Equal((320, 100), (BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at + 8)), BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at + 12))));
            }
            else if (type == "IDAT")
            {
                data.Write(png, at + 8, length);
            }

            at += length + 12;
        }

        data.Position = 0;
        using var zlib = new ZLibStream(data, CompressionMode.Decompress);
        var rows = new MemoryStream();
        zlib.CopyTo(rows);
        var raw = rows.ToArray();
        var stride = 320 * 4;
        for (var y = 0; y < 100; y++)
        {
            Assert.Equal(2, raw[y * (stride + 1)]); // The filter "difference to the row above".
            for (var x = 0; x < stride; x++)
            {
                var above = y > 0 ? image.Pixels[(y - 1) * stride + x] : 0;
                Assert.Equal(image.Pixels[y * stride + x], (byte)(raw[y * (stride + 1) + 1 + x] + above));
            }
        }
    }

    [Theory]
    [InlineData(LevelView.Top)]
    [InlineData(LevelView.Front)]
    [InlineData(LevelView.Left)]
    [InlineData(LevelView.Perspective)]
    public void AnEmptyLevelAndTinyPicturesWork(LevelView view)
    {
        using var level = new Level();
        Assert.Equal(64 * 64 * 4, Draw(level, new LevelViewOptions { View = view, Width = 64, Height = 64 }).Pixels.Length);
        level.Do("""{"op": "create_entity", "name": "one", "class": "x", "position": [5,5,5]}""");
        Draw(level, new LevelViewOptions { View = view, Width = 300, Height = 1000 });
    }

    [Fact]
    public void ACameraInsideTheGeometryWorks()
    {
        using var level = new Level();
        level.Do("""{"op": "create_room", "name": "room", "min": [0,0,0], "max": [4,3,4], "material": "brick"}""");
        var image = Draw(level, new LevelViewOptions { Width = 100, Height = 100, CameraPosition = new Vector3(2, 1.5f, 2), CameraTarget = new Vector3(3, 1.5f, 2) });
        Assert.True(IsColored(image, 50, 50));
        Draw(level, new LevelViewOptions { Width = 100, Height = 100, CameraPosition = new Vector3(2, 9, 2), CameraTarget = new Vector3(2, 0, 2) }); // Straight down.
    }

    [Fact]
    public void WhatCannotBeShownIsInTheNotes()
    {
        using var level = new Level();
        level.Do("""[{"op": "create_box", "name": "big", "min": [0,0,0], "max": [9,9,9]}, {"op": "create_box", "name": "inner", "min": [4,4,4], "max": [5,5,5]}, {"op": "create_entity", "name": "lamp", "class": "light", "position": [1, 20, 1]}]""");
        var notes = Draw(level, new LevelViewOptions { Section = 15 }).Notes;
        Assert.Contains(notes, note => note.Contains("inner"));
        Assert.Contains(notes, note => note.Contains("lamp"));
    }

    [Fact]
    public void ImpossibleOptionsAreRefused()
    {
        using var level = new Level();
        Assert.Throws<LevelEditException>(() => Draw(level, new LevelViewOptions { Width = 0 }));
        Assert.Throws<LevelEditException>(() => Draw(level, new LevelViewOptions { FieldOfView = float.NaN }));
        Assert.Throws<LevelEditException>(() => Draw(level, new LevelViewOptions { CameraPosition = Vector3.Zero, CameraTarget = Vector3.Zero }));
    }
}
