//
// InsideTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Rendering;
using Fluint.Layer.Ecs;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>A double click goes inside of a group.</summary>
[Collection("ImGui")] // ImGui has one current context for the whole process, so these take turns.
public class InsideTests
{
    private static readonly Vector3 Chair = new(-2, 0.5f, 0.5f), Table = new(0, 0.5f, 0.5f), Wall = new(-2, 1, -1.5f), Rock = new(3, 0.5f, 0.5f), Nothing = new(3, 0, -3);

    /// <summary>A house with furniture and a wall in it, and a rock beside it.</summary>
    private static MapDriver House()
    {
        var map = new MapDriver();
        map.Box("chair", new(-2, 0, 0), new(-1, 1, 1));
        map.Box("table", new(0, 0, 0), new(1, 1, 1));
        map.Box("wall", new(-2, 0, -2), new(1, 2, -1));
        map.Box("rock", new(3, 0, 0), new(4, 1, 1));
        Do(map, """{"op":"group","name":"furniture","objects":["chair","table"]}""");
        Do(map, """{"op":"group","name":"house","objects":["furniture","wall"]}""");
        map.Session.Selection = LevelSelection.Empty;
        map.Frame(60);
        return map;
    }

    private static void Do(MapDriver map, string json, LevelSession? session = null)
    {
        var result = map.Host.Editor.ExecuteJson(session ?? map.Session, json);
        Assert.True(result.Ok, result.Error?.Message);
        map.Frame();
    }

    private static void Clicks(MapDriver map, LevelView view, Vector3 at, int count, Vector2 shake = default)
    {
        map.MoveTo(view, at);
        map.Frame(60);
        for (var i = 0; i < count; i++)
        {
            map.Input.Press(MouseButton.Left);
            map.Frame(2);
            map.Input.MouseLocation += shake;
            map.Frame();
            map.Input.Release(MouseButton.Left);
            map.Frame(3);
        }
    }

    private static string Path(MapDriver map)
    {
        return string.Join(" > ", map.Map.Inside.Path.Select(group => group.Name));
    }

    private static MapDriver InFurniture()
    {
        var map = House();
        Clicks(map, LevelView.Top, Chair, 2);
        Clicks(map, LevelView.Top, Chair, 2);
        Assert.Equal(("house > furniture", "chair"), (Path(map), Assert.Single(map.Selected())));
        return map;
    }

    [Theory]
    [InlineData(LevelView.Top)]
    [InlineData(LevelView.Front)]
    public void EachDoubleClickGoesOneStepInside(LevelView view)
    {
        using var map = House();
        var steps = map.Session.History.Undo.Count;
        Clicks(map, view, Chair, 1);
        Assert.Equal(("", "house"), (Path(map), map.Selected()[0]));
        Clicks(map, view, Chair, 2);
        Assert.Equal(("house", "furniture"), (Path(map), map.Selected()[0]));
        Clicks(map, view, Chair, 2);
        Assert.Equal(("house > furniture", "chair"), (Path(map), map.Selected()[0]));
        Clicks(map, view, Table, 1);
        Assert.Equal(["table"], map.Selected());
        Clicks(map, view, Table, 2); // Nothing further in.
        Assert.Equal(("house > furniture", "table"), (Path(map), map.Selected()[0]));
        Assert.Equal(steps, map.Session.History.Undo.Count);
    }

    [Fact]
    public void ThreeQuickClicksAreOneStepAndFourAreTwo()
    {
        using var map = House();
        Clicks(map, LevelView.Top, Chair, 3);
        Assert.Equal(("house", "furniture"), (Path(map), map.Selected()[0]));
        map.Map.Inside.GoTo(StableId.None);
        map.Session.Selection = LevelSelection.Empty;
        Clicks(map, LevelView.Top, Chair, 4);
        Assert.Equal(("house > furniture", "chair"), (Path(map), map.Selected()[0]));
    }

    [Fact]
    public void ItWorksIn3D()
    {
        using var map = House();
        var top = new Vector3(0.5f, 1, 0.5f); // Of the table, which nothing hides.
        Clicks(map, LevelView.Perspective, top, 2);
        Assert.Equal(("house", "furniture"), (Path(map), map.Selected()[0]));
        Clicks(map, LevelView.Perspective, top, 2);
        Assert.Equal(("house > furniture", "table"), (Path(map), map.Selected()[0]));
    }

    [Fact]
    public void AShakyDoubleClickCounts_AndADragAfterAClickDoesNot()
    {
        using var map = House();
        var before = map.Bounds("chair");
        Clicks(map, LevelView.Top, Chair, 2, new Vector2(3, 0));
        Assert.Equal("house", Path(map));
        MapDriver.Near(before, map.Bounds("chair"));

        // A click, and at once a press that becomes a drag.
        map.Map.Inside.GoTo(StableId.None);
        map.Session.Selection = LevelSelection.Empty;
        Clicks(map, LevelView.Top, Chair, 1);
        map.Drag(LevelView.Top, Chair, Chair + new Vector3(0, 0, 1));
        Assert.Equal(("", "house"), (Path(map), map.Selected()[0]));
        MapDriver.Near(before.Min + new Vector3(0, 0, 1), map.Bounds("chair").Min);
        MapDriver.Near(new Vector3(-2, 0, -1), map.Bounds("wall").Min);

        // Nor does a quick click after the drag.
        Clicks(map, LevelView.Top, Chair + new Vector3(0, 0, 1), 1);
        Assert.Equal("", Path(map));
    }

    [Fact]
    public void InsideOneMovesAndBoxesOnlyWhatIsThere()
    {
        using var map = InFurniture();
        map.Drag(LevelView.Top, new(-1.7f, 0, 0), new(-1.7f, 0, 1)); // On a line and on no handle.
        MapDriver.Near(new Vector3(-2, 0, 1), map.Bounds("chair").Min);
        MapDriver.Near(new Vector3(0, 0, 0), map.Bounds("table").Min);

        // A box over everything, and one that begins on a line of the wall outside.
        map.Drag(LevelView.Top, new(-3, 0, -3), new(4.5f, 0, 3));
        Assert.Equal(["chair", "table"], map.Selected().Order());
        map.Drag(LevelView.Top, Wall, new(1.5f, 0, 1.5f));
        Assert.Equal(["table"], map.Selected());
        MapDriver.Near(new Vector3(-2, 0, -2), map.Bounds("wall").Min);
        Assert.Equal("house > furniture", Path(map));
        map.Map.Actions.SelectAll();
        Assert.Equal(["chair", "table"], map.Selected().Order());

        // The inner group is moved as a whole one step further out.
        map.Press(Key.Escape);
        Clicks(map, LevelView.Top, Table, 1);
        Assert.Equal(["furniture"], map.Selected());
        map.Frame(60);
        map.Drag(LevelView.Top, Table, Table + new Vector3(0, 0, 1));
        MapDriver.Near(new Vector3(0, 0, 1), map.Bounds("table").Min);
        MapDriver.Near(new Vector3(-2, 0, -2), map.Bounds("wall").Min);
    }

    [Fact]
    public void EscapeAndEmptyGroundGoOneStepOut_AndTheSelectionStays()
    {
        using var map = InFurniture();
        map.Press(Key.Escape);
        Assert.Equal(("house", "chair"), (Path(map), map.Selected()[0]));
        Clicks(map, LevelView.Top, Nothing, 1);
        Assert.Equal(("", "chair"), (Path(map), map.Selected()[0]));
        Clicks(map, LevelView.Top, Nothing, 1);
        Assert.Empty(map.Selected());
        Clicks(map, LevelView.Top, Chair, 1);
        Assert.Equal(["house"], map.Selected());
        map.Press(Key.Escape);
        Assert.Empty(map.Selected());
    }

    [Fact]
    public void WhatIsOutsideIsSelectedAsUsual_AndOneIsWhereItIs()
    {
        using var map = InFurniture();
        Clicks(map, LevelView.Top, Wall, 1);
        Assert.Equal(("house", "wall"), (Path(map), map.Selected()[0]));
        Clicks(map, LevelView.Top, Rock, 1);
        Assert.Equal(("", "rock"), (Path(map), map.Selected()[0]));

        // Also from a list, and with Alt, which itself goes nowhere.
        Clicks(map, LevelView.Top, Chair, 2);
        map.Click(LevelView.Top, Table, Key.LeftAlt);
        Assert.Equal(("house", "table"), (Path(map), map.Selected()[0]));
        map.Session.Selection = LevelSelection.Of(map.Document.IdOf(map.Document.FindByName("house")[0]));
        map.Frame();
        Assert.Equal("", Path(map));
        map.Frame(60);
        map.Click(LevelView.Top, Table, Key.LeftAlt);
        Assert.Equal(("", "table"), (Path(map), map.Selected()[0]));
    }

    [Fact]
    public void ClickingAgainAfterAPauseStillMeansWhatIsBehind()
    {
        using var map = House();
        map.Box("rug", new(-2, -1, 0), new(1, -0.5f, 1));
        Do(map, """{"op":"group","name":"all","objects":["house","rug"]}""");
        Clicks(map, LevelView.Top, Chair, 2);
        Assert.Equal(("all", "house"), (Path(map), map.Selected()[0]));
        Clicks(map, LevelView.Top, Chair, 1);
        Assert.Equal(["rug"], map.Selected());
        Clicks(map, LevelView.Top, Chair, 1);
        Assert.Equal(("all", "house"), (Path(map), map.Selected()[0]));
    }

    [Fact]
    public void WhenTheGroupGoesAwayOneIsOutsideOfIt()
    {
        using var map = InFurniture();
        var other = map.Document.OpenSession("ann");
        Do(map, """{"op":"ungroup","groups":["furniture"]}""", other);
        Assert.Equal(("house", "chair"), (Path(map), map.Selected()[0]));
        Assert.Contains("no longer there", map.Map.Message.Text);
        Assert.True(other.Inside.IsNone);
        Do(map, """{"op":"delete","objects":["house"]}""", other);
        Assert.Equal("", Path(map));
        Assert.False(map.Map.Inside.IsOn);

        // By an undo of one's own.
        Do(map, """{"op":"create_box","name":"a","min":[0,0,0],"max":[1,1,1]}""");
        Do(map, """{"op":"group","name":"g","objects":["a"]}""");
        Clicks(map, LevelView.Top, new(0, 0, 0.5f), 2);
        Assert.Equal("g", Path(map));
        map.Map.Actions.Undo();
        map.Frame();
        Assert.False(map.Map.Inside.IsOn);
        Assert.Equal(["a"], map.Selected());
    }

    [Fact]
    public void ACopyStaysInTheGroup_AndANewBlockIsOutside()
    {
        using var map = InFurniture();
        map.Map.Actions.Duplicate();
        map.Frame();
        Assert.Equal("house > furniture", Path(map));
        var copy = Assert.Single(map.Session.SelectedObjects());
        Assert.Equal("furniture", map.Document.NameOf(map.Document.GroupOf(copy)!.Value));

        map.Box("new", new(2, 0, 2), new(3, 1, 3));
        Assert.Null(map.Document.GroupOf(map.Document.FindByName("new")[0]));
        Assert.Equal("house > furniture", Path(map)); // Only when it is selected, as the block tool does.
        map.Session.Selection = LevelSelection.Of(map.Document.IdOf(map.Document.FindByName("new")[0]));
        map.Frame();
        Assert.Equal("", Path(map));
    }

    [Fact]
    public void EditModeWorksInside_AndTabComesBackToTheSamePlace()
    {
        using var map = InFurniture();
        map.Press(Key.Tab);
        Assert.True(map.Map.Edit.IsOn);
        map.Press(Key.Escape);
        Assert.False(map.Map.Edit.IsOn);
        Assert.Equal(("house > furniture", "chair"), (Path(map), map.Selected()[0]));
    }

    [Fact]
    public void ThePathIsInTheViewsAndAClickOnAStepGoesThere()
    {
        using var lab = new WindowLab();
        var session = lab.Map.Session;
        foreach (var json in (string[])
                 [
                     """{"op":"create_box","name":"chair","min":[0,0,0],"max":[1,1,1]}""", """{"op":"create_box","name":"wall","min":[2,0,0],"max":[3,1,1]}""",
                     """{"op":"group","name":"furniture","objects":["chair"]}""", """{"op":"group","name":"house","objects":["furniture","wall"]}"""
                 ])
        {
            Assert.True(lab.Map.ExecuteJson(json) != null, lab.Map.Message.Text);
        }

        var chair = lab.Map.Document.IdOf(lab.Map.Document.FindByName("chair")[0]);
        lab.Frame(4);
        var at = lab.On(LevelView.Top, new Vector3(0, 0.5f, 0.5f));
        lab.DoubleClick(at);
        lab.DoubleClick(at);
        Assert.Equal(chair, Assert.Single(session.Selection.Objects));
        Assert.Equal(["house", "furniture"], lab.Map.Inside.Path.Select(group => group.Name));
        Assert.Contains("Inside of house", string.Concat(lab.Panels.Read("map.details").Controls.Select(control => control.Label)));

        var house = lab.Map.Document.IdOf(lab.Map.Document.FindByName("house")[0]);
        lab.Click(Step(house));
        Assert.Equal(house, session.Inside);
        Assert.Equal(chair, Assert.Single(session.Selection.Objects));
        lab.Click(Step(StableId.None));
        Assert.False(lab.Map.Inside.IsOn);
        Assert.Equal(chair, Assert.Single(session.Selection.Objects));

        System.Numerics.Vector2 Step(StableId group)
        {
            var pane = lab.Map.State.Panes[LevelView.Top.Id()];
            for (var x = 0; x < pane.Size.X; x += 2)
            {
                if (lab.Map.Inside.StepAt(LevelView.Top.Id(), new Vector2(x, 20)) == group)
                {
                    return new System.Numerics.Vector2(pane.Position.X + x + 6, pane.Position.Y + 20);
                }
            }

            throw new InvalidOperationException("No such step.");
        }
    }

    [Fact]
    public void WhatIsInsideIsDrawnOnceMoreAndNotForEveryMoveOfTheMouse()
    {
        using var map = InFurniture();
        var graphics = new ThemeTests.FakeGraphics();
        using var renderer = new MapRenderer(graphics.Factory, map.Host.Packet.GetSingleton<IMaterialPalette>(), new Palette(new ThemeValues()));
        var level = Opaque(StableId.None);
        Assert.Equal(level + 2 * 12 * 3, Opaque(map.Session.Inside));
        return;

        int Opaque(StableId inside)
        {
            renderer.Update(map.Map.Scene, new Palette(new ThemeValues()), [], [], StableId.None, null, null, inside);
            return graphics.Faces().Count(color => color.W == 1);
        }
    }
}
