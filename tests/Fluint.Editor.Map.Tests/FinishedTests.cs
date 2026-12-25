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
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Machines.Editor;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>A view that shows a finished picture has nothing in it that belongs to the work, and nobody works in it.</summary>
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
        Assert.Equal(["blueprint"], _map.Map.Looks!.All.Where(look => look.About.HasClearMarks).Select(look => look.Name));
        Assert.False(_map.Map.IsFinished(_map.Of(Space)));
        Show(Space, ViewLooks.Materials);
        Assert.Equal((true, false), (_map.Map.IsFinished(_map.Of(Space)), _map.Map.IsFinished(_map.Of(Front))));
    }

    [Fact]
    public void AClickSelectsNothing_AndSaysOnceWhereOneCanWork()
    {
        Show(Front, ViewLooks.Materials);
        _map.Click(Front, new(0.5f, 0.5f, 0));
        Assert.Empty(_map.Selected());
        Assert.Equal("Render only shows. L goes to Sketch.", _map.Map.Message.Text);
        Assert.False(_map.Map.Message.IsProblem);

        _map.Map.Say("something else");
        _map.Click(Front, new(0.5f, 0.5f, 0));
        Assert.Equal("something else", _map.Map.Message.Text);

        // What it says about the key is true.
        _map.Press(Key.L);
        Assert.Equal(ViewLooks.Spatial, _map.Map.State.LookOf(_map.Of(Front)));
        _map.Click(Front, new(0.5f, 0.5f, 0));
        Assert.Equal(["crate"], _map.Selected());
    }

    [Fact]
    public void NoToolAndNoKeyChangesTheLevel_ButTheCameraMoves()
    {
        _map.Click(Front, new(0.5f, 0.5f, 0));
        Assert.Equal(["crate"], _map.Selected());
        Show(Front, ViewLooks.Materials);
        var revision = _map.Document.Revision;
        _map.Drag(Front, new(0.5f, 0.5f, 0), new(3, 2, 0));
        foreach (var key in (Key[])[Key.G, Key.R, Key.S])
        {
            _map.Map.Say("");
            _map.Press(key);
            Assert.StartsWith("Render only shows.", _map.Map.Message.Text);
            Assert.False(_map.Map.IsDragging);
        }

        Assert.Equal((revision, ""), (_map.Document.Revision, _map.Map.Hint));
        Assert.Equal((false, StableId.None, null), (_map.Map.HasPointer, _map.Map.Hovered, _map.Map.Cursor));

        var before = _map.Map.ViewOf(_map.Of(Front))!.Camera;
        _map.Wheel(3);
        Assert.NotEqual(before, _map.Map.ViewOf(_map.Of(Front))!.Camera);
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
    public void NothingIsDrawnOverIt_ExceptWhatAsksForIt()
    {
        var (work, shown) = (new Overlay(false), new Overlay(true));
        IReadOnlyList<IMapOverlay> overlays = [work, shown];
        _map.Map.Overlays = () => overlays;
        _map.Click(Front, new(0.5f, 0.5f, 0));
        _map.MoveTo(Front, new(0.5f, 0.5f, 0));
        var before = Drawn(Front);
        Assert.True(before.Lines + before.Triangles + before.Handles > 0);
        Assert.Equal((1, 1), (work.Draws, shown.Draws));

        Show(Front, ViewLooks.Materials);
        var paper = Drawn(Front);
        Assert.Equal((0, 0, 0), (paper.Lines, paper.Triangles, paper.Handles));
        Assert.Empty(paper.Texts);
        Assert.Equal((1, 2), (work.Draws, shown.Draws));
    }

    [Fact]
    public void AMachineRunsInIt_WithButtonsOnlyNearTheMouse()
    {
        var overlay = new MachineOverlay(_map.Host.Packet.GetSingleton<ILevelRunner>(), _map.Host.Packet.GetSingleton<ILooseThings>());
        IReadOnlyList<IMapOverlay> overlays = [overlay];
        _map.Map.Overlays = () => overlays;
        Assert.True(_map.Host.Editor.ExecuteJson(_map.Session, """{"op":"create_joint","kind":"hinge","name":"turn","part":"crate","at":[0,0,0],"axis":[0,0,1],"speed":60}""").Ok);
        _map.Session.Selection = LevelSelection.Empty;
        _map.Frame();
        var faint = Drawn(Front).Lines;
        Show(Front, "blueprint");
        Assert.True(Drawn(Front).Lines > faint);

        Show(Front, ViewLooks.Materials);
        var bar = _map.Map.State.Panes[_map.Of(Front)].Position + new Vector2(199, 20);
        _map.Input.MouseLocation = bar + new Vector2(0, 150);
        _map.Frame();
        Assert.Equal((0, 0), (Drawn(Front).Lines, Drawn(Front).Fills.Count));
        _map.Input.MouseLocation = bar + new Vector2(0, 40);
        _map.Frame();
        Assert.NotEmpty(Drawn(Front).Fills);

        _map.Input.MouseLocation = bar;
        _map.Frame();
        _map.Input.Press(MouseButton.Left);
        _map.Frame();
        _map.Input.Release(MouseButton.Left);
        _map.Frame();
        Assert.Equal(MotionState.Playing, _map.Document.Motion.State);

        // The mark of the joint is not there, so a click does not find it.
        _map.Click(Front, Vector3.Zero);
        Assert.Empty(_map.Selected());
    }

    private sealed class Overlay(bool isForFinished) : IMapOverlay
    {
        public int Draws { get; private set; }

        public bool IsForFinished => isForFinished;

        public void Draw(IMapContext context, IMapPainter painter)
        {
            Draws++;
        }
    }
}
