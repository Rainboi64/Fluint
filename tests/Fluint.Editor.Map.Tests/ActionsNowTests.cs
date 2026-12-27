//
// ActionsNowTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Numerics;
using Fluint.Editor.Map.Tools;
using Fluint.Editor.Map.Ui;
using Fluint.Layer.Levels.Map;
using Fluint.Implementation.Geometry.Tests.Support;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.UI.Panels;
using ImGuiNET;
using Xunit;
using V3 = Fluint.Layer.Mathematics.Vector3;

namespace Fluint.Editor.Map.Tests;

/// <summary>The one list of what can be done now and with which keys, which the search shows and others can ask for.</summary>
[Collection("ImGui")]
public sealed class ActionsNowTests : IDisposable
{
    private readonly WindowLab _lab = new(commander: true);

    private MapController Map => _lab.Map;

    private IReadOnlyList<PanelAction> Now => _lab.Panels.ActionsOf(MapViews.PanelOf(Map.State.ActiveView));

    public void Dispose()
    {
        _lab.Dispose();
    }

    private PanelAction Named(string title)
    {
        return Now.Single(action => action.Title == title);
    }

    private void Box(string name, V3 min, V3 max, bool isSelected = true)
    {
        Assert.True(Map.Editor.ExecuteJson(Map.Session, LevelJson.Serialize(new { op = "create_box", name, min, max })).Ok);
        _lab.Frame(2);
        if (isSelected)
        {
            Map.Session.Selection = LevelSelection.Of(Map.Scene.Objects.Single(item => item.Name == name).Id);
            _lab.Frame(2);
        }
    }

    [Fact]
    public void ItHasTheKeyAtOnceAndTheWayOverTheWheel_AndWhatIsInBothOnlyOnce()
    {
        Box("crate", new V3(0, 0, 0), new V3(2, 2, 2));
        var turn = Named("Turn");
        Assert.Equal(("R", "Q R", true, null), (turn.Keys.Single().Name, string.Join(' ', turn.OnWheel.Select(stroke => stroke.Name)), turn.IsForNow, turn.Problem));
        Assert.Equal([Key.R], turn.Keys[0].Keys);
        Assert.Equal(["R"], turn.Way);
        Assert.Equal(["Q", "D", "M"], Named("Mirror").Way);
        Assert.Contains("rotate", turn.OtherWords);
        Assert.Equal([$"{MapKeys.Command}+D", "Shift+D"], Named("Duplicate").Keys.Select(stroke => stroke.Name));
        Assert.Equal(["Q", "D", "D"], Named("Duplicate").OnWheel.Select(stroke => stroke.Name));
        Assert.False(Now.Single(action => action.Id == "undo").IsForNow);
        Assert.Equal(["Q"], Named("What fits now, on a wheel").Way);

        Map.Session.Selection = LevelSelection.Empty;
        _lab.Frame(2);
        Assert.Empty(Named("Turn").OnWheel);
        Assert.NotNull(Named("Turn").Problem);
        Assert.Equal(["Q", "R", "S"], Named("Stairs").Way);
    }

    [Fact]
    public void EverythingWithAKeyIsInItAtSomeMoment_AndNoKeyMeansTwoThingsAtOnce()
    {
        var seen = new HashSet<string>();
        var twice = new List<string>();
        Look("nothing");
        _lab.Window.Start.Show();
        _lab.Frame(2);
        Look("the start screen");
        Assert.Equal(["N"], Named("Begin a new level").Way);
        Assert.Empty(Named("Turn").Keys); // Nothing behind it has a key.
        _lab.Window.Start.Hide();
        _lab.Frame(2);
        Box("crate", new V3(0, 0, 0), new V3(2, 2, 2));
        Look("an object");
        foreach (var tool in Map.Tools.Where(tool => !tool.IsForElements))
        {
            Map.Session.Selection = LevelSelection.Of(Map.Scene.Objects.Take(1).Select(item => item.Id));
            Map.State.Tool = tool.Id;
            _lab.Frame(3);
            Look(tool.Id);
            Press(Key.Escape, ImGuiKey.Escape);
            Press(Key.Escape, ImGuiKey.Escape);
        }

        Map.State.Tool = "select";
        Map.Session.Selection = LevelSelection.Of(Map.Scene.Objects.Take(1).Select(item => item.Id));
        _lab.Frame(2);
        _lab.Move(_lab.On(LevelView.Top, new V3(1, 2, 1)));
        Press(Key.G, ImGuiKey.G);
        Assert.True(Map.Transform.IsRunning);
        Look("moving");
        Press(Key.Escape, ImGuiKey.Escape);
        Press(Key.O, ImGuiKey.O);
        Assert.True(Map.Transform.HasCounts);
        Look("rounding");
        Press(Key.Escape, ImGuiKey.Escape);

        Map.Edit.Enter();
        foreach (var kind in Enum.GetValues<ElementKind>())
        {
            Map.Edit.Choose(kind);
            _lab.Frame(2);
            Look($"edit {kind}");
        }

        Map.Edit.Leave();
        _lab.Click(_lab.On(LevelView.Perspective, new V3(1, 2, 1)));
        Map.Walk.Toggle();
        _lab.Frame(2);
        Look("walking");
        Assert.Contains("W", Named("Go forward").Way);
        Assert.Null(Named("Go forward").Condition);
        Map.Session.Selection = LevelSelection.Empty;
        _lab.Frame(2);
        Assert.Equal("Flying", Map.WheelOf(Map.State.ActiveView)?.Title);

        Assert.Empty(twice);
        // Those of modules that are not in this window have no tool here. Everything else that is known has a key at some moment.
        var missing = Map.Keys.Actions.Where(action => Map.Keys.CombinationsOf(action).Any() && !seen.Contains(action)).Order().ToList();
        Assert.Empty(missing);
        return;

        void Look(string where)
        {
            var now = Now;
            Assert.Equal(now.Count, now.Select(action => action.Id).Distinct().Count());
            Assert.All(now, action => Assert.False(string.IsNullOrWhiteSpace(action.Title), action.Id));
            // The keyboard with all of them opens everywhere, and its key is nobody else's.
            Assert.Equal("keys", Assert.Single(now, action => action.Keys.Any(stroke => stroke.Keys.Contains(Key.Slash))).Id);
            seen.UnionWith(now.Where(action => action.Keys.Count > 0).Select(action => action.Binding!));
            twice.AddRange(now.Where(action => action is { Problem: null, Condition: null }).SelectMany(action => action.Keys.Select(stroke => (stroke.Name, action.Title))).GroupBy(one => one.Name)
                .Where(group => group.Count() > 1).Select(group => $"{where}: {group.Key} is {string.Join(" and ", group.Select(one => one.Title))}"));
        }
    }

    private void Press(Key key, ImGuiKey same)
    {
        _lab.Press(key, same);
        _lab.Frame(2);
    }
}
