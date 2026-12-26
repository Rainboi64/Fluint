//
// RepeatHolesToolTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>Repeating a hole of the block that is edited, with the mouse, the wheel and the keys.</summary>
public sealed class RepeatHolesToolTests : IDisposable
{
    // A plate from (0, 0, 0) to (10, 1, 10), with a hole of 1 m around (8.5, 5).
    private const double One = 1;

    private readonly RepeatHolesTool _holes = new();
    private readonly MapDriver _map;
    private readonly int _steps;

    public RepeatHolesToolTests()
    {
        _map = new MapDriver(tools: [new SelectTool(), new BlockTool(), new ElementTool(), new RepeatTool(), _holes]);
        _map.Map.Slices = () => [new EditSlices()];
        Do("""{"op": "create_box", "name": "plate", "min": [0, 0, 0], "max": [10, 1, 10], "material": "metal"}""");
        _map.Frame();
        Do("""{"op": "subtract", "objects": ["plate"], "min": [8, -1, 4.5], "max": [9, 2, 5.5], "material": "cut"}""");
        _map.Click(LevelView.Top, new Vector3(2, 1, 2));
        Assert.Equal(["plate"], _map.Selected());
        _map.Press(Key.F); // All of it is to be seen.
        _map.Frame(60);
        _steps = Steps;
    }

    private int Steps => _map.Session.History.Undo.Count;

    private Solid Plate
    {
        get
        {
            Assert.True(_map.Document.TryGetSolid(_map.Document.FindByName("plate").Single(), out var solid));
            return solid;
        }
    }

    private double Missing => 100 - Plate.SignedVolume();

    public void Dispose()
    {
        _map.Dispose();
    }

    private void Do(string json)
    {
        var result = _map.Host.Editor.ExecuteJson(_map.Session, json);
        Assert.True(result.Ok, result.Error?.Message);
    }

    private bool IsHole(float x, float z)
    {
        return !Plate.Contains(_map.Document.PoseOf(_map.Document.FindByName("plate").Single()).ToLocal(new Vector3(x, 0.5f, z)));
    }

    private void PickWall()
    {
        _map.Press(Key.Tab);
        _map.Press(Key.D3);
        Pick("cut");
    }

    private void Pick(string material)
    {
        _map.Session.Selection = _map.Session.Selection.Picking([SolidElement.Face(Plate.Faces.First(face => face.Material == material).Id)]);
        _map.Frame();
    }

    private void Begin(RepeatKind kind, Vector3 at, LevelView view = LevelView.Top)
    {
        PickWall();
        _map.MoveTo(view, new Vector3(8.5f, 0.5f, 5));
        _map.Press(Key.M);
        for (var now = RepeatKind.Around; now != kind; now = (RepeatKind)(((int)now + 1) % 4))
        {
            _map.Press(Key.M);
        }

        _map.MoveTo(view, at);
        _map.Frame();
    }

    [Fact]
    public void AroundTheMiddleOfTheBlock_AndAClickIsOneStep()
    {
        Begin(RepeatKind.Around, new Vector3(5.02f, 0, 4.97f));
        Assert.Equal(6 * One, Missing, 3);
        _map.Wheel(-1);
        _map.Frame();
        Assert.Equal(5 * One, Missing, 3);
        _map.Press(Key.D4);
        Assert.Equal(4 * One, Missing, 3);
        Assert.True(IsHole(1.5f, 5) && IsHole(5, 1.5f) && IsHole(5, 8.5f));
        Assert.Equal(_steps, Steps);

        _map.Click(LevelView.Top, new Vector3(5.02f, 0, 4.97f));
        Assert.Equal(_steps + 1, Steps);
        Assert.Null(_map.Session.History.Transaction);
        Assert.True(_map.Map.Edit.IsOn);
        Assert.Equal(ElementTool.ToolId, _map.Map.State.ElementTool);
        Assert.NotNull(_holes.Newest);
        Assert.NotNull(RepeatHolesTool.HoleOf(_map.Map)); // The wall is still picked.

        _map.Host.Editor.Undo(_map.Session);
        Assert.Equal(One, Missing, 3);
    }

    [Fact]
    public void EscLeavesNothing()
    {
        Begin(RepeatKind.Around, new Vector3(5, 0, 5));
        Assert.Equal(6 * One, Missing, 3);
        _map.Press(Key.Escape);
        Assert.Equal(One, Missing, 3);
        Assert.Equal(_steps, Steps);
        Assert.True(_map.Map.Edit.IsOn);
        Assert.Equal(ElementTool.ToolId, _map.Map.State.ElementTool);
    }

    [Fact]
    public void ARowFollowsTheMouse_AndNSaysHowMany()
    {
        Begin(RepeatKind.Row, new Vector3(6.5f, 0, 5.1f));
        Assert.Equal(3 * One, Missing, 3);
        Assert.True(IsHole(6.5f, 5) && IsHole(4.5f, 5));
        _map.Press(Key.N);
        _map.Press(Key.D4);
        Assert.True(IsHole(2.5f, 5));
        _map.Press(Key.N);
        _map.Press(Key.D1);
        _map.Press(Key.Period);
        _map.Press(Key.D5);
        _map.Press(Key.Enter);
        Assert.Equal(_steps + 1, Steps);
        Assert.Equal(4 * One, Missing, 3);
        Assert.True(IsHole(4, 5));
    }

    [Fact]
    public void MirroredInTheMiddle()
    {
        Begin(RepeatKind.Mirror, new Vector3(5, 0, 5));
        Assert.Equal(2 * One, Missing, 3);
        Assert.True(IsHole(1.5f, 5));
    }

    [Fact]
    public void BesideTheBlockItSaysSo_AndGoesOn()
    {
        Begin(RepeatKind.Row, new Vector3(6.5f, 0, 5));
        _map.Press(Key.D2);
        _map.Press(Key.D0);
        Assert.Equal(One, Missing, 3);
        Assert.Contains("beside plate", _map.Map.Message.Text, StringComparison.Ordinal);
        _map.Press(Key.Enter);
        Assert.Equal(_steps, Steps); // Nothing to finish.
        _map.Press(Key.Backspace);
        Assert.Equal(3 * One, Missing, 3);
        _map.Press(Key.Enter);
        Assert.Equal(_steps + 1, Steps);
    }

    [Fact]
    public void InATurnedBlockARowGoesAlongTheBlock()
    {
        Do("""{"op": "rotate", "objects": ["plate"], "degrees": 30, "axis": "y"}""");
        var pose = _map.Document.PoseOf(_map.Document.FindByName("plate").Single());
        Begin(RepeatKind.Row, pose.ToWorld(new Double3(1.55, 0, 0.05)).ToVector3());
        _map.Press(Key.Enter);
        var along = pose.DirectionToLocal(_holes.Newest!.Value.Request.Step!.Value);
        Assert.Equal(0, along.Y, 3);
        Assert.Equal(0, along.Z, 3);
        Assert.Equal(-2, along.X, 3);
        Assert.Equal(3 * One, Missing, 3);
    }

    [Fact]
    public void InDetailsTheNumbersOfTheNewestHolesCanBeChanged()
    {
        Begin(RepeatKind.Around, new Vector3(5, 0, 5));
        _map.Press(Key.Enter);
        Assert.Equal(6 * One, Missing, 3);
        var made = _holes.Newest!.Value;
        Assert.True(Panels.DetailsPanel.Change(_map.Map, _holes, made.Request with { Count = 4 }));
        Assert.Equal(4 * One, Missing, 3);
        Assert.Equal(_steps + 1, Steps); // Still the same step.
        Assert.Equal(4, _holes.Newest!.Value.Request.Count);

        Assert.False(Panels.DetailsPanel.Change(_map.Map, _holes, made.Request with { Count = 5000 }));
        Assert.Equal(4 * One, Missing, 3);
        _map.Host.Editor.Undo(_map.Session);
        Assert.Equal(One, Missing, 3);
    }

    [Fact]
    public void WithoutAHoleItAsksForOne_AndTheWheelOffersItOnlyInOne()
    {
        PickWall();
        Assert.Contains(_map.Map.Ways(), way => way == "I H Repeat hole");
        Pick("metal");
        Assert.Contains(_map.Map.Ways(), way => way == "I Inset");
        Assert.DoesNotContain(_map.Map.Ways(), way => way.Contains("Repeat hole", StringComparison.Ordinal));
        _map.MoveTo(LevelView.Top, new Vector3(5, 0, 5));
        _map.Press(Key.M);
        _map.Frame();
        Assert.Null(_map.Session.History.Transaction);
        Assert.Contains("wall of the hole", _holes.Hint(_map.Map), StringComparison.Ordinal);
        _map.Press(Key.Escape);
        Assert.Equal(ElementTool.ToolId, _map.Map.State.ElementTool);
    }
}
