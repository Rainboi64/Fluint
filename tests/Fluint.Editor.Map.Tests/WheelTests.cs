//
// WheelTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text.Json;
using Fluint.Editor.Map.Panels;
using Fluint.Layer.Commands;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.UI.Panels;
using ImGuiNET;
using Xunit;
using V3 = Fluint.Layer.Mathematics.Vector3;
using Vector2 = System.Numerics.Vector2;

namespace Fluint.Editor.Map.Tests;

/// <summary>The wheel in the whole window: opening it, choosing, giving up, and who hears of the keys meanwhile.</summary>
[Collection("ImGui")]
public sealed class WheelTests : IDisposable
{
    private readonly WindowLab _lab = new(new ApprovalPromptTests.Questions(), commander: true, more: typeof(OneMore));

    private MapController Map => _lab.Map;

    private IWheel Wheel => _lab.Packet.GetSingleton<IWheel>();

    private Vector2 Free => _lab.On(LevelView.Top, new V3(3, 0, 3));

    private string ActivePanel => _lab.Panels.Panels.Select(one => one.Id).First(one => MapViews.ViewIn(one) == Map.State.ActiveView);

    public void Dispose()
    {
        _lab.Dispose();
    }

    private void Hold(Key key = Key.Q, ImGuiKey same = ImGuiKey.Q)
    {
        ImGui.GetIO().AddKeyEvent(same, true);
        _lab.Input.Press(key);
        _lab.Frame();
    }

    private void LetGo(Key key = Key.Q, ImGuiKey same = ImGuiKey.Q)
    {
        ImGui.GetIO().AddKeyEvent(same, false);
        _lab.Input.Release(key);
        _lab.Frame();
    }

    // Without waiting for a frame, like a quick hand.
    private void Jump(Vector2 to)
    {
        ImGui.GetIO().AddMousePosEvent(to.X, to.Y);
        _lab.Input.MouseLocation = new Layer.Mathematics.Vector2(to.X, to.Y);
    }

    private void Box()
    {
        Assert.NotNull(Map.ExecuteJson("""{"op": "create_box", "name": "a", "min": [0, 0, 0], "max": [2, 2, 2]}"""));
        Map.Session.Selection = LevelSelection.Of(Map.Document.IdOf(Map.Document.FindByName("a").Single()));
        _lab.Frame(2);
    }

    [Fact]
    public void HoldMoveAndLetGo()
    {
        _lab.Move(Free);
        Hold();
        Assert.True(Wheel.IsOpen);
        _lab.Frame(30);
        _lab.Move(Free + new Vector2(80, 0));
        Assert.Equal("select", Map.State.Tool); // Nothing before the key is let go.
        LetGo();
        Assert.False(Wheel.IsOpen);
        Assert.Equal(("block", "create_cylinder"), (Map.State.Tool, Map.State.Shape));
    }

    [Fact]
    public void AFlickNeedsNoLook()
    {
        // The key is down for one frame, and the hand is there before anything was drawn.
        _lab.Move(Free);
        Hold();
        Jump(Free + new Vector2(40, 0));
        LetGo();
        Assert.Equal(("block", "create_cylinder"), (Map.State.Tool, Map.State.Shape));
    }

    [Fact]
    public void InTheMiddleNothingHappens()
    {
        Box();
        var steps = Map.Session.History.Undo.Count;
        _lab.Move(Free);
        Hold();
        _lab.Move(Free + new Vector2(80, 80));
        _lab.Move(Free + new Vector2(5, 5));
        LetGo();
        _lab.Frame(3);
        Assert.False(Wheel.IsOpen);
        Assert.Equal((steps, "select", false), (Map.Session.History.Undo.Count, Map.State.Tool, Map.Transform.IsRunning));
    }

    // Presses a letter and lets it go. The wheel stays whichever way the hand holds the key.
    private void Type(params Key[] letters)
    {
        foreach (var letter in letters)
        {
            Hold(letter, ImGuiKey.A + (letter - Key.A));
            LetGo(letter, ImGuiKey.A + (letter - Key.A));
        }
    }

    [Fact]
    public void ATapLeavesItOpen_AndLettersChoose()
    {
        _lab.Move(Free);
        Type(Key.Q);
        Assert.True(Wheel.IsOpen);
        _lab.Frame(60);
        Assert.True(Wheel.IsOpen);
        Type(Key.C);
        Assert.False(Wheel.IsOpen);
        Assert.Equal(("block", "create_cylinder"), (Map.State.Tool, Map.State.Shape));
        Assert.False(Map.Transform.IsRunning);
    }

    [Fact]
    public void ALetterWithMoreBehindItOpensThat()
    {
        _lab.Move(Free);
        Type(Key.Q, Key.R);
        Assert.True(Wheel.IsOpen);
        Assert.Equal("select", Map.State.Tool);
        Type(Key.B); // The letter of a block, but that is on the ring and not here.
        Assert.True(Wheel.IsOpen);
        Type(Key.S);
        Assert.Equal(("block", "create_stairs"), (Map.State.Tool, Map.State.Shape));

        // The first one is there once more, under its own letter.
        Type(Key.Q, Key.Z);
        Assert.Equal("select", Map.State.Tool);
        Type(Key.Q, Key.R, Key.R);
        Assert.Equal(("block", "create_room"), (Map.State.Tool, Map.State.Shape));
    }

    [Fact]
    public void LettersWorkBeforeAnythingIsDrawn_AlsoAllAtOnce()
    {
        _lab.Move(Free);
        foreach (var key in (Key[])[Key.Q, Key.R, Key.A])
        {
            _lab.Input.Press(key);
        }

        _lab.Frame();
        Assert.False(Wheel.IsOpen);
        Assert.Equal(("block", "create_arch"), (Map.State.Tool, Map.State.Shape));
    }

    [Fact]
    public void TheKeyAgainClosesIt_AndSoDoesTheRightButton()
    {
        Box();
        _lab.Move(Free);
        Type(Key.Q, Key.Q);
        Assert.False(Wheel.IsOpen);
        Type(Key.Q);
        Assert.True(Wheel.IsOpen);
        _lab.Down(MouseButton.Right);
        _lab.Up(MouseButton.Right);
        Assert.False(Wheel.IsOpen);
        _lab.Frame(3);
        Assert.False(ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopup)); // That button had nothing else to do.
        Assert.Equal(("select", 1), (Map.State.Tool, Map.Session.Selection.Objects.Length));
    }

    [Fact]
    public void AfterATapTheMouseChoosesWithAClick()
    {
        _lab.Move(Free);
        Type(Key.Q);
        _lab.Frame(20);
        _lab.Down();
        _lab.Up();
        Assert.False(Wheel.IsOpen); // In the middle that is nothing.
        Assert.Equal("select", Map.State.Tool);

        Type(Key.Q);
        _lab.Frame(20);
        _lab.Move(Free + new Vector2(80, 0));
        Assert.Equal("select", Map.State.Tool);
        _lab.Down();
        _lab.Up();
        Assert.Equal(("block", "create_cylinder"), (Map.State.Tool, Map.State.Shape));
        Assert.Empty(Map.Document.Objects()); // The click was for the wheel alone.
    }

    [Fact]
    public void PushingOnOpensWhatIsBehind_AndComingBackClosesIt()
    {
        _lab.Move(Free);
        Hold();
        _lab.Frame(20);
        var (way, beside) = (Vector2.Normalize(new Vector2(1, -1)), Vector2.Transform(Vector2.Normalize(new Vector2(1, -1)), System.Numerics.Matrix3x2.CreateRotation(-0.44f)));
        _lab.Move(Free + way * 170);
        _lab.Move(Free + beside * 170);
        _lab.Move(Free + way * 80);
        LetGo();
        Assert.Equal("create_room", Map.State.Shape);
        Type(Key.Q, Key.Z);

        _lab.Move(Free);
        Hold();
        _lab.Frame(20);
        _lab.Move(Free + way * 170);
        _lab.Move(Free + beside * 170);
        LetGo();
        Assert.Equal("create_arch", Map.State.Shape);
    }

    [Fact]
    public void ALongFlickIsTheMostUsedOneBehind()
    {
        Box();
        _lab.Move(Free);
        Hold();
        Jump(Free + Vector2.Normalize(new Vector2(1, 1)) * 200);
        LetGo();
        Assert.Equal(2, Map.Document.Objects().Count());
    }

    [Fact]
    public void ALetterOpensIt_AndTheMouseChoosesFromIt()
    {
        _lab.Move(Free);
        Type(Key.Q, Key.R);
        _lab.Frame(20);
        _lab.Move(Free + new Vector2(20, -20)); // On the way out it stays open.
        Assert.True(Wheel.IsOpen);
        _lab.Move(Free + Vector2.Transform(Vector2.Normalize(new Vector2(1, -1)), System.Numerics.Matrix3x2.CreateRotation(0.44f)) * 170);
        _lab.Down();
        _lab.Up();
        Assert.Equal(("block", "create_stairs"), (Map.State.Tool, Map.State.Shape));
    }

    [Fact]
    public void WhatHasNothingOfItsOwnStaysOpenWhenLetGoOnIt()
    {
        _lab.Move(Free);
        Type(Key.B);
        Assert.Equal("block", Map.State.Tool);
        Hold();
        _lab.Frame(20);
        _lab.Move(Free + new Vector2(-80, 0));
        LetGo();
        Assert.True(Wheel.IsOpen);
        _lab.Press(Key.D3, ImGuiKey._3);
        Assert.False(Wheel.IsOpen);
        Assert.Equal(0.5f, Map.Session.Grid.Size);
        Assert.Equal("block", Map.State.Tool);
    }

    [Fact]
    public void TheSearchOpensOverIt()
    {
        _lab.Move(Free);
        Type(Key.Q);
        _lab.Input.Press(Key.LeftSuper);
        _lab.Input.Press(Key.K);
        _lab.Frame();
        _lab.Input.Release(Key.K);
        _lab.Input.Release(Key.LeftSuper);
        _lab.Frame(3);
        Assert.False(Wheel.IsOpen);
        Assert.True(_lab.Packet.GetSingleton<IPanelOverlays>().HasKeyboard);
    }

    [Fact]
    public void WhoeverDrivesHasTheLetters()
    {
        _lab.Move(Free);
        Map.Keys.IsDriving = true;
        Assert.Empty(_lab.Panels.WheelOf(ActivePanel).Ring);
    }

    [Fact]
    public void TheKeysThatLeadSomewhereCanBeAskedFor()
    {
        _lab.Move(Free);
        var ways = Wheel.WaysIn(ActivePanel);
        Assert.Equal(["Q", "B"], ways.Single(way => way.Slice.Title == "Block").Keys);
        Assert.Equal(["Q", "R", "A"], ways.Single(way => way.Slice.Title == "Arch").Keys);
        Assert.Equal("B", ways.Single(way => way.Slice.Title == "Block").Slice.Shortcut); // It has a key without the wheel too.
        Assert.Null(ways.Single(way => way.Slice.Title == "Arch").Slice.Shortcut);
    }

    [Fact]
    public void EscGivesUp_AndDoesNothingElse()
    {
        Box();
        _lab.Move(Free);
        Hold();
        _lab.Move(Free + new Vector2(80, 80));
        _lab.Press(Key.Escape, ImGuiKey.Escape);
        Assert.False(Wheel.IsOpen);
        Assert.Single(Map.Session.Selection.Objects); // Esc alone would select nothing.
        _lab.Frame(5);
        Assert.False(Wheel.IsOpen); // Though the key is still down.
        LetGo();
        Assert.Single(Map.Document.Objects());
        Hold();
        Assert.True(Wheel.IsOpen);
        LetGo();
        _lab.Press(Key.Escape, ImGuiKey.Escape);
        Assert.False(Wheel.IsOpen); // Also when it stays.
        Assert.Single(Map.Session.Selection.Objects);
    }

    [Fact]
    public void MoveBeginsWhereTheHandIs()
    {
        Box();
        var on = _lab.On(LevelView.Top, new V3(1, 2, 1));
        _lab.Move(on);
        Hold();
        _lab.Move(on + new Vector2(0, -60));
        LetGo();
        Assert.True(Map.Transform.IsRunning);
        _lab.Frame(3);
        Assert.Equal(0, Map.Scene.Objects.Single().Bounds.Min.X, 3); // It has not jumped.
        _lab.Press(Key.Escape, ImGuiKey.Escape);
        Assert.False(Map.Transform.IsRunning);
    }

    [Fact]
    public void WhileItIsOpenNoOtherKeyAndNoClickReachTheEditor()
    {
        Box();
        _lab.Move(Free);
        Hold();
        _lab.Press(Key.B, ImGuiKey.B);
        _lab.Press(Key.Delete, ImGuiKey.Delete);
        Assert.True(Wheel.IsOpen);
        _lab.Down();
        _lab.Up();
        Assert.Equal("select", Map.State.Tool);
        Assert.Single(Map.Document.Objects());
        Assert.Single(Map.Session.Selection.Objects);
        LetGo();
    }

    [Fact]
    public void WithTheRightButtonItFliesDown()
    {
        var at = Map.State.Panes[LevelView.Perspective.Id()];
        _lab.Move(new Vector2(at.Position.X + at.Size.X / 2, at.Position.Y + at.Size.Y / 2));
        _lab.Down(MouseButton.Right);
        var before = Map.Session.Cameras[LevelView.Perspective.Id()].Position.Y;
        Hold();
        _lab.Frame(20);
        Assert.False(Wheel.IsOpen);
        Assert.True(Map.Session.Cameras[LevelView.Perspective.Id()].Position.Y < before);
        _lab.Up(MouseButton.Right);
        Assert.False(Wheel.IsOpen); // Nor when the button is let go first.
        LetGo();
    }

    [Fact]
    public void WhoTypesWritesAQ()
    {
        Box();
        _lab.Move(Free);
        _lab.Packet.GetSingleton<IPanelOverlays>().Toggle(IPanelOverlays.Commander);
        _lab.Frame(4);
        Assert.True(ImGui.GetIO().WantTextInput);
        Hold();
        Assert.False(Wheel.IsOpen);
        LetGo();
    }

    [Fact]
    public void APanelWithoutSlicesHasNoWheel()
    {
        _lab.Move(new Vector2(1500, 300));
        Assert.DoesNotContain(Map.State.Panes, pane => pane.Value.Contains(_lab.Input.MouseLocation));
        Hold();
        Assert.False(Wheel.IsOpen);
        LetGo();
    }

    [Fact]
    public void BesideTheBorderItMovesIn_AndAFlickStillCountsFromTheHand()
    {
        var pane = Map.State.Panes.Values.OrderBy(pane => pane.Position.X).ThenBy(pane => pane.Position.Y).First();
        var border = new Vector2(pane.Position.X + 4, pane.Position.Y + pane.Size.Y / 2);
        _lab.Move(border);
        Hold();
        Assert.True(Wheel.IsOpen);

        // The hand has not moved, so nothing is chosen, though the middle of the wheel is somewhere else.
        _lab.Frame(30);
        LetGo();
        Assert.Equal("select", Map.State.Tool);
        Type(Key.Q);

        Hold();
        Jump(border + new Vector2(40, 0));
        LetGo();
        Assert.Equal("create_cylinder", Map.State.Shape);
        Map.State.Tool = "select";
        Assert.Equal(border.X + 40, _lab.Input.MouseLocation.X); // Nobody moved the mouse.
    }

    [Fact]
    public void WhatCannotBeDoneSaysWhy()
    {
        Box();
        Map.Actions.Group();
        _lab.Frame(2);
        _lab.Move(Free);
        Hold();
        Jump(Free + new Vector2(-60, -60));
        LetGo();
        Assert.False(Map.Edit.IsOn);
        Assert.Contains("group", Map.Message.Text);
        Assert.True(Map.Message.IsProblem);
    }

    [Fact]
    public void TheMaterialMenuOpensAtTheMouse_AndGivesTheMaterial()
    {
        Box();
        Map.Actions.SetMaterial("brick");
        _lab.Frame(2);
        _lab.Move(Free);
        Hold();
        Jump(Free + new Vector2(0, 60));
        LetGo();
        _lab.Frame(4);
        Assert.True(ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopup));
        _lab.Press(Key.Escape, ImGuiKey.Escape);
        _lab.Frame(3);
        Assert.False(ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopup));
        Assert.Single(Map.Session.Selection.Objects);
    }

    [Fact]
    public void AModuleIsOnIt_AndItsMistakeEndsNothing()
    {
        Box();
        Map.Edit.Enter();
        _lab.Frame(2);
        _lab.Move(Free);
        Assert.Equal(["Move", "Turn", "Resize", "More"], _lab.Panels.WheelOf(ActivePanel).Ring.Select(slice => slice.Title));
        Hold();
        Jump(Free + new Vector2(0, 60));
        LetGo();
        _lab.Frame(3);
        Assert.False(Wheel.IsOpen);
    }

    [Fact]
    public void AnAgentReadsWhatIsOffered()
    {
        Box();
        _lab.Move(Free);
        var answer = _lab.Ask("panel-wheel", new { panel = ActivePanel });
        Assert.Equal(CommandStatus.Success, answer.Status);
        var slices = JsonSerializer.SerializeToElement(answer.Data).GetProperty("slices");
        Assert.Equal(("up", "Move"), (slices[0].GetProperty("place").GetString(), slices[0].GetProperty("title").GetString()));
        Assert.Equal(["below", "below", "below"], slices.EnumerateArray().Skip(7).Select(slice => slice.GetProperty("place").GetString()));
        Assert.Equal("Q G", string.Join(' ', slices[0].GetProperty("keys").EnumerateArray().Select(key => key.GetString())));
        Assert.Equal("Block selected", JsonSerializer.SerializeToElement(answer.Data).GetProperty("for").GetString());
    }
}

/// <summary>A slice of a module, in a place that corners leave free. It goes wrong when it is chosen.</summary>
public sealed class OneMore : IMapSlices
{
    public IReadOnlyList<WheelSlice> Of(IMapContext context, MapWheel wheel)
    {
        return context.Session.Selection.Editing == ElementKind.Corners ? [new WheelSlice("more", "More", Key.M, () => throw new InvalidOperationException("no")) { Place = WheelPlace.Down }] : [];
    }
}
