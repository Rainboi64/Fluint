//
// ObjectsTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using Fluint.Editor.Map.Panels;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.UI.Panels;
using Xunit;
using V3 = Fluint.Layer.Mathematics.Vector3;

namespace Fluint.Editor.Map.Tests;

/// <summary>The list of objects: how it is filtered, and what a row says.</summary>
[Collection("ImGui")] // ImGui has one current context for the whole process, so these take turns.
public sealed class ObjectsTests : IDisposable
{
    private readonly WindowLab _lab = new();

    public ObjectsTests()
    {
        Do(new { op = "create_box", name = "wall", min = new V3(0, 0, 0), max = new V3(4, 2.5f, 0.25f), material = "brick" });
        Do(new { op = "create_box", name = "pillar", min = new V3(5, 0, 0), max = new V3(5.5f, 2.5f, 0.5f), material = "brick" });
        Do(new { op = "create_box", name = "Brick shelf", min = new V3(0, 0, 5), max = new V3(2, 1, 5.5f), material = "oak" });
        Do(new { op = "create_entity", @class = "light", name = "lamp", position = new V3(1, 2, 3) });
        Do(new { op = "group", name = "house", objects = new[] { "wall", "pillar" } });
    }

    private MapController Map => _lab.Map;

    public void Dispose()
    {
        _lab.Dispose();
    }

    [Theory]
    [InlineData("brick", "wall,pillar,Brick shelf")]
    [InlineData("brick w>2", "wall")]
    [InlineData("BRICK, w > 1 , h<=1", "Brick shelf")]
    [InlineData("w>=2", "wall,Brick shelf")]
    [InlineData("h=2.5", "wall,pillar")]
    [InlineData("h=2.5 d<0.3m", "wall")]
    [InlineData("light", "lamp")]
    [InlineData("house", "house")]
    [InlineData("oak h>", "Brick shelf")] // Not typed to the end.
    [InlineData("w", "wall")] // A word, because nothing follows.
    [InlineData("w>2 lamp", "")]
    public void AWordIsANameAClassOrAMaterial_AndSizesCanBeCompared(string text, string expected)
    {
        var filter = new ObjectFilter(text);
        Assert.Equal(expected.Split(',', StringSplitOptions.RemoveEmptyEntries).Order(), Map.Scene.Objects.Where(filter.Matches).Select(item => item.Name).Order());
    }

    [Fact]
    public void WhatIsFoundIsShownInItsGroup_AndCanBeSelectedAtOnce()
    {
        Use("panel-set", new { panel = "map.objects", control = "search", value = "brick w<1" });
        Assert.Equal(["house", "pillar"], Rows().Select(row => row.Label));

        Use("panel-press", new { panel = "map.objects", control = "found" });
        Assert.Equal(["pillar"], Map.Session.SelectedObjects().Select(Map.Document.NameOf));

        Use("panel-set", new { panel = "map.objects", control = "search", value = "" });
        Assert.Equal("2", Rows().Single(row => row.Label == "house").Look?.End);
        Assert.NotNull(Rows().Single(row => row.Label == "Brick shelf").Look?.Swatch);
        Assert.Null(Rows().Single(row => row.Label == "lamp").Look?.Swatch);
    }

    [Fact]
    public void FiftyThousandObjectsAreFilteredWithinAFrameOrTwo()
    {
        var pieces = Map.Scene.Objects.Where(item => item.HasGeometry).ToList();
        List<SceneObject> many = [.. Enumerable.Range(0, 50_000).Select(i => pieces[i % pieces.Count])];
        var filter = new ObjectFilter("brick w>2");
        _ = many.Count(filter.Matches);
        var (count, watch) = (0, Stopwatch.StartNew());
        var work = Measured.Bytes(() => count = many.Count(filter.Matches));
        Assert.Equal(12_500, count);
        Assert.InRange(work, 0, 3_000_000);
        Measured.Under(200, watch.ElapsedMilliseconds, "50,000 objects"); // It takes about 5 ms.
    }

    private List<PanelControl> Rows()
    {
        return [.. _lab.Panels.Read("map.objects").Controls.Where(control => control.Kind == PanelControlKind.Row)];
    }

    private void Use(string command, object arguments)
    {
        var answer = _lab.Ask(command, arguments);
        Assert.True(answer.Status == CommandStatus.Success, answer.Message);
        _lab.Frame(2);
    }

    private void Do(object request)
    {
        var result = Map.Editor.ExecuteJson(Map.Session, LevelJson.Serialize(request));
        Assert.True(result.Ok, result.Error?.Message);
        _lab.Frame(2);
    }
}
