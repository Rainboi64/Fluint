//
// RepeatToolTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Scene;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Ecs;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>Repeating with the mouse, the wheel and the keys, and changing it afterwards with its handles.</summary>
public sealed class RepeatToolTests : IDisposable
{
    private readonly MapDriver _map = new(tools: [new SelectTool(), new BlockTool(), new RepeatTool()]);

    /// <summary>A box "a" from (0, 0, 0) to (1, 1, 1), selected.</summary>
    public RepeatToolTests()
    {
        IMapOverlay[] overlays = [new RepeatHandles()];
        _map.Map.Overlays = () => overlays;
        _map.Box("a", Vector3.Zero, Vector3.One);
        Select("a");
        _steps = Steps;
    }

    private readonly int _steps;

    private int Steps => _map.Session.History.Undo.Count;

    private Entity Only => Assert.Single(_map.Document.Registry.Entities.ToArray().Where(entity => _map.Document.Registry.Has<Repeat>(entity)));

    private Repeat Numbers => _map.Document.Registry.TryGet<Repeat>(Only, out var numbers) ? numbers : default;

    private Vector3 Way => _map.Document.PoseOf(Only).DirectionToWorld(Numbers.Step).ToVector3();

    public void Dispose()
    {
        _map.Dispose();
    }

    private void Select(string name)
    {
        _map.Session.Selection = LevelSelection.Of(_map.Document.IdOf(_map.Document.FindByName(name).Single()));
        _map.Frame();
    }

    // The mouse goes to a point, and the tool begins there.
    private void Begin(RepeatKind kind, LevelView view, Vector3 at)
    {
        _map.MoveTo(view, new Vector3(0.5f, 0.5f, 0.5f));
        for (var i = 0; i <= (int)kind; i++)
        {
            _map.Press(Key.M);
        }

        _map.MoveTo(view, at);
        _map.Frame();
    }

    private void Digits(params Key[] keys)
    {
        foreach (var key in keys)
        {
            _map.Press(key);
        }
    }

    private int NoRepeats()
    {
        return _map.Document.Registry.Entities.ToArray().Count(entity => _map.Document.Registry.Has<Repeat>(entity));
    }

    [Fact]
    public void ARowFollowsTheMouse_AndAClickMakesItOneStepThatCanBeUndone()
    {
        Begin(RepeatKind.Row, LevelView.Top, new Vector3(2.5f, 0, 0.6f));
        MapDriver.Near(new Vector3(2, 0, 0), Way);
        Assert.Equal(3, Numbers.Count);

        _map.MoveTo(LevelView.Top, new Vector3(0.6f, 0, -2.5f)); // North of it.
        MapDriver.Near(new Vector3(0, 0, -3), Way);
        Assert.Equal(_steps, Steps);

        _map.Click(LevelView.Top, new Vector3(0.6f, 0, -2.5f));
        Assert.Equal(_steps + 1, Steps);
        Assert.Equal(SelectTool.ToolId, _map.Map.State.Tool);
        Assert.Equal(_map.Document.IdOf(Only), Assert.Single(_map.Session.Selection.Objects));
        Assert.Null(_map.Session.History.Transaction);

        _map.Host.Editor.Undo(_map.Session);
        Assert.Equal(0, NoRepeats());
        MapDriver.Near(new LevelBounds(Vector3.Zero, Vector3.One), _map.Bounds("a"));
        _map.Host.Editor.Redo(_map.Session);
        MapDriver.Near(new Vector3(0, 0, -3), Way);
    }

    [Fact]
    public void EscLeavesNothing()
    {
        Begin(RepeatKind.Row, LevelView.Top, new Vector3(3, 0, 0.5f));
        Assert.Equal(1, NoRepeats());
        _map.Press(Key.Escape);
        Assert.Equal((0, _steps, SelectTool.ToolId), (NoRepeats(), Steps, _map.Map.State.Tool));
        Assert.Null(_map.Session.History.Transaction);
        Assert.Equal(["a"], _map.Selected());
    }

    [Fact]
    public void DigitsAndScrollingChangeTheDistance_AndAfterNHowMany()
    {
        Begin(RepeatKind.Row, LevelView.Top, new Vector3(3, 0, 0.5f));
        Digits(Key.D2, Key.Period, Key.D5);
        MapDriver.Near(new Vector3(2.5f, 0, 0), Way);

        _map.Press(Key.N);
        Digits(Key.D1, Key.D2);
        Assert.Equal(12, Numbers.Count);
        MapDriver.Near(new Vector3(2.5f, 0, 0), Way);
        _map.Wheel(1);
        _map.Frame();
        Assert.Equal(13, Numbers.Count);
        _map.Wheel(-1);
        _map.Frame();
        Assert.Equal(12, Numbers.Count);

        _map.Press(Key.Enter);
        Assert.Equal((12, _steps + 1), (Numbers.Count, Steps));
    }

    [Fact]
    public void AScrolledDistanceStaysUntilTheMouseGoesOn()
    {
        Begin(RepeatKind.Row, LevelView.Top, new Vector3(3, 0, 0.5f));
        var before = Way.X;
        _map.Wheel(1);
        _map.Frame(3);
        Assert.True(Way.X > before);
        _map.MoveTo(LevelView.Top, new Vector3(4.5f, 0, 0.5f));
        MapDriver.Near(new Vector3(4, 0, 0), Way);
    }

    [Fact]
    public void AGridGoesWhereTheMouseIs()
    {
        Begin(RepeatKind.Grid, LevelView.Top, new Vector3(2.5f, 0, -1.5f));
        Assert.Equal((RepeatKind.Grid, 3, 1, 3), (Numbers.Kind, Numbers.Count, Numbers.CountY, Numbers.CountZ));
        MapDriver.Near(new Vector3(2, 0, -2), Way);

        _map.Press(Key.N);
        Digits(Key.D5);
        _map.Press(Key.N);
        Digits(Key.D2);
        _map.Press(Key.Enter);
        Assert.Equal((5, 1, 2), (Numbers.Count, Numbers.CountY, Numbers.CountZ));
    }

    [Fact]
    public void InAViewFromTheFrontAGridHasFloors()
    {
        Begin(RepeatKind.Grid, LevelView.Front, new Vector3(2.5f, 3.5f, 0));
        Assert.Equal((3, 3, 1), (Numbers.Count, Numbers.CountY, Numbers.CountZ));
        MapDriver.Near(new Vector3(2, 3, 0), Way);
    }

    [Fact]
    public void AroundAnAxisTheMouseSaysWhereTheAxisIs()
    {
        Begin(RepeatKind.Around, LevelView.Top, new Vector3(-3, 0, 0.5f));
        Assert.Equal((RepeatKind.Around, 6, 360f), (Numbers.Kind, Numbers.Count, Numbers.Angle));
        var frame = _map.Document.PoseOf(Only);
        Assert.Equal(-3, frame.Position.X, 0.001f);
        Assert.Equal(0.5f, frame.Position.Z, 0.51f);
        MapDriver.Near(new Vector3(0, 1, 0), frame.DirectionToWorld(new Double3(0, 1, 0)).ToVector3());

        Digits(Key.D8);
        Assert.Equal(8, Numbers.Count);
        _map.Press(Key.N);
        Digits(Key.D9, Key.D0);
        Assert.Equal((8, 90f), (Numbers.Count, Numbers.Angle));
    }

    [Fact]
    public void AMirrorStandsWhereTheMouseIs()
    {
        Begin(RepeatKind.Mirror, LevelView.Top, new Vector3(3, 0, 0.5f));
        Assert.Equal(RepeatKind.Mirror, Numbers.Kind);
        _map.Press(Key.Enter);
        var others = _map.Document.Repeats.Of(Only)!;
        MapDriver.Near(new Vector3(5, 0, 0), others.Bounds!.Value.Min);
    }

    [Fact]
    public void AKeyForAnAxisHoldsTheDirection()
    {
        Begin(RepeatKind.Row, LevelView.Top, new Vector3(3.5f, 0, 1.5f));
        _map.Press(Key.Z);
        Assert.Equal((0f, 0f), (Way.X, Way.Y));
        Assert.True(Way.Z > 0);
        _map.Press(Key.Z);
        Assert.True(Way.X > 0);
    }

    [Fact]
    public void ItSaysWhatTheKeysDo()
    {
        Begin(RepeatKind.Row, LevelView.Top, new Vector3(3, 0, 0.5f));
        var hint = new RepeatTool().Hint(_map.Map);
        Assert.Contains("M: another arrangement", hint);
        hint = _map.Map.Tools.First(tool => tool.Id == RepeatTool.ToolId).Hint(_map.Map);
        Assert.Contains("Scroll or digits: how far apart", hint);
        Assert.Contains("N: how many", hint);
    }

    [Fact]
    public void AClickOnOneOfTheOthersSelectsTheRepeat_AndADoubleClickGoesIn()
    {
        Begin(RepeatKind.Row, LevelView.Top, new Vector3(2.5f, 0, 0.5f));
        _map.Press(Key.Enter);
        _map.Session.Selection = LevelSelection.Empty;
        _map.Frame();
        _map.Click(LevelView.Top, new Vector3(4.5f, 0, 0.5f));
        Assert.Equal(_map.Document.IdOf(Only), Assert.Single(_map.Session.Selection.Objects));

        // Its handle is there too. What is hit is one of the others, and what one works on inside is the first.
        _map.Click(LevelView.Top, new Vector3(4.5f, 0, 0.5f));
        Assert.Equal(["a"], _map.Selected());
        MapDriver.Near(new Vector3(2, 0, 0), Way);
    }

    [Fact]
    public void AllOthersAreDrawnFromOneShape()
    {
        Begin(RepeatKind.Row, LevelView.Top, new Vector3(2.5f, 0, 0.5f));
        Digits(Key.D2);
        _map.Press(Key.N);
        Digits(Key.D5, Key.D0);
        _map.Press(Key.Enter);
        Assert.Equal(49, _map.Map.Scene.Repeats.Count);
        Assert.Single(_map.Map.Scene.Repeats.Select(item => item.Shape).Distinct());
    }

    [Fact]
    public void TheHandleAtTheEndChangesTheDistanceInOneStep()
    {
        Begin(RepeatKind.Row, LevelView.Top, new Vector3(2.5f, 0, 0.5f));
        _map.Press(Key.Enter);
        _map.Frame();
        _map.Drag(LevelView.Top, new Vector3(4.5f, 0.5f, 0.5f), new Vector3(2.5f, 0.5f, 0.5f));
        MapDriver.Near(new Vector3(1, 0, 0), Way);
        Assert.Equal(_steps + 2, Steps);
        _map.Host.Editor.Undo(_map.Session);
        MapDriver.Near(new Vector3(2, 0, 0), Way);
    }

    [Fact]
    public void EscDuringADragOfAHandleLeavesItAsItWas()
    {
        Begin(RepeatKind.Row, LevelView.Top, new Vector3(2.5f, 0, 0.5f));
        _map.Press(Key.Enter);
        _map.Frame();
        _map.Hold(_map.On(LevelView.Top, new Vector3(4.5f, 0.5f, 0.5f)), _map.On(LevelView.Top, new Vector3(2.5f, 0.5f, 0.5f)));
        MapDriver.Near(new Vector3(1, 0, 0), Way);
        _map.Press(Key.Escape);
        _map.Input.Release(MouseButton.Left);
        _map.Frame(2);
        MapDriver.Near(new Vector3(2, 0, 0), Way);
        Assert.Equal(_steps + 1, Steps);
        Assert.Null(_map.Session.History.Transaction);
    }

    [Fact]
    public void TheHandleOfAMirrorMovesTheMirrorAndNotTheFirst()
    {
        Begin(RepeatKind.Mirror, LevelView.Top, new Vector3(3, 0, 0.5f));
        _map.Press(Key.Enter);
        _map.Frame();
        _map.Drag(LevelView.Top, new Vector3(3, 0.5f, 0.5f), new Vector3(4, 0.5f, 0.5f));
        MapDriver.Near(new Vector3(7, 0, 0), _map.Document.Repeats.Of(Only)!.Bounds!.Value.Min);
        MapDriver.Near(new LevelBounds(Vector3.Zero, Vector3.One), _map.Bounds("a"));
    }

    [Fact]
    public void TheHandleOnTheAxisMovesTheAxis()
    {
        Begin(RepeatKind.Around, LevelView.Top, new Vector3(-3, 0, 1));
        _map.Press(Key.Enter);
        _map.Frame();
        _map.Drag(LevelView.Top, new Vector3(-3, 0.5f, 1), new Vector3(-2, 0.5f, 1));
        Assert.Equal(-2, _map.Document.PoseOf(Only).Position.X, 0.001f);
        MapDriver.Near(new LevelBounds(Vector3.Zero, Vector3.One), _map.Bounds("a"));
    }

    [Fact]
    public void NOnASelectedRepeatAsksHowMany()
    {
        Begin(RepeatKind.Row, LevelView.Top, new Vector3(2.5f, 0, 0.5f));
        _map.Press(Key.Enter);
        _map.Frame();
        _map.Press(Key.N);
        Digits(Key.D7);
        _map.Press(Key.Enter);
        Assert.Equal((7, _steps + 2), (Numbers.Count, Steps));
        MapDriver.Near(new Vector3(2, 0, 0), Way);
    }

    [Fact]
    public void ItCanBeMadeOrdinaryObjects()
    {
        Begin(RepeatKind.Row, LevelView.Top, new Vector3(2.5f, 0, 0.5f));
        _map.Press(Key.Enter);
        Assert.True(_map.Host.Editor.ExecuteJson(_map.Session, """{"op": "make_plain", "objects": ["@selection"]}""").Ok);
        _map.Frame();
        Assert.Equal(0, NoRepeats());
        Assert.Empty(_map.Map.Scene.Repeats);
        Assert.Equal(3, _map.Document.Registry.Entities.ToArray().Count(entity => _map.Document.Registry.Has<SolidShape>(entity)));
    }

    [Fact]
    public void TheAxisCatchesTheCornerOfSomethingElse_AndTheMirrorItsSide()
    {
        var grid = _map.Session.Grid;
        _map.Session.Grid = grid with { Snap = false };
        _map.Box("other", new Vector3(4.13f, 0, 0.21f), new Vector3(5.13f, 1, 1.21f));
        _map.Session.Grid = grid;
        Select("a");
        Begin(RepeatKind.Around, LevelView.Top, new Vector3(4.15f, 0, 0.23f));
        MapDriver.Near(new Vector3(4.13f, 0.5f, 0.21f), _map.Document.PoseOf(Only).Position);
        _map.Press(Key.Escape);

        Select("a");
        _map.Map.State.ShapeOptions.Clear();
        Begin(RepeatKind.Mirror, LevelView.Top, new Vector3(4.15f, 0, 0.7f));
        Assert.Equal(4.13f, _map.Document.PoseOf(Only).Position.X, 3);
        _map.Press(Key.Escape);
        Assert.Equal(_steps + 1, Steps);
    }
}
