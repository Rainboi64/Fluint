//
// PanelKeysTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Tools;
using Fluint.Implementation.Geometry.Tests.Support;
using Fluint.Layer.Input;
using Fluint.Layer.UI.Panels;
using ImGuiNET;
using Xunit;
using Vector2 = System.Numerics.Vector2;

namespace Fluint.Editor.Map.Tests;

/// <summary>Panels on keys: a tap opens or closes, holding only shows.</summary>
[Collection("ImGui")]
public sealed class PanelKeysTests : IDisposable
{
    private readonly WindowLab _lab = new();

    public void Dispose()
    {
        _lab.Dispose();
    }

    [Fact]
    public void ATapClosesAPanelAndOpensItAgain()
    {
        Hold(Key.D1, 3);
        Assert.False(_lab.Layout.IsOpen("map.objects"));
        Hold(Key.D1, 3);
        Assert.True(_lab.Layout.IsInFront("map.objects"));
        Assert.True(_lab.Layout.Arrangement is { Main: PanelSplit });
    }

    [Fact]
    public void HoldingShowsItOnlyWhileTheKeysAreDown()
    {
        _lab.Layout.Close("map.files", "You");
        _lab.Frame(6);
        var version = _lab.Layout.Version;
        Hold(Key.D3, 60, () => Assert.Equal("map.files", _lab.Layout.Glimpse.Panel));
        Assert.Equal((version, PanelGlimpse.None), (_lab.Layout.Version, _lab.Layout.Glimpse));
        Assert.False(_lab.Layout.IsOpen("map.files"));

        // One that is there stays: there is nothing to look at that was not there.
        Hold(Key.D2, 60);
        Assert.True(_lab.Layout.IsInFront("map.details"));
    }

    [Fact]
    public void OnlyTheViews_AndBack()
    {
        Hold(Key.D0, 3);
        Assert.True(_lab.Layout.Glimpse.OnlyViews);
        Hold(Key.D1, 60, () => Assert.Equal("map.objects", _lab.Layout.Glimpse.Panel));
        Assert.True(_lab.Layout.Glimpse.OnlyViews);
        Hold(Key.D0, 3);
        Assert.False(_lab.Layout.Glimpse.OnlyViews);
        Assert.True(_lab.Layout.IsInFront("map.objects"));

        // Asked for by name, a panel is there again, and with it the others.
        Hold(Key.D0, 3);
        Hold(Key.D1, 3);
        Assert.True(_lab.Layout.IsInFront("map.objects"));
        Assert.False(_lab.Layout.Glimpse.OnlyViews);
    }

    [Fact]
    public void ItWorksInATextField_AndLeavesTheTextAlone()
    {
        _lab.Click(new Vector2(120, 122));
        Assert.True(ImGui.GetIO().WantTextInput);
        ImGui.GetIO().AddInputCharacter('a');
        _lab.Frame(2);
        Hold(Key.D3, 3);
        Assert.False(_lab.Layout.IsOpen("map.files"));
        Assert.Contains(_lab.Panels.Read("map.objects").Controls, control => control.Value as string == "a");
    }

    [Fact]
    public void TheMenuShowsTheKeys_AndSaysWhatIsThere()
    {
        var actions = _lab.Window.Menus.All.Single(menu => menu.Title == "View").Entries().ToDictionary(entry => entry.Item.Id);
        Assert.Equal($"{MapKeys.Command}+1", actions["panel.map.objects"].Item.Keys);
        Assert.Equal($"{MapKeys.Command}+0", actions["only_views"].Item.Keys);
        actions["only_views"].Run();
        actions = _lab.Window.Menus.All.Single(menu => menu.Title == "View").Entries().ToDictionary(entry => entry.Item.Id);
        Assert.True(actions["only_views"].IsChosen);
        Assert.False(actions["panel.map.objects"].IsChosen);
        actions["panel.map.objects"].Run();
        Assert.True(_lab.Layout.IsInFront("map.objects"));
    }

    [Fact]
    public void WhileAToolIsInUseTheyDoNothing()
    {
        _lab.Input.Press(MouseButton.Left);
        Hold(Key.D1, 3);
        _lab.Input.Release(MouseButton.Left);
        Assert.True(_lab.Layout.IsOpen("map.objects"));
    }

    [Fact]
    public void ADigitWithCmdIsNoSize()
    {
        var input = new ScriptedInput();
        input.Press(Key.LeftControl);
        input.Press(Key.D1);
        Assert.False(new TypedNumber().Take(new Fluint.Layer.Editor.Tools.InputFrame(input, default, 0, true, true)));
    }

    private void Hold(Key key, int frames, Action? during = null)
    {
        _lab.Input.Press(Key.LeftControl);
        _lab.Input.Press(key);
        _lab.Frame(frames);
        during?.Invoke();
        _lab.Input.Release(key);
        _lab.Input.Release(Key.LeftControl);
        _lab.Frame(6);
    }
}
