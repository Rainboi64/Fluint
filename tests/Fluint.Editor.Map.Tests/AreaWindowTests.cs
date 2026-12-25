//
// AreaWindowTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Storage;
using Fluint.Layer.UI.Panels;
using ImGuiNET;
using Assert = Xunit.Assert;
using Vector2 = System.Numerics.Vector2;
using V3 = Fluint.Layer.Mathematics.Vector3;

namespace Fluint.Editor.Map.Tests;

/// <summary>Views as places of the window: what the person does with them, what is remembered, and what agents can do.</summary>
[Xunit.Collection("ImGui")] // ImGui has one current context for the whole process, so these take turns.
public sealed class AreaWindowTests : IDisposable
{
    private const string Person = "You";
    private readonly Kept _states = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("fluint-areas-").FullName;
    private WindowLab _lab;

    public AreaWindowTests()
    {
        _lab = new WindowLab(states: _states, folder: _folder);
    }

    private MapState State => _lab.Map.State;

    private LevelSession Session => _lab.Map.Session;

    public void Dispose()
    {
        _lab.Dispose();
    }

    private JsonElement Do(string command, object arguments)
    {
        var result = _lab.Ask(command, arguments);
        Assert.True(result.Status == CommandStatus.Success, result.Message);
        _lab.Frame(6);
        return JsonSerializer.SerializeToElement(result.Data);
    }

    private string Fail(string command, object arguments)
    {
        var result = _lab.Ask(command, arguments);
        Assert.NotEqual(CommandStatus.Success, result.Status);
        return result.Message;
    }

    private void Restart()
    {
        _lab.Dispose();
        _lab = new WindowLab(states: _states, folder: _folder);
    }

    private string Directions()
    {
        return string.Join(" ", State.Views.OrderBy(view => int.Parse(view.Key)).Select(view => $"{view.Key}:{LevelViews.NameOf(view.Value.Direction)}"));
    }

    private Vector2 Middle(string view)
    {
        var pane = State.Panes[view];
        return new Vector2(pane.Position.X + pane.Size.X / 2, pane.Position.Y + pane.Size.Y / 2);
    }

    [Xunit.Fact]
    public void AViewIsDividedTurnedAndClosed_AndEverythingCanBeUndone()
    {
        Assert.Equal("1:top 2:3d 3:front 4:left", Directions());
        var camera = Session.Cameras["2"];
        _lab.Layout.Split("map.view#2", PanelSide.Right, null, Person);
        _lab.Frame(6);
        Assert.Equal("1:top 2:3d 3:front 4:left 5:3d", Directions());
        Assert.Equal(5, State.Panes.Count);
        Assert.Equal(camera, Session.Cameras["5"]); // It begins with what the other half shows.

        _lab.Move(Middle("5"));
        _lab.Input.MouseScrollDelta = new Layer.Mathematics.Vector2(0, 3);
        _lab.Frame();
        _lab.Input.MouseScrollDelta = default;
        _lab.Frame(2);
        Assert.NotEqual(camera, Session.Cameras["5"]);
        Assert.Equal(camera, Session.Cameras["2"]);

        var target = Session.Cameras["5"].Target;
        _lab.Layout.Show("map.view#5", "map.view:back", Person);
        _lab.Frame(6);
        Assert.Equal(LevelView.Back, _lab.Map.ViewOf("5")!.Direction);
        Assert.True(V3.Distance(target, Session.Cameras["5"].Target) < 1e-3f);

        _lab.Layout.Close("map.view#1", Person);
        _lab.Frame(6);
        Assert.Equal("2:3d 3:front 4:left 5:back", Directions());
        for (var i = 0; i < 3; i++)
        {
            _lab.Layout.Undo(Person);
            _lab.Frame(6);
        }

        Assert.Equal("1:top 2:3d 3:front 4:left", Directions());
        Assert.Equal(4, State.Panes.Count);
    }

    [Xunit.Fact]
    public void SpaceFillsTheViewsWithWhatIsUnderTheMouse_AndBringsThemBack()
    {
        var panes = State.Panes.ToDictionary();
        var change = _lab.Layout.LastChange;
        _lab.Move(Middle("3"));
        _lab.Press(Key.Space, ImGuiKey.Space);
        _lab.Frame(6);
        var (view, large) = Assert.Single(State.Panes);
        Assert.Equal("3", view);
        Assert.True(large.Size.X > panes["3"].Size.X * 1.8f && large.Size.Y > panes["3"].Size.Y * 1.8f);
        Assert.Equal(4, State.Views.Count);
        _lab.Press(Key.Space, ImGuiKey.Space);
        _lab.Frame(6);
        Assert.Equal(panes, State.Panes);
        Assert.Same(change, _lab.Layout.LastChange);

        // A panel that is no view does the same.
        _lab.Move(new Vector2(60, 400));
        _lab.Press(Key.Space, ImGuiKey.Space);
        _lab.Frame(6);
        Assert.Equal("map.objects", _lab.Layout.Alone);
        Assert.Empty(State.Panes);
        _lab.Press(Key.Space, ImGuiKey.Space);
        _lab.Frame(6);
        Assert.Equal(panes, State.Panes);
    }

    [Xunit.Fact]
    public void TheLastPlaceStays_AndTheFourViewsComeBack()
    {
        foreach (var panel in _lab.Panels.Panels.Where(panel => !panel.IsOverlay).Select(panel => panel.Id).Where(id => id != MapViews.Panel).Concat(["map.view", "map.view#3", "map.view#4", "chat"]))
        {
            _lab.Layout.Close(panel, Person);
        }

        _lab.Frame(6);
        Assert.Equal("2:3d", Directions());
        Assert.Contains("At least one", Assert.Throws<PanelException>(() => _lab.Layout.Close("map.view#2", Person)).Message);
        _lab.Layout.ResetViews(Person);
        _lab.Frame(6);
        Assert.Equal("1:top 2:3d 3:front 4:left", Directions());
        Assert.Equal(4, State.Panes.Count);
    }

    [Xunit.Fact]
    public void DirectionsAndCamerasAreThereAgainTomorrow()
    {
        _lab.Documents.Save(_lab.Map.Document, "levels/a.level");
        _lab.Layout.Split("map.view#3", PanelSide.Below, "map.view:front", Person);
        _lab.Layout.Show("map.view", "map.view:bottom", Person);
        _lab.Frame(6);
        var camera = new LevelCamera(new V3(7, 1, 2), new V3(7, 1, 2), 0.005f) { View = LevelView.Front };
        Session.Cameras["5"] = camera;
        var other = Session.Cameras["3"];
        _lab.Frame(2);
        var writes = _states.Writes;
        Patient.Until(() => _states.Writes > writes, () => _lab.Frame()); // Cameras are written when they have rested for a second.

        Restart();
        Assert.Equal("1:bottom 2:3d 3:front 4:left 5:front", Directions());
        Assert.NotEqual(camera, Session.Cameras["5"]); // This is a new level, and that camera was for another one.
        _lab.Workspace.Current = _lab.Documents.Open("levels/a.level");
        _lab.Frame(2);
        Assert.Equal(camera, Session.Cameras["5"]);
        Assert.Equal(other, Session.Cameras["3"]);
    }

    [Xunit.Fact]
    public void AWorkspaceKeepsItsOwnViewsAndCameras()
    {
        _lab.Layout.Split("map.view", PanelSide.Right, "map.view:right", Person);
        _lab.Frame(6);
        Session.Cameras["5"] = new LevelCamera(new V3(3, 3, 3), new V3(3, 3, 3), 0.01f) { View = LevelView.Right };
        _lab.Frame(2);
        _lab.Layout.Save("Five", Person);
        _lab.Frame(6);
        Session.Cameras["5"] = Session.Cameras["5"] with { Zoom = 0.1f };
        _lab.Layout.Switch("map", Person);
        _lab.Layout.Reset(Person);
        _lab.Frame(6);
        Assert.Equal("1:top 2:3d 3:front 4:left", Directions());
        _lab.Layout.Switch("Five", Person);
        _lab.Frame(6);
        Assert.Equal("1:top 2:3d 3:front 4:left 5:right", Directions());
        Assert.Equal(5, State.Panes.Count);
        _lab.Layout.Switch("modelling", Person);
        _lab.Frame(6);
        Assert.Equal("2:3d", Directions());
        _lab.Layout.Open("map.view:top", Person); // Behind it, where that workspace has it.
        _lab.Frame(6);
        Assert.Equal("1:top 2:3d", Directions());
        Assert.Equal("1", Assert.Single(State.Panes).Key);
    }

    [Xunit.Fact]
    public void ALayoutFromBeforeOpensAsItWas()
    {
        const string old = """
            {"format":1,"current":"mine","working":{},"saved":{"mine":{"main":{"kind":"split","direction":"Across","share":0.5,
              "first":{"kind":"tabs","panels":["map.side","map.top"],"front":"map.top"},
              "second":{"kind":"split","direction":"Down","share":0.7,"first":{"kind":"tabs","panels":["map.3d"]},"second":{"kind":"tabs","panels":["map.details"]}}},
              "floating":[],"closed":{"map.front":{"side":"Below","beside":["map.3d"],"share":0.5}},"instead":{}}}}
            """;
        _lab.Dispose();
        _states.Set("editor.panels", "layout", JsonDocument.Parse(old).RootElement);
        _lab = new WindowLab(states: _states, folder: _folder, workspace: null);
        Assert.Equal("mine", _lab.Layout.Workspace.Id);
        Assert.Equal("1:top 2:3d 4:left", Directions());
        Assert.Equal(["1", "2"], State.Panes.Keys.Order());
        _lab.Layout.Open("map.front", Person);
        _lab.Frame(6);
        Assert.Equal("1:top 2:3d 3:front 4:left", Directions());
        Assert.True(State.Panes["3"].Position.Y > State.Panes["2"].Position.Y);
    }

    [Xunit.Fact]
    public void WhileSomethingIsMade_NoPlaceChanges_AndAllViewsShowIt()
    {
        _lab.Press(Key.B, ImGuiKey.B);
        _lab.Move(_lab.On("1", new V3(0, 0, 0)));
        _lab.Down();
        for (var i = 1; i <= 5; i++)
        {
            _lab.Move(_lab.On("1", new V3(i * 0.5f, 0, i * 0.5f)));
        }

        Assert.NotNull(State.PendingBlock);
        _lab.Layout.Show("map.view#3", "map.objects", Person);
        _lab.Frame(6);
        Assert.NotNull(State.PendingBlock);
        _lab.Up();
        _lab.Frame(6);
        Assert.Single(_lab.Map.Document.Objects());
        Assert.False(State.Views.ContainsKey("3"));
        Assert.Equal(3, State.Panes.Count);

        // A selection that follows the mouse, while a command changes its view.
        _lab.Move(_lab.On("1", new V3(1, 0, 1)));
        _lab.Press(Key.G, ImGuiKey.G);
        Assert.True(_lab.Map.Transform.IsRunning);
        _lab.Layout.Show("map.view", "map.view:back", Person);
        _lab.Frame(6);
        _lab.Press(Key.Escape, ImGuiKey.Escape);
        _lab.Frame(6);
        Assert.False(_lab.Map.Transform.IsRunning);
        Assert.Null(Session.History.Transaction);
        Assert.Equal(LevelView.Back, _lab.Map.ViewOf("1")!.Direction);
    }

    [Xunit.Fact]
    public void AgentsNameAViewByItsNumberOrItsDirection()
    {
        var made = Do("panel-split", new { place = "2", side = "right", panel = "3d" });
        Assert.Equal("1:top 2:3d 3:front 4:left 5:3d", Directions());
        Assert.NotEqual(JsonValueKind.Undefined, made.ValueKind);
        _lab.Move(Middle("5"));
        _lab.Move(Middle("1"));
        Do("map-camera", new { view = "3d", position = new[] { 1, 2, 3 }, target = new[] { 0, 0, 0 } });
        Assert.Equal(new V3(1, 2, 3), Session.Cameras["5"].Position);
        Do("map-camera", new { view = "2", position = new[] { 4, 5, 6 }, target = new[] { 0, 0, 0 } });
        Assert.Equal(new V3(4, 5, 6), Session.Cameras["2"].Position);
        Do("map-camera", new { view = "side", target = new[] { 0, 0, 9 }, width = 10 });
        Assert.Equal(new V3(0, 0, 9), Session.Cameras["4"].Target);
        Assert.Contains("1 (top)", Fail("map-camera", new { view = "back" }));
        Assert.Contains("There is no view", Fail("map-camera", new { view = "7" }));

        Do("panel-show", new { place = "5", panel = "right" });
        Assert.Equal(LevelView.Right, State.Views["5"].Direction);
        Do("map-layout", new { views = "right" });
        Assert.Equal("5", Assert.Single(State.Panes).Key);
        var map = Do("map", new { });
        Assert.Equal(5, map.GetProperty("views").GetArrayLength());
        Assert.Contains("5 right", _lab.Ask("map", new { }).Message);
        Do("map-layout", new { views = "four" });
        Assert.Equal(5, State.Panes.Count);
        Do("panel-close", new { panel = "5" });
        Assert.Equal(4, State.Panes.Count);
        Assert.Contains("claude", _lab.Layout.LastChange!.Text);
        Do("layout-undo", new { });
        Assert.Equal("1:top 2:3d 3:front 4:left 5:right", Directions());
        Do("layout-reset", new { only = "views" });
        Assert.Equal("1:top 2:3d 3:front 4:left", Directions());
    }

    [Xunit.Fact]
    public void AnotherEditorWindowGoesOnWithTheSameViews()
    {
        _lab.Layout.Split("map.view#2", PanelSide.Right, "map.view:3d", Person);
        _lab.Frame(6);
        Session.Cameras["5"] = Session.Cameras["5"] with { Position = new V3(20, 20, 20) };
        _lab.Frame(2);
        var cameras = Session.Cameras.ToDictionary();
        var panes = State.Panes.ToDictionary();
        _lab.Reopen();
        Assert.Equal("1:top 2:3d 3:front 4:left 5:3d", Directions());
        Assert.Equal(panes, State.Panes);
        Assert.Equal(cameras, Session.Cameras);
    }

    internal sealed class Kept : IStateStore
    {
        private readonly Dictionary<(string, string), string> _all = [];

        public int Writes { get; private set; }

        public bool TryGet<T>(string scope, string key, out T value)
        {
            value = _all.TryGetValue((scope, key), out var text) ? JsonSerializer.Deserialize<T>(text)! : default!;
            return text != null;
        }

        public T Get<T>(string scope, string key, T fallback)
        {
            return TryGet<T>(scope, key, out var value) ? value : fallback;
        }

        public void Set<T>(string scope, string key, T value)
        {
            _all[(scope, key)] = JsonSerializer.Serialize(value);
            Writes++;
        }

        public bool Remove(string scope, string key)
        {
            return _all.Remove((scope, key));
        }

        public IReadOnlyList<string> Keys(string scope)
        {
            return [.. _all.Keys.Where(key => key.Item1 == scope).Select(key => key.Item2)];
        }

        public DateTimeOffset? UpdatedAt(string scope, string key)
        {
            return null;
        }
    }
}
