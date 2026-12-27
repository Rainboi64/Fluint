//
// FinishedTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Rendering;
using Fluint.Layer.Ecs;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>A view that shows a finished picture has nothing in it but the level and what somebody is working on.</summary>
public sealed class FinishedTests : IDisposable
{
    private const LevelView Front = LevelView.Front, Space = LevelView.Perspective;

    private readonly MapDriver _map = new();

    public FinishedTests()
    {
        IReadOnlyList<ViewLookEntry> looks = ViewLooks.Among([.. _map.Host.Packet.GetInstances(), new MaterialsLook()]);
        _map.Map.Looks = new LookChoice(_map.Map, () => looks);
        _map.Box("crate", new Vector3(-1, -1, -1), new Vector3(1, 1, 1));
        _map.Session.Selection = LevelSelection.Empty;
        _map.Frame();
    }

    public void Dispose()
    {
        _map.Dispose();
    }

    private void Show(LevelView view, string look)
    {
        _map.Map.Looks!.Choose(_map.Of(view), look);
        _map.Frame();
    }

    private OthersTests.Paper Drawn(LevelView view)
    {
        var id = _map.Of(view);
        var pointer = _map.Map.PointedView == id ? _map.Map.Pointer : (Vector2?)null;
        var paper = new OthersTests.Paper(_map.Map.ViewOf(id)!) { Pointer = pointer };
        _map.Map.Draw(paper);
        return paper;
    }

    [Fact]
    public void OnlyALookThatSaysSoIsFinished()
    {
        Assert.Equal([ViewLooks.Materials], _map.Map.Looks!.All.Where(look => look.About.IsFinished).Select(look => look.Name));
        Assert.False(_map.Map.IsFinished(_map.Of(Space)));
        Show(Space, ViewLooks.Materials);
        Assert.Equal((true, false), (_map.Map.IsFinished(_map.Of(Space)), _map.Map.IsFinished(_map.Of(Front))));
    }

    [Fact]
    public void OneWorksInItLikeInEveryOtherLook()
    {
        Show(Front, ViewLooks.Materials);
        _map.Click(Front, new(0.5f, 0.5f, 0));
        Assert.Equal(["crate"], _map.Selected());

        var before = _map.Bounds("crate");
        _map.Drag(Front, new(0.5f, 0.5f, 0), new(3.5f, 2.5f, 0));
        Assert.NotEqual(before, _map.Bounds("crate"));

        _map.Press(Key.G);
        Assert.True(_map.Map.IsDragging);
        _map.Press(Key.Escape);
        Assert.False(_map.Map.IsDragging);

        _map.Press(Key.Delete);
        Assert.Empty(_map.Map.Scene.Objects);
    }

    [Fact]
    public void WhatItDoesNotShowCannotBeClicked()
    {
        var forms = _map.Host.Packet.GetInstances().OfType<IEntityCatalog>().SelectMany(catalog => catalog.Forms).ToList();
        _map.Map.FormOf = name => forms.Find(form => form.ClassName == name);
        _map.Box("area", new Vector3(4, -1, -1), new Vector3(6, 1, 1));
        _map.Do("""{"op":"set_entity","objects":["area"],"class":"trigger"}""");
        _map.Session.Selection = LevelSelection.Empty;
        _map.Click(Front, new(4, 0.5f, 0));
        Assert.NotEmpty(_map.Selected());
        _map.Session.Selection = LevelSelection.Empty;

        Show(Front, ViewLooks.Materials);
        foreach (var x in (float[])[4, 5])
        {
            _map.Click(Front, new(x, 0.5f, 0));
            Assert.Empty(_map.Selected());
        }
    }

    [Fact]
    public void ADragThatBeganInAnotherViewGoesOn()
    {
        _map.Click(Front, new(0.5f, 0.5f, 0));
        Show(LevelView.Top, ViewLooks.Materials);
        var before = _map.Bounds("crate");
        _map.Drag(_map.On(Front, new(0.5f, 0.5f, 0)), _map.On(LevelView.Top, Vector3.Zero));
        Assert.NotEqual(before, _map.Bounds("crate"));
    }

    [Fact]
    public void OnlyWhatSomebodyWorksOnIsDrawnOverIt()
    {
        var overlay = new Overlay();
        IReadOnlyList<IMapOverlay> overlays = [overlay];
        _map.Map.Overlays = () => overlays;
        _map.MoveTo(Front, new(8, 8, 0));
        Drawn(Front);
        Assert.Equal(1, overlay.Draws);

        Show(Front, ViewLooks.Materials);
        var paper = Drawn(Front);
        Assert.Equal((0, 0, 0), (paper.Lines, paper.Triangles, paper.Handles));
        Assert.Empty(paper.Texts);

        _map.Click(Front, new(0.5f, 0.5f, 0));
        paper = Drawn(Front);
        Assert.True(paper.Lines + paper.Triangles + paper.Handles > 0);
        Assert.Equal(1, overlay.Draws);
    }

    private sealed class Overlay : IMapOverlay
    {
        public int Draws { get; private set; }

        public void Draw(IMapContext context, IMapPainter painter)
        {
            Draws++;
        }
    }
}
