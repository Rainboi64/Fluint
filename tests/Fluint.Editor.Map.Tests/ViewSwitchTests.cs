//
// ViewSwitchTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Numerics;
using Fluint.Layer.Commands;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.UI.Panels;
using ImGuiNET;
using Xunit;
using V3 = Fluint.Layer.Mathematics.Vector3;

namespace Fluint.Editor.Map.Tests;

/// <summary>Another direction or look for a view: with two letters, with the buttons in its corner, and with its axes.</summary>
[Collection("ImGui")]
public sealed class ViewSwitchTests : IDisposable
{
    // The module with the looks is among those that the lab loads.
    private readonly WindowLab _lab = new(commander: true);

    private MapController Map => _lab.Map;

    // The 3D view.
    private const string View = "2";

    private LevelView Direction => Map.State.DirectionOf(View);

    private string Look => Map.State.LookOf(View);

    public void Dispose()
    {
        _lab.Dispose();
    }

    private void Type(params Key[] letters)
    {
        foreach (var letter in letters)
        {
            _lab.Press(letter, letter is >= Key.D0 and <= Key.D9 ? ImGuiKey._0 + (letter - Key.D0) : ImGuiKey.A + (letter - Key.A));
        }
    }

    // Beside everything in the view, so that nothing is under the mouse.
    private void Enter()
    {
        _lab.Move(In(new Vector2(200, 150)));
        Assert.Equal(View, Map.State.ActiveView);
    }

    private Vector2 In(Vector2 point)
    {
        var pane = Map.State.Panes[View];
        return point + new Vector2(pane.Position.X, pane.Position.Y);
    }

    [Fact]
    public void TwoLettersTurnTheView_AndTheSameOneTwiceGoesBack()
    {
        Enter();
        foreach (var (letter, direction) in ((Key, LevelView)[])
                 [
                     (Key.T, LevelView.Top), (Key.F, LevelView.Front), (Key.L, LevelView.Left), (Key.R, LevelView.Right), (Key.B, LevelView.Back), (Key.D, LevelView.Bottom), (Key.D3, LevelView.Perspective)
                 ])
        {
            Type(Key.Q, Key.V, letter);
            Assert.Equal(direction, Direction);
        }

        Type(Key.Q, Key.V, Key.V);
        Assert.Equal(LevelView.Bottom, Direction);
        Type(Key.Q, Key.V, Key.V);
        Assert.Equal(LevelView.Perspective, Direction);
        // It is in the layout, so it is there again after a restart, and the other views stayed as they were.
        _lab.Reopen();
        Assert.Equal((LevelView.Perspective, LevelView.Top), (Direction, Map.State.DirectionOf("1")));
    }

    [Fact]
    public void TwoLettersGiveItAnotherLook_AndTheSameOneTwiceGoesBack()
    {
        Enter();
        foreach (var (letter, look) in ((Key, string)[])[(Key.R, "materials"), (Key.N, "lines"), (Key.W, "wireframe"), (Key.C, "colours"), (Key.O, "solid"), (Key.X, "xray"), (Key.B, "blueprint"), (Key.S, "sketch")])
        {
            Type(Key.Q, Key.L, letter);
            Assert.Equal(look, Look);
        }

        Type(Key.Q, Key.L, Key.L);
        Assert.Equal("blueprint", Look);
        Type(Key.Q, Key.L, Key.L);
        Assert.Equal("sketch", Look);
    }

    [Fact]
    public void ItRemembersWhatWasThereBefore_WhoeverChangedIt()
    {
        Enter();
        Assert.Equal(CommandStatus.Success, _lab.Ask("map-look", new { view = View, look = "xray" }).Status);
        _lab.Frame(3);
        Assert.Equal("xray", Look);
        Type(Key.Q, Key.L, Key.L);
        Assert.Equal("sketch", Look);
        // Another direction brings its own look. That is not a look that somebody has left.
        Type(Key.Q, Key.V, Key.T);
        Type(Key.Q, Key.V, Key.V);
        Type(Key.Q, Key.L, Key.L);
        Assert.Equal("xray", Look);
    }

    [Fact]
    public void InEveryContextTheyAreThere_AlsoWithSomethingInTheHandOrSelected()
    {
        Assert.NotNull(Map.ExecuteJson("""{"op": "create_box", "name": "a", "min": [0, 0, 0], "max": [2, 2, 2]}"""));
        Map.Session.Selection = LevelSelection.Of(Map.Document.IdOf(Map.Document.FindByName("a").Single()));
        _lab.Frame(2);
        Enter();
        There();
        Map.Edit.Enter();
        _lab.Frame(2);
        There();
        Map.Edit.Leave();
        foreach (var tool in Map.Tools.Where(tool => tool.Id != "pick").ToList())
        {
            Map.State.Tool = tool.Id;
            _lab.Frame(2);
            Enter();
            There();
        }

        void There()
        {
            var content = Map.Wheel();
            Assert.Equal([("View", Key.V), ("Look", Key.L), ("Keys", Key.Slash)], content.Aside.Select(slice => (slice.Title, slice.Letter)));
            Assert.DoesNotContain(content.Ring, slice => slice.Letter is Key.V or Key.L);
            Assert.Contains(content.Ways(), way => way.Letters is [Key.V, Key.T]);
            Assert.Contains(content.Ways(), way => way.Letters is [Key.L, Key.S]);
        }
    }

    [Fact]
    public void WhileSomethingFollowsTheMouse_TheViewDoesNotTurn_ButItCanLookDifferent()
    {
        Assert.NotNull(Map.ExecuteJson("""{"op": "create_box", "name": "a", "min": [0, 0, 0], "max": [2, 2, 2]}"""));
        Map.Session.Selection = LevelSelection.Of(Map.Document.IdOf(Map.Document.FindByName("a").Single()));
        Enter();
        Type(Key.G);
        Assert.True(Map.Transform.IsRunning);
        Type(Key.Q, Key.V);
        Assert.Equal(LevelView.Perspective, Direction);
        Type(Key.Q, Key.L, Key.X);
        Assert.Equal(("xray", true), (Look, Map.Transform.IsRunning));
    }

    [Fact]
    public void WithTheMouseOneClicksOnItBelowTheRing_AndThenOnWhatOneWants()
    {
        // In the middle of the window there is room for all of it, once the line for somebody who has never built anything is gone. The wheel moves up for that.
        Assert.NotNull(Map.ExecuteJson("""{"op": "create_box", "name": "a", "min": [0, 0, 0], "max": [2, 2, 2]}"""));
        Type(Key.Q, Key.V, Key.W);
        Enter();
        Type(Key.Q, Key.V, Key.W);
        _lab.Frame(3);
        var middle = In(new Vector2(500, 400));
        _lab.Move(middle);
        Type(Key.Q);
        _lab.Frame(20);
        _lab.Click(middle + new Vector2(-84, 228));
        Assert.True(_lab.Packet.GetSingleton<IWheel>().IsOpen);
        // To the lower left is the way back, straight on from there.
        _lab.Click(middle + Vector2.Normalize(new Vector2(-1, 1)) * 170);
        Assert.False(_lab.Packet.GetSingleton<IWheel>().IsOpen);
        Assert.Equal(LevelView.Top, Map.State.DirectionOf(Map.State.ActiveView));
    }

    [Fact]
    public void TheButtonsInTheCornerOpenARow_AndALetterOrAClickChooses()
    {
        Enter();
        _lab.Click(In(new Vector2(12, 14)));
        Assert.True(Map.Corner!.IsOpen);
        Type(Key.F);
        Assert.Equal((LevelView.Front, false, false), (Direction, Map.Corner.IsOpen, Map.Transform.IsRunning));

        // The first in the row is the 3D view.
        _lab.Click(In(new Vector2(12, 14)));
        _lab.Click(In(new Vector2(20, 38)));
        Assert.Equal((LevelView.Perspective, false), (Direction, Map.Corner.IsOpen));

        // The second button is the look. S is no longer Resize then.
        _lab.Click(In(new Vector2(Map.Corner.WidthIn(View) - 30, 14)));
        Assert.True(Map.Corner.IsOpen);
        Type(Key.X);
        Assert.Equal(("xray", false), (Look, Map.Corner.IsOpen));
    }

    [Fact]
    public void EscOrAClickElsewhereClosesTheRow_AndDoesNothingElse()
    {
        Assert.NotNull(Map.ExecuteJson("""{"op": "create_box", "name": "a", "min": [0, 0, 0], "max": [2, 2, 2]}"""));
        Map.Session.Selection = LevelSelection.Of(Map.Document.IdOf(Map.Document.FindByName("a").Single()));
        Enter();
        _lab.Click(In(new Vector2(12, 14)));
        _lab.Press(Key.Escape, ImGuiKey.Escape);
        Assert.Equal((false, 1), (Map.Corner!.IsOpen, Map.Session.Selection.Objects.Length));
        _lab.Click(In(new Vector2(12, 14)));
        _lab.Click(In(new Vector2(300, 250)));
        Assert.Equal((false, 1), (Map.Corner.IsOpen, Map.Session.Selection.Objects.Length));
        // Once more the button closes it too.
        _lab.Click(In(new Vector2(12, 14)));
        _lab.Click(In(new Vector2(12, 14)));
        Assert.False(Map.Corner.IsOpen);
        Assert.Equal((LevelView.Perspective, "sketch"), (Direction, Look));
    }

    [Fact]
    public void TheRightButtonAndTheArrowOpenTheMenuWithEverything()
    {
        Enter();
        foreach (var open in (Action[])[() => _lab.RightClick(In(new Vector2(12, 14))), () => _lab.Click(In(new Vector2(Map.Corner!.WidthIn(View) - 6, 14)))])
        {
            var opened = false;
            _lab.Move(In(new Vector2(200, 150)));
            open();
            opened = ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel);
            Assert.True(opened);
            Assert.False(Map.Corner!.IsOpen);
            _lab.Press(Key.Escape, ImGuiKey.Escape);
            _lab.Frame(3);
        }
    }

    [Fact]
    public void AClickOnAnAxisLooksAlongIt_OnceMoreFromTheOtherSide_AndTheMiddleGoesBack()
    {
        Enter();
        var seen = new List<LevelView>();
        foreach (var axis in Enum.GetValues<LevelAxis>())
        {
            Click(axis);
            var first = Direction;
            Assert.True(Math.Abs(LevelViews.Axes(first).Forward[(int)axis]) > 0.9f);
            Click(axis);
            Assert.Equal(-LevelViews.Axes(first).Forward, LevelViews.Axes(Direction).Forward);
            seen.AddRange([first, Direction]);
            Click(null);
            Assert.Equal(LevelView.Perspective, Direction);
        }

        Assert.Equal(6, seen.Distinct().Count());
        // The camera begins above the south-east corner, so these are the nearer sides.
        Assert.Equal((LevelView.Right, LevelView.Top, LevelView.Front), (seen[0], seen[2], seen[4]));

        void Click(LevelAxis? axis)
        {
            var view = Map.ViewOf(View)!;
            for (var y = view.Size.Y - 70; y < view.Size.Y; y += 2)
            {
                for (var x = 0f; x < 72; x += 2)
                {
                    if (ViewAxes.Under(view, view.Size, new Layer.Mathematics.Vector2(x, y)) is { } under && under.Axis == axis)
                    {
                        _lab.Click(In(new Vector2(x, y)));
                        return;
                    }
                }
            }

            Assert.Fail($"Nothing to click on for {axis} from {Direction}.");
        }
    }

    [Fact]
    public void ThePlaceShownStaysTheSame()
    {
        Enter();
        Map.Session.Cameras["1"] = Map.Session.Cameras["1"] with { Target = new V3(7, 0, 5) };
        _lab.Frame(2);
        _lab.Move(_lab.On(LevelView.Top, new V3(7, 0, 5)));
        Assert.Equal("1", Map.State.ActiveView);
        Type(Key.Q, Key.V, Key.F);
        var middle = Map.ViewOf("1")!.ToWorld(Map.ViewOf("1")!.Size / 2);
        Assert.Equal((LevelView.Front, 7f), (Map.State.DirectionOf("1"), MathF.Round(middle.X, 2)));
    }

    [Fact]
    public void TheSearchFindsThem_WithTheLetters()
    {
        Enter();
        var all = _lab.Panels.ActionsOf(MapViews.PanelOf(View));
        Assert.Equal(["Q", "V", "T"], all.Single(action => action.Title == "View: Top").OnWheel.Select(stroke => stroke.Name));
        // The line of the menu and the slice are the same thing.
        Assert.Equal(["Q", "L", "R"], Assert.Single(all, action => action.Binding == ViewSwitch.ActionOf("materials")).OnWheel.Select(stroke => stroke.Name));
        Assert.Equal(["Q", "V", "4"], Assert.Single(all, action => action.Binding == ViewSwitch.ResetAction).OnWheel.Select(stroke => stroke.Name));
        Assert.Equal(["Q", "V", "W"], Assert.Single(all, action => action.Binding == MapKeys.Maximise).OnWheel.Select(stroke => stroke.Name));
    }

    [Fact]
    public void EveryLookHasALetterOfItsOwn()
    {
        var letters = Map.Looks!.All.Select(look => look.About.Letter).ToList();
        Assert.Equal(8, letters.Count);
        Assert.All(letters, letter => Assert.True(letter is >= Key.A and <= Key.Z and not Key.L));
        Assert.Equal(letters.Count, letters.Distinct().Count());
    }
}
