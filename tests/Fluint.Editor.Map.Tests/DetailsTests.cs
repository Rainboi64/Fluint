//
// DetailsTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Panels;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.UI.Panels;
using Xunit;
using V3 = Fluint.Layer.Mathematics.Vector3;

namespace Fluint.Editor.Map.Tests;

/// <summary>Where the selected things are, how large and how they are turned: read and changed in the Details panel.</summary>
[Collection("ImGui")] // ImGui has one current context for the whole process, so these take turns.
public sealed class DetailsTests : IDisposable
{
    private readonly WindowLab _lab = new();

    public DetailsTests()
    {
        Do(new { op = "create_box", name = "low", min = new V3(0, 0, 0), max = new V3(2, 1, 3) });
        Do(new { op = "create_box", name = "high", min = new V3(5, 0, 0), max = new V3(6, 4, 3) });
    }

    private MapController Map => _lab.Map;

    public void Dispose()
    {
        _lab.Dispose();
    }

    [Fact]
    public void TheSizesOnTheDrawingCanBeTyped()
    {
        Select("low");
        Assert.Equal(["Width", "Height", "Depth"], Controls("size.").Select(control => control.Label));
        Assert.Contains(Controls("drawing."), control => control.Value as string == "2 × 1 × 3 m");

        Set("size.", 0, "2.5+0.25");
        Set("size.", 1, "*2");

        Assert.Equal(new LevelBounds(new V3(0, 0, 0), new V3(2.75f, 2, 3)), BoundsOf("low"));
        _lab.Frame(3); // Also draws it.
    }

    [Fact]
    public void WithMany_WhatIsCommonShows_AndTypingSetsAllOrChangesEach()
    {
        Select("low", "high");
        Assert.Equal([null, 0.0, 0.0], Controls("position.").Select(control => control.Value));
        Assert.Equal([null, null, 3.0], Controls("size.").Select(control => control.Value));

        Set("position.", 0, "+1");
        Assert.Equal((1f, 6f), (BoundsOf("low").Min.X, BoundsOf("high").Min.X));
        Set("position.", 0, "3");
        Assert.Equal((3f, 3f), (BoundsOf("low").Min.X, BoundsOf("high").Min.X));
        Set("size.", 1, "*2");
        Assert.Equal((2f, 8f), (BoundsOf("low").Size.Y, BoundsOf("high").Size.Y));

        // Each was one step, however many things it was about.
        Map.Actions.Undo();
        Map.Actions.Undo();
        Map.Actions.Undo();
        _lab.Frame(2);
        Assert.Equal((0f, 5f, 4f), (BoundsOf("low").Min.X, BoundsOf("high").Min.X, BoundsOf("high").Size.Y));
    }

    [Fact]
    public void ATurnIsAroundItsOwnMiddle_AndReadsAsItWasTyped()
    {
        Select("low");
        Set("turn.", 1, "90");
        Assert.True(Near(new V3(-0.5f, 0, 0.5f), BoundsOf("low").Min), $"{BoundsOf("low")}");
        Assert.True(Near(new V3(3, 1, 2), BoundsOf("low").Size), $"{BoundsOf("low")}");
        Set("turn.", 1, "+45");
        Assert.Equal([0.0, 135.0, 0.0], Controls("turn.").Select(control => control.Value));
        Set("turn.", 0, "30");
        Set("turn.", 2, "-20");
        Assert.Equal([30.0, 135.0, -20.0], Controls("turn.").Select(control => Math.Round(Convert.ToDouble(control.Value), 2)));
        Set("turn.", 0, "0");
        Set("turn.", 1, "0");
        Set("turn.", 2, "0");
        Assert.True(Near(new V3(2, 1, 3), BoundsOf("low").Size), $"{BoundsOf("low")}");
    }

    [Fact]
    public void AnEntityHasAPlaceButNoSize_AndAGroupHasBoth()
    {
        Do(new { op = "create_entity", @class = "light", name = "lamp", position = new V3(1, 2, 3) });
        Select("lamp");
        Assert.Empty(Controls("size."));
        Assert.Equal([1.0, 2.0, 3.0], Controls("position.").Select(control => control.Value));

        Do(new { op = "group", name = "house", objects = new[] { "low", "high" } });
        Select("house");
        Set("size.", 0, "12");
        Assert.Equal((4f, 2f), (BoundsOf("low").Size.X, BoundsOf("high").Size.X));
    }

    [Fact]
    public void OnlyWhatCanBeSeenIsOnTheDrawing_AndALotOfItIsNoTrouble()
    {
        var steps = Enumerable.Range(0, 2000).Select(i => (object)new { op = "create_box", name = $"part {i}", min = new V3(i, 0, 0), max = new V3(i + 0.5f, 1, 1) })
            .Append(new { op = "group", name = "row", objects = Enumerable.Range(0, 2000).Select(i => $"part {i}").ToArray() }).ToArray();
        Do(steps);
        Select("row");
        var parts = Map.Scene.Objects.Where(item => item.HasGeometry && item.Name.StartsWith("part", StringComparison.Ordinal)).ToList();
        var paper = new Paper();
        ObjectDrawing.Of(parts, BoundsOf("part 0")).Draw(paper, default, new Layer.Mathematics.Vector2(100, 100));
        Assert.InRange(paper.Areas, 3, 900); // Three sides of each that is on it.
    }

    private static bool Near(V3 one, V3 other)
    {
        return (one - other).Length() < 1e-3f;
    }

    private void Do(object request)
    {
        var result = Map.Editor.ExecuteJson(Map.Session, LevelJson.Serialize(request));
        Assert.True(result.Ok, result.Error?.Message);
        _lab.Frame(2);
    }

    private void Select(params string[] names)
    {
        Map.Session.Selection = LevelSelection.Of(names.Select(name => Map.Scene.Objects.Single(item => item.Name == name).Id));
        _lab.Frame(4);
    }

    private LevelBounds BoundsOf(string name)
    {
        return Map.Document.BoundsOf(Assert.Single(Map.Document.FindByName(name)))!.Value;
    }

    private List<PanelControl> Controls(string start)
    {
        return [.. _lab.Panels.Read("map.details").Controls.Where(control => control.Kind is PanelControlKind.Number or PanelControlKind.Canvas && control.Id?.StartsWith(start, StringComparison.Ordinal) == true)];
    }

    private void Set(string start, int place, string value)
    {
        var answer = _lab.Ask("panel-set", new { panel = "map.details", control = Controls(start)[place].Id, value });
        Assert.True(answer.Status == CommandStatus.Success, answer.Message);
        _lab.Frame(2);
    }

    private sealed class Paper : ICanvas
    {
        public int Areas { get; private set; }

        public Layer.Mathematics.Vector2 Size => new(100, 100);

        public Layer.Mathematics.Vector2? Pointer => null;

        public bool IsHeld => false;

        public Layer.Mathematics.Vector2 Position => default;

        public Layer.Mathematics.Vector2 Scale => new(1, 1);

        public void Area(ReadOnlySpan<Layer.Mathematics.Vector2> corners, CanvasColor color)
        {
            Areas++;
        }

        public void Line(Layer.Mathematics.Vector2 from, Layer.Mathematics.Vector2 to, CanvasColor color, float width = 1.5f) { }

        public void Rectangle(Layer.Mathematics.Vector2 from, Layer.Mathematics.Vector2 to, CanvasColor color, bool dashed = false) { }

        public void Triangle(Layer.Mathematics.Vector2 a, Layer.Mathematics.Vector2 b, Layer.Mathematics.Vector2 c, CanvasColor color) { }

        public void Handle(Layer.Mathematics.Vector2 center, CanvasColor color, bool isHot, bool round = false) { }

        public void Label(Layer.Mathematics.Vector2 center, string text, CanvasColor color) { }

        public void Fill(Layer.Mathematics.Vector2 from, Layer.Mathematics.Vector2 to, CanvasColor color, float opacity = 1, float rounding = 0) { }

        public void Text(Layer.Mathematics.Vector2 at, string text, CanvasColor color, float size = 13) { }

        public float WidthOf(string text, float size = 13)
        {
            return text.Length * 7;
        }

        public void Image(Fluint.Layer.Graphics.API.TextureView picture, Layer.Mathematics.Vector2 from, Layer.Mathematics.Vector2 to) { }
    }
}
