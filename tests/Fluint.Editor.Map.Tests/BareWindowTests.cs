//
// BareWindowTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Panels;
using Fluint.Editor.Map.Ui;
using Fluint.Layer.Ecs;
using Fluint.Layer.Finding;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.UI.Panels;
using ImGuiNET;
using Xunit;
using V3 = Fluint.Layer.Mathematics.Vector3;
using Vector2 = System.Numerics.Vector2;

namespace Fluint.Editor.Map.Tests;

/// <summary>The window as a new person sees it: four views, a thin line at the top, and a line at the bottom that comes and goes.</summary>
[Collection("ImGui")]
public sealed class BareWindowTests : IDisposable
{
    private static readonly string[] Views = ["map.view", "map.view#2", "map.view#3", "map.view#4"];

    private readonly WindowLab _lab = new(commander: true, workspace: "views");

    private MapController Map => _lab.Map;

    private LinePanel Line => _lab.Packet.GetInstances().OfType<LinePanel>().Single();

    public void Dispose()
    {
        _lab.Dispose();
    }

    [Fact]
    public void ItStartsWithNothingButTheViews()
    {
        Assert.Equal("views", _lab.Layout.Workspaces[0].Id);
        Assert.Equal(Views, Across(_lab.Layout.Arrangement.Main!).Order());
        Assert.Equal(1600, Map.State.Panes.Values.Max(pane => pane.Position.X + pane.Size.X), 1f);
        Assert.Equal(900, Map.State.Panes.Values.Max(pane => pane.Position.Y + pane.Size.Y), 1f);
    }

    [Fact]
    public void EveryPanelComesToItsPlace_InAnyOrder()
    {
        string[] wanted = [ObjectsPanel.PanelId, DetailsPanel.PanelId, FilesPanel.PanelId];
        foreach (var order in (string[][])[wanted, [.. wanted.Reverse()], [wanted[1], wanted[2], wanted[0]]])
        {
            foreach (var panel in order)
            {
                _lab.Layout.Open(panel, "You");
            }

            _lab.Frame(6);
            var main = Assert.IsType<PanelSplit>(_lab.Layout.Arrangement.Main);
            // Whichever came last is outside, but the order from left to right is always the same.
            var names = Across(main).ToList();
            Assert.Equal(ObjectsPanel.PanelId, names[0]);
            Assert.Equal(DetailsPanel.PanelId, names[^1]);
            foreach (var panel in order)
            {
                _lab.Layout.Close(panel, "You");
            }

            Assert.Equal(Views, Across(_lab.Layout.Arrangement.Main!).Order());
        }
    }

    private static IEnumerable<string> Across(PanelArea area)
    {
        return area is PanelSplit split ? Across(split.First).Concat(Across(split.Second)) : ((PanelTabs)area).Panels;
    }

    [Fact]
    public void ChatIsBelowDetails_WhicheverWasThereFirst()
    {
        var modules = (DetailsPanel.PanelId, MapWorkspace.ChatPanelId);
        foreach (var (first, second) in (ReadOnlySpan<(string, string)>)[modules, (modules.Item2, modules.Item1), modules])
        {
            _lab.Layout.Open(first, "You");
            _lab.Frame(4);
            Assert.Equal(first, Assert.IsType<PanelTabs>(Assert.IsType<PanelSplit>(_lab.Layout.Arrangement.Main).Second).Panels[0]);
            _lab.Layout.Close(first, "You");
            _lab.Layout.Open(second, "You");
            _lab.Layout.Open(first, "You");
            _lab.Frame(4);
            var side = Assert.IsType<PanelSplit>(Assert.IsType<PanelSplit>(_lab.Layout.Arrangement.Main).Second);
            Assert.Equal((PanelDirection.Down, DetailsPanel.PanelId, MapWorkspace.ChatPanelId),
                (side.Direction, ((PanelTabs)side.First).Panels[0], ((PanelTabs)side.Second).Panels[0]));
            _lab.Layout.Close(second, "You");
            _lab.Layout.Close(first, "You");
        }
    }

    [Fact]
    public void WhatTheBarsHad_IsInTheMenuWithItsKeys_AndIsFound()
    {
        var actions = _lab.Window.Menus.All.SelectMany(menu => menu.Entries()).ToList();
        Assert.Equal(actions.Count, actions.Select(entry => entry.Item.Id).Distinct().Count());
        var finders = _lab.Packet.GetInstances().OfType<IFindSource>().ToList();
        foreach (var id in (string[])
                 [
                     "tool.select", "tool.block", "tool.brush", "edit_mode", "arrows.move", "arrows.rotate", "arrows.resize", "undo", "redo", "snap", "grid_smaller", "grid_larger",
                     "frame", "fill", "kind.corners", "kind.edges", "kind.faces", $"follow.{MapKeys.Move}", $"follow.{MapKeys.Extrude}", $"follow.{MapKeys.Inset}", "next_workspace"
                 ])
        {
            var entry = actions.Single(entry => entry.Item.Id == id);
            Assert.False(string.IsNullOrEmpty(entry.Item.Keys), $"{id} has no key.");
            Assert.True(IsFound(entry.Item), $"{id} is not found.");
        }

        Assert.All((string[])["grid.0.25", "workspace.map", "workspace.modelling"], id => Assert.True(IsFound(actions.Single(entry => entry.Item.Id == id).Item)));

        bool IsFound(PanelMenuItem item)
        {
            return finders.Any(finder => finder.Look()(new FindRequest(new FindWords(item.Label), 20, [])).Any(found => item.Id == found.Id || item.Id == $"tool.{found.Id}"));
        }
    }

    [Fact]
    public void TheMenuDoesWhatItSays()
    {
        Run("arrows.rotate");
        Assert.Equal(MapGizmo.Rotate, Map.State.Gizmo);
        Run("grid.0.25");
        Assert.Equal(0.25f, Map.Session.Grid.Size);
        Assert.True(Entry("grid.0.25").IsChosen);
        Run("grid_larger");
        Assert.Equal(0.5f, Map.Session.Grid.Size);
        var snaps = Map.Session.Grid.Snap;
        Run("snap");
        Assert.NotEqual(snaps, Map.Session.Grid.Snap);
        Run("tool.block");
        Assert.Equal("block", Map.State.Tool);
        Run("workspace.map");
        Assert.True(_lab.Layout.IsOpen(ObjectsPanel.PanelId));
        Run("next_workspace");
        Assert.Equal("modelling", _lab.Layout.Workspace.Id);
        Run("next_workspace");
        Assert.Equal("views", _lab.Layout.Workspace.Id);

        void Run(string id)
        {
            Entry(id).Run();
            _lab.Frame(4);
        }

        MapMenuEntry Entry(string id)
        {
            return _lab.Window.Menus.All.SelectMany(menu => menu.Entries()).Single(entry => entry.Item.Id == id);
        }
    }

    [Fact]
    public void TheArrowsHaveKeys()
    {
        _lab.Move(_lab.On(LevelView.Top, new V3(5, 0, 5)));
        _lab.Input.Press(Key.LeftShift);
        _lab.Press(Key.S, ImGuiKey.S);
        _lab.Input.Release(Key.LeftShift);
        Assert.Equal(MapGizmo.Resize, Map.State.Gizmo);
        Assert.False(Map.Transform.IsRunning);
    }

    [Fact]
    public void TheMenuOpensFromItsButton()
    {
        _lab.Click(new Vector2(20, 15));
        Assert.True(ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopup));
        _lab.Press(Key.Escape, ImGuiKey.Escape);
        Assert.False(ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopup));
    }

    [Fact]
    public void ANewPersonReadsHowToBegin_UntilTheyHaveBuiltSomething()
    {
        _lab.Frame(60 * 20);
        Assert.True(Line.IsOpen);
        Assert.Contains("draw a block", Words());
        Assert.Contains($"{MapKeys.Command}+K", Words());

        Box();
        Assert.False(Line.IsOpen);
        Map.Actions.Undo();
        _lab.Frame(2);
        Assert.Empty(Map.Scene.Objects);
        Assert.False(Line.IsOpen && Words().Contains("draw a block"));
    }

    [Fact]
    public void AMessageGoes_AndAnErrorStaysLonger()
    {
        Box();
        Map.Say("Saved it.");
        _lab.Frame(60 * 3);
        Assert.Equal("Saved it.", Words());
        _lab.Frame(60 * 2);
        Assert.False(Line.IsOpen);

        Map.Say("It did not work.", true);
        _lab.Frame(60 * 9);
        Assert.True(Line.IsOpen);
        _lab.Frame(60 * 2);
        Assert.False(Line.IsOpen);
        Assert.Equal("It did not work.", Map.Message.Text); // For whoever asks what was wrong.
    }

    [Fact]
    public void TheSameMessageAgain_HasItsWholeTime()
    {
        Box();
        Map.Say("Saved it.");
        _lab.Frame(60 * 3);
        Map.Say("Saved it.");
        _lab.Frame(60 * 3);
        Assert.True(Line.IsOpen);
    }

    [Fact]
    public void TheSizeOfTheGridIsSaidWhenItChanges()
    {
        Box();
        _lab.Move(_lab.On(LevelView.Top, new V3(5, 0, 5)));
        _lab.Press(Key.LeftBracket, ImGuiKey.LeftBracket);
        Assert.StartsWith("Grid ", Words());
        _lab.Frame(60 * 5);
        Assert.False(Line.IsOpen);
    }

    [Fact]
    public void WhatAnAgentDid_CanBeTakenBackFromTheLine_AlsoByAnAgent()
    {
        Box();
        _lab.Layout.Open(ObjectsPanel.PanelId, "claude");
        _lab.Frame(3);
        Assert.Contains("claude opened", Words());
        _lab.Panels.Press("map.line", "undo");
        _lab.Frame(6);
        Assert.False(_lab.Layout.IsOpen(ObjectsPanel.PanelId));
    }

    [Fact]
    public void AToolSaysWhatItCanDo_Once()
    {
        Box();
        _lab.Move(_lab.On(LevelView.Top, new V3(5, 0, 5)));
        _lab.Press(Key.B, ImGuiKey.B);
        Assert.Contains("Drag: a", Words());
        _lab.Frame(60 * 9);
        Assert.False(Line.IsOpen);

        _lab.Press(Key.Escape, ImGuiKey.Escape);
        _lab.Frame(4);
        _lab.Press(Key.B, ImGuiKey.B);
        Assert.Contains("Drag: a", Words());
    }

    [Theory]
    [InlineData(1600)]
    [InlineData(1000)] // Too narrow for the words: they go on in a second line.
    public void TheLineStaysInsideOfTheViews(int width)
    {
        Box();
        ImGui.GetIO().DisplaySize = new Vector2(width, 900);
        _lab.Layout.Open(ObjectsPanel.PanelId, "You");
        _lab.Layout.Open(DetailsPanel.PanelId, "You");
        _lab.Frame(6);
        Map.Say(string.Join(' ', Enumerable.Repeat("word", 25)));
        _lab.Frame(4);
        var views = Views.Select(MapViews.ViewIn).Select(id => Map.State.Panes[id!]).ToList();
        ImGui.NewFrame();
        ImGui.Begin("###overlay/map.line");
        var (at, size) = (ImGui.GetWindowPos(), ImGui.GetWindowSize());
        ImGui.End();
        ImGui.Render();
        Assert.InRange(at.X, views.Min(pane => pane.Position.X), width);
        Assert.InRange(at.X + size.X, at.X + 300, views.Max(pane => pane.Position.X + pane.Size.X));
        Assert.InRange(at.Y + size.Y, 0, views.Max(pane => pane.Position.Y + pane.Size.Y));
        Assert.Equal(width == 1000, size.Y > 38);
    }

    [Fact]
    public void WhileSomethingIsDragged_ItsSizeIsThere_AndTheMouseGoesThrough()
    {
        Box();
        Map.Session.Selection = LevelSelection.Of(Map.Scene.Objects[0].Id);
        _lab.Frame(2);
        _lab.Move(_lab.On(LevelView.Top, new V3(0.5f, 1, 0.5f)));
        _lab.Press(Key.G, ImGuiKey.G);
        _lab.Frame(60 * 12);
        Assert.True(Line.IsOpen);
        Assert.Contains("1 × 1 × 1", Words());
        Assert.True(Line.Place.LetsThrough);
        _lab.Press(Key.Escape, ImGuiKey.Escape);
        Assert.False(Line.IsOpen);
    }

    [Fact]
    public void AClickOnTheGroupInThePath_SelectsIt()
    {
        Box();
        Map.Session.Selection = LevelSelection.Of(Map.Scene.Objects[0].Id);
        Map.Actions.Group();
        _lab.Frame(4);
        var group = Map.Session.Selection.Objects.First();
        Map.Session.Selection = LevelSelection.Of(Map.Scene.Objects.Single(item => item.Name == "crate").Id);
        _lab.Frame(4);
        for (var x = 1590f; x > 1300 && Map.Session.Selection.Objects.First() != group; x -= 8)
        {
            _lab.Click(new Vector2(x, 15));
        }

        Assert.Equal(group, Map.Session.Selection.Objects.First());
    }

    private string Words()
    {
        return string.Join(" ", _lab.Panels.Read("map.line").Controls.Where(control => control.Kind == PanelControlKind.Text).Select(control => control.Label));
    }

    private void Box()
    {
        var result = Map.Editor.ExecuteJson(Map.Session, LevelJson.Serialize(new { op = "create_box", name = "crate", min = new V3(0, 0, 0), max = new V3(1, 1, 1) }));
        Assert.True(result.Ok, result.Error?.Message);
        _lab.Frame(2);
    }
}
