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
        Jump(Free + new Vector2(-40, 0));
        LetGo();
        Assert.Equal(("block", "create_arch"), (Map.State.Tool, Map.State.Shape));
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

    [Fact]
    public void TheKeyOnceMoreTurnsThePage_AndBack()
    {
        OneMore.HasPage = true;
        try
        {
            _lab.Move(Free);
            foreach (var expected in new[] { "block", "page", "block", "page" })
            {
                (Map.State.Tool, OneMore.HasRun) = ("select", false);
                Hold();
                LetGo(); // In the middle: nothing happens.
                Assert.False(Wheel.IsOpen);
                Assert.Equal(("select", false), (Map.State.Tool, OneMore.HasRun));
                if (expected == "page")
                {
                    Hold();
                    _lab.Frame(20);
                    _lab.Move(Free + new Vector2(0, -80));
                    LetGo();
                    Assert.True(OneMore.HasRun);
                }
                else
                {
                    Hold();
                    LetGo();
                    Hold();
                    _lab.Frame(20);
                    _lab.Move(Free + new Vector2(0, -80));
                    LetGo();
                    Assert.Equal(("block", false), (Map.State.Tool, OneMore.HasRun));
                }

                _lab.Move(Free);
                _lab.Frame(60);
            }

            // Later it is a new wheel, on the first page.
            Hold();
            LetGo();
            _lab.Frame(60);
            OneMore.HasRun = false;
            Hold();
            _lab.Move(Free + new Vector2(0, -80));
            LetGo();
            Assert.False(OneMore.HasRun);
        }
        finally
        {
            OneMore.HasPage = false;
        }
    }

    [Fact]
    public void AClickOnTheLineTurnsThePageToo()
    {
        OneMore.HasPage = true;
        try
        {
            _lab.Move(Free);
            OneMore.HasRun = false;
            Hold();
            _lab.Frame(20);
            var line = Free + new Vector2(0, 122 + 20);
            _lab.Move(line);
            _lab.Click(line);
            Assert.True(Wheel.IsOpen);
            _lab.Frame(20);
            _lab.Move(line + new Vector2(0, -80));
            LetGo();
            Assert.True(OneMore.HasRun);
            Assert.Equal("select", Map.State.Tool);
        }
        finally
        {
            OneMore.HasPage = false;
        }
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
        _lab.Down();
        _lab.Up();
        Assert.True(Wheel.IsOpen);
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
        Assert.Equal(["Move", "Turn", "Resize", "More"], _lab.Panels.WheelOf(ActivePanel).OrderBy(slice => slice.Place).Select(slice => slice.Title));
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
        Assert.Equal(8, slices.GetArrayLength());
    }
}

/// <summary>A slice of a module, in a place that corners leave free. It goes wrong when it is chosen.</summary>
public sealed class OneMore : IMapSlices
{
    public static bool HasPage { get; set; }

    public static bool HasRun { get; set; }

    public IReadOnlyList<WheelSlice> Of(IMapContext context)
    {
        if (HasPage)
        {
            return [new WheelSlice("paged", WheelPlace.Up, "Paged", () => HasRun = true) { Page = new WheelPage("a-page", "Others") }];
        }

        return context.Session.Selection.Editing == ElementKind.Corners ? [new WheelSlice("more", WheelPlace.Down, "More", () => throw new InvalidOperationException("no"))] : [];
    }
}
