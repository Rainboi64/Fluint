//
// OpeningViewTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>A level can bring the view that it opens with.</summary>
public class OpeningViewTests
{
    private const string Set = """{"op": "set_opening_view", "position": [8, 5, 8], "target": [0, 1, 0]""";

    [Fact]
    public void ItIsASettingThatIsUndoneAndChangedInParts()
    {
        using var level = new Level();
        level.Do("""{"op": "create_box", "name": "box", "min": [0, 0, 0], "max": [1, 1, 1]}""");
        Assert.Null(level.Document.OpeningView);
        level.Do(Set + "}");
        var first = new OpeningView(new Vector3(8, 5, 8), new Vector3(0, 1, 0), OpeningView.UsualAngle);
        Assert.Equal(first, level.Document.OpeningView);
        Assert.Single(level.Document.Objects());

        level.Do("""{"op": "set_opening_view", "look": "materials", "angle": 40}""");
        Assert.Equal(first with { Angle = 40, Look = "materials" }, level.Document.OpeningView);
        level.Do("""{"op": "set_opening_view", "look": ""}""");
        Assert.Null(level.Document.OpeningView!.Value.Look);
        Assert.True(level.Host.Editor.Undo(level.Session).Ok);
        Assert.Equal("materials", level.Document.OpeningView!.Value.Look);

        level.Do("""{"op": "set_opening_view", "view": false}""");
        Assert.Null(level.Document.OpeningView);
        Assert.True(level.Host.Editor.Undo(level.Session).Ok);
        Assert.Equal(40, level.Document.OpeningView!.Value.Angle);
    }

    [Fact]
    public void ItIsSavedWithTheLevel()
    {
        var folder = Directory.CreateTempSubdirectory("fluint-view-").FullName;
        using var level = new Level(new TestHost(workspace: new LevelWorkspace(folder)));
        level.Do(Set + ""","look": "materials", "angle": 35}""");
        level.Host.Documents.Save(level.Document, "levels/seen.level");
        Assert.Contains("""
            "fluint.opening_view":{"position":[8,5,8],"target":[0,1,0],"angle":35,"look":"materials"}
            """, Encoding.UTF8.GetString(level.Host.Documents.ToBytes(level.Document)));
        Assert.Equal(new OpeningView(new Vector3(8, 5, 8), new Vector3(0, 1, 0), 35, "materials"), level.Host.Documents.Open("levels/seen.level").OpeningView);
        Directory.Delete(folder, true);
    }

    [Theory]
    [InlineData("""{"op": "set_opening_view"}""", "invalid_view")]
    [InlineData("""{"op": "set_opening_view", "look": "materials"}""", "invalid_view")]
    [InlineData("""{"op": "set_opening_view", "position": [1, 1, 1], "target": [1, 1, 1]}""", "invalid_view")]
    [InlineData("""{"op": "set_opening_view", "view": false, "look": "materials"}""", "invalid_view")]
    [InlineData("""{"op": "set_opening_view", "position": [1, 1, 1], "target": [0, 0, 0], "angle": 5}""", "out_of_range")]
    public void WhatIsNoViewIsRefused(string json, string code)
    {
        using var level = new Level();
        Assert.Equal(code, level.Fail(json).Code);
        Assert.Null(level.Document.OpeningView);
    }
}
