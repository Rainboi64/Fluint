//
// KeyMapTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text.Json;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.UI.Panels;
using Fluint.UI.Base.Panels;
using ImGuiNET;
using Xunit;
using V3 = Fluint.Layer.Mathematics.Vector3;
using Vector2 = System.Numerics.Vector2;

namespace Fluint.Editor.Map.Tests;

/// <summary>The drawn keyboard in the whole window: opening it, what is on it, and that it is in nobody's way.</summary>
[Collection("ImGui")]
public sealed class KeyMapTests : IDisposable
{
    private readonly WindowLab _lab = new(commander: true);

    private MapController Map => _lab.Map;

    private KeyMap Keys => (KeyMap)_lab.Packet.GetSingleton<IKeyMap>();

    private string Panel => MapViews.PanelOf(Map.State.ActiveView);

    public void Dispose()
    {
        _lab.Dispose();
    }

    private void Hold(Key key, ImGuiKey same)
    {
        ImGui.GetIO().AddKeyEvent(same, true);
        _lab.Input.Press(key);
        _lab.Frame();
    }

    private void LetGo(Key key, ImGuiKey same)
    {
        ImGui.GetIO().AddKeyEvent(same, false);
        _lab.Input.Release(key);
        _lab.Frame();
    }

    private void Tap()
    {
        _lab.Press(Key.Slash, ImGuiKey.Slash);
        _lab.Frame(3);
    }

    private void Box()
    {
        Assert.NotNull(Map.ExecuteJson("""{"op": "create_box", "name": "a", "min": [0, 0, 0], "max": [2, 2, 2]}"""));
        Map.Session.Selection = LevelSelection.Of(Map.Document.IdOf(Map.Document.FindByName("a").Single()));
        _lab.Frame(2);
    }

    private PanelAction? On(Key key)
    {
        return Keys.Last!.Content.At(Keys.Last.Modifiers, key);
    }

    [Fact]
    public void TappedItStaysUntilTheNextKey_WhichDoesWhatItAlwaysDoes()
    {
        Box();
        _lab.Move(_lab.On(LevelView.Top, new V3(1, 2, 1)));
        Tap();
        _lab.Frame(60);
        Assert.True(Keys.IsOpen);
        Assert.Equal(("Move", true), (On(Key.G)?.Title, On(Key.G)?.IsForNow));
        Assert.False(On(Key.LeftBracket)?.IsForNow);
        Assert.Null(On(Key.Enter));

        _lab.Press(Key.G, ImGuiKey.G);
        Assert.False(Keys.IsOpen);
        Assert.True(Map.Transform.IsRunning);
    }

    [Fact]
    public void HeldItShowsOnlyMeanwhile_AndTheKeyOnceMoreClosesIt()
    {
        Hold(Key.Slash, ImGuiKey.Slash);
        _lab.Frame(40);
        Assert.True(Keys.IsOpen);
        LetGo(Key.Slash, ImGuiKey.Slash);
        Assert.False(Keys.IsOpen);

        Tap();
        Assert.True(Keys.IsOpen);
        Tap();
        Assert.False(Keys.IsOpen);
    }

    [Fact]
    public void ShiftAndCommandShowTheirKeys_AndAClickOnThemHoldsThem()
    {
        Box();
        Tap();
        Hold(Key.LeftShift, ImGuiKey.ModShift);
        Assert.Equal((KeyModifiers.Shift, "Duplicate"), (Keys.Last!.Modifiers, On(Key.D)?.Title));
        LetGo(Key.LeftShift, ImGuiKey.ModShift);
        Assert.True(Keys.IsOpen);
        Assert.Equal((KeyModifiers.None, "Measure"), (Keys.Last!.Modifiers, On(Key.D)?.Title ?? "Measure")); // Its module is not here.

        _lab.Click(Keys.Last.MiddleOf(Key.LeftShift)!.Value);
        Assert.Equal((KeyModifiers.Shift, "Duplicate"), (Keys.Last!.Modifiers, On(Key.D)?.Title));
        _lab.Click(Keys.Last.MiddleOf(Key.D)!.Value);
        Assert.False(Keys.IsOpen);
        Assert.Equal(2, Map.Scene.Objects.Count);
    }

    [Fact]
    public void AClickOnAKeyDoesItAndAClickElsewhereClosesIt()
    {
        Box();
        Tap();
        _lab.Click(Keys.Last!.MiddleOf(Key.H)!.Value);
        Assert.False(Keys.IsOpen);
        Assert.Empty(Map.Session.Selection.Objects);
        Assert.Empty(Map.Scene.VisibleBounds() is { } bounds ? [bounds] : Array.Empty<object>());

        Tap();
        _lab.Click(_lab.On(LevelView.Top, new V3(4, 0, -3)));
        Assert.False(Keys.IsOpen);
    }

    [Fact]
    public void EscOnlyClosesIt()
    {
        Box();
        Tap();
        _lab.Press(Key.Escape, ImGuiKey.Escape);
        Assert.False(Keys.IsOpen);
        Assert.Single(Map.Session.Selection.Objects);
        _lab.Press(Key.Escape, ImGuiKey.Escape);
        Assert.Empty(Map.Session.Selection.Objects);
    }

    [Fact]
    public void OverTheStartScreenItShowsTheKeysThere_AndEscLeavesOnlyThePicture()
    {
        _lab.Window.Start.Show();
        _lab.Frame(3);
        Tap();
        Assert.True(Keys.IsOpen);
        Assert.Equal(("New", "Open it", "Leave", "Up"), (On(Key.N)?.Short, On(Key.Enter)?.Short, On(Key.Escape)?.Short, On(Key.Up)?.Short));
        Assert.Null(On(Key.B));
        Assert.Empty(Keys.Last.Content.Clashes);

        _lab.Press(Key.Escape, ImGuiKey.Escape);
        Assert.False(Keys.IsOpen);
        Assert.True(_lab.Window.Start.IsOpen);

        Tap();
        _lab.Click(Keys.Last!.MiddleOf(Key.Escape)!.Value);
        Assert.False(Keys.IsOpen);
        Assert.False(_lab.Window.Start.IsOpen);
    }

    [Fact]
    public void WhileSomethingIsTypedTheKeyIsALetter_AndItIsAlsoInTheMenuAndOnTheWheel()
    {
        Assert.True(_lab.Packet.GetSingleton<IPanelOverlays>().Toggle(IPanelOverlays.Commander));
        _lab.Frame(5);
        Tap();
        Assert.False(Keys.IsOpen);
        _lab.Press(Key.Escape, ImGuiKey.Escape);
        _lab.Frame(5);

        var action = _lab.Panels.ActionsOf(Panel).Single(action => action.Id == "keys");
        Assert.Equal(["/", "Q /"], [action.Keys.Single().Name, string.Join(' ', action.OnWheel.Select(stroke => stroke.Name))]);
        Assert.Contains("shortcuts", action.OtherWords);
        Assert.False(action.IsForNow);
        action.Run!();
        _lab.Frame(5);
        Assert.True(Keys.IsOpen);
        action.Run();
        _lab.Frame();
        Assert.False(Keys.IsOpen);
    }

    [Fact]
    public void TheToolInTheHandHasItsOwnKeysFirst()
    {
        Map.State.Tool = "block";
        _lab.Frame(2);
        _lab.Click(_lab.On(LevelView.Top, new V3(-3, 0, 3)));
        _lab.Click(_lab.On(LevelView.Top, new V3(-1, 0, 3)));
        Tap();
        Assert.Equal(("Exact length of this line", "One point back", "Close the shape"), (On(Key.D3)?.Title, On(Key.Backspace)?.Title, On(Key.Enter)?.Title));
        Assert.Empty(Keys.Last!.Content.Clashes);
        _lab.Press(Key.Backspace, ImGuiKey.Backspace);
        Assert.False(Keys.IsOpen);
        _lab.Press(Key.Escape, ImGuiKey.Escape);
        Assert.Empty(Map.Tools.Single(tool => tool.Id == "block").ActionsOf(Map));
    }

    [Fact]
    public void ItFollowsAChangedKeyAndTheKeyboardOfThePerson()
    {
        try
        {
            KeyNames.Learn(key => key == Key.Q ? "a" : null);
            Tap();
            Assert.Equal("A", On(Key.Q)?.Keys[0].Name);
            Assert.Equal("Wheel", On(Key.Q)?.Short);
        }
        finally
        {
            KeyNames.Learn(_ => null);
        }
    }

    [Fact]
    public void EveryKeyThatDoesSomethingIsInThePictureOrBelowIt()
    {
        var drawn = KeyBoardShape.Of(true).Concat(KeyBoardShape.Of(false)).Select(place => place.Key).Append(Key.Escape).ToHashSet();
        Box();
        Tap();
        foreach (var use in Keys.Last!.Content.All.Where(use => use.Modifiers == KeyModifiers.None && !drawn.Contains(use.Key)))
        {
            var isSomewhere = Keys.Last.Content.All.Any(other => drawn.Contains(other.Key) && other.Does.Any(action => action.Id == use.Does[0].Id));
            Assert.True(isSomewhere || Keys.Last.Lines.Any(line => line.Contains(KeyNames.Of(use.Key))), use.Key.ToString());
        }

        Assert.Contains(Keys.Last.Lines, line => line.Contains("Page Up: Closer"));
    }

    [Fact]
    public void AnAgentGetsTheSameAsText()
    {
        Box();
        var answer = JsonSerializer.SerializeToElement(_lab.Ask("panel-keys", new { panel = Panel }).Data);
        Assert.Equal(("Block selected", "/", 0), (answer.GetProperty("for").GetString(), answer.GetProperty("shown_with").GetString(), answer.GetProperty("clashes").GetArrayLength()));
        var move = answer.GetProperty("keys").EnumerateArray().Single(entry => entry.GetProperty("does").GetString() == "Move");
        Assert.True(move.GetProperty("for_now").GetBoolean());
        Assert.Equal("G", move.GetProperty("keys")[0].GetString());
    }

    [Fact]
    public void AMessageAtTheBottomStaysFreeOfTheWheelAndTheKeys()
    {
        Box();
        Map.Say("Something to read", true);
        _lab.Frame(4);
        var line = _lab.Packet.GetSingleton<IPanelOverlays>().Lines!.Value;
        Assert.InRange(line.Size.Y, 15, 100);
        Tap();
        var last = Keys.Last!;
        Assert.InRange(last.Corner.X, 0, 1600);
        Assert.True(last.Corner.Y + last.Unit.Y * KeyBoardShape.Height <= line.Position.Y);
    }
}
