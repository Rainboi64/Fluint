//
// ProblemNotesTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Threading;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>A note stands at the part that something is wrong with, and its button repairs it.</summary>
public sealed class ProblemNotesTests : IDisposable
{
    private const string View = "2"; // The 3D view.

    private readonly MapDriver _map;
    private readonly Clock _clock = new();
    private readonly Now _background = new();

    // Two wheels with a motor on a body that is held, and ground below.
    public ProblemNotesTests()
    {
        var host = new Levels.Tests.TestHost(workspace: new LevelWorkspace(Directory.CreateTempSubdirectory("fluint-map-").FullName));
        _map = new MapDriver(host, [new SelectTool(), new BlockTool(), new ElementTool(), .. MachineToolTests.ToolsOf(host)]);
        IReadOnlyList<IMapOverlay> overlays = [new ProblemNotes(host.Packet.GetSingleton<ILevelChecker>(), _background, clock: _clock)];
        _map.Map.Overlays = () => overlays;
        _map.Session.Grid = new LevelGrid(0.25f, false);
        _map.Box("floor", new(-3, -1, -3), new(3, 0, 3));
        _map.Do("""
                [{"op": "create_box", "name": "cart", "min": [-0.8, 0.25, -0.35], "max": [0.8, 0.45, 0.35]},
                 {"op": "create_cylinder", "name": "back", "min": [-0.8, 0, 0.4], "max": [-0.3, 0.5, 0.5], "axis": "z", "sides": 32},
                 {"op": "create_cylinder", "name": "front", "min": [0.3, 0, 0.4], "max": [0.8, 0.5, 0.5], "axis": "z", "sides": 32},
                 {"op": "create_joint", "kind": "hinge", "name": "back-axle", "part": "back", "on": "cart", "at": [-0.55, 0.25, 0.45], "axis": [0, 0, 1], "speed": 60},
                 {"op": "create_joint", "kind": "hinge", "name": "front-axle", "part": "front", "on": "cart", "at": [0.55, 0.25, 0.45], "axis": [0, 0, 1]}]
                """);
        _map.Session.Selection = LevelSelection.Empty;
    }

    public void Dispose()
    {
        _map.Dispose();
    }

    private sealed class Clock : TimeProvider
    {
        private long _now;

        public override long TimestampFrequency => 1000;

        public override long GetTimestamp() => _now;

        public void Go(double seconds) => _now += (long)(seconds * 1000);
    }

    // Does it at once, so that no test has to wait. The program has threads.
    private sealed class Now : IBackground
    {
        public int Started { get; private set; }

        public IBackgroundWork Start(string name, Func<bool> step, BackgroundKind kind = BackgroundKind.Usual)
        {
            Started++;
            while (step())
            {
            }

            return new Done();
        }

        private sealed class Done : IBackgroundWork
        {
            public bool HasEnded => true;

            public bool Wait(TimeSpan patience) => true;
        }
    }

    private void Wait()
    {
        _map.Frame();
        _clock.Go(0.5);
        _map.Frame(3);
    }

    private OthersTests.Paper Paper(string view = View)
    {
        var paper = new OthersTests.Paper(_map.Map.ViewOf(view)!);
        _map.Map.Draw(paper);
        return paper;
    }

    private void Press(string button)
    {
        _map.Input.MouseLocation = _map.Map.State.Panes[View].Position + Paper().PlaceOf(button) + new Vector2(4, 6);
        _map.Frame();
        _map.Input.Press(MouseButton.Left);
        _map.Frame();
        _map.Input.Release(MouseButton.Left);
        _map.Frame();
    }

    private bool IsThere => Paper().Texts.Contains("Leave it");

    [Fact]
    public void TheButtonRepairsIt_AsOneStep()
    {
        Assert.False(IsThere); // Not at once: somebody may still be building.
        Wait();
        var words = string.Join(' ', Paper().Texts);
        Assert.Contains("The wheels turn, but \"cart\" cannot drive.", words);
        Assert.Contains("It is held where you drew it.", words);
        Assert.DoesNotContain("Leave it", Paper("1").Texts); // Only in one view.
        var steps = _map.Session.History.Undo.Count;
        Press("Set it free");
        Assert.True(_map.Document.Registry.Has<Loose>(_map.Document.FindByName("cart").Single()));
        Assert.Equal(steps + 1, _map.Session.History.Undo.Count);
        Assert.Equal("Set it free", _map.Session.History.Undo.Last().Label);
        Wait();
        Assert.False(IsThere);
        _map.Host.Editor.Undo(_map.Session);
        Wait();
        Assert.True(IsThere);
    }

    [Fact]
    public void LeftAloneItIsQuiet_UntilTheProblemComesBack()
    {
        Wait();
        Press("Leave it");
        Assert.False(IsThere);
        _map.Box("other", new(2, 0, 2), new(2.5f, 1, 2.5f));
        Wait();
        Assert.False(IsThere);
        _map.Do("""{"op": "set_loose", "objects": ["cart"]}""");
        Wait();
        _map.Do("""{"op": "set_loose", "objects": ["cart"], "loose": false}""");
        Wait();
        Assert.True(IsThere);
    }

    [Fact]
    public void AClickOnTheNoteDoesNotGoThroughIt()
    {
        Wait();
        _map.Session.Selection = LevelSelection.Of(_map.Document.IdOf(_map.Document.FindByName("floor").Single()));
        Press("It is held where you drew it.");
        Assert.Equal(["floor"], _map.Selected());
        Assert.True(IsThere);
    }

    [Fact]
    public void WhileSomebodyDragsOrDrawsNothingAppears()
    {
        _map.Hold(_map.On(LevelView.Top, new(-4.5f, 0, -3.5f)), _map.On(LevelView.Top, new(-4, 0, -3.3f)));
        Wait();
        Assert.False(IsThere);
        _map.Input.Release(MouseButton.Left);
        _map.Frame(4);
        Assert.True(IsThere);
        _map.Map.State.Tool = BlockTool.ToolId;
        _map.Frame(4);
        Assert.False(IsThere);
        _map.Map.State.Tool = SelectTool.ToolId;
        _map.Frame(4);
        Assert.True(IsThere);
        // While something follows the mouse the note is away, and it does not look again and again.
        _map.Session.Selection = LevelSelection.Of(_map.Document.IdOf(_map.Document.FindByName("floor").Single()));
        var started = _background.Started;
        _map.Press(Key.G);
        _map.MoveTo(LevelView.Top, new(1, 0, 1));
        Wait();
        Assert.False(IsThere);
        Assert.Equal(started, _background.Started);
    }

    [Fact]
    public void OneNoteAtATime_AndTheOthersAreCounted()
    {
        _map.Do("""[{"op": "create_box", "name": "leaf", "min": [2, 1, 2], "max": [2.2, 1.2, 2.2]}, {"op": "set_loose", "objects": ["leaf"]}, {"op": "delete_faces", "object": "leaf", "faces": ["up"]}]""");
        Wait();
        Assert.Single(Paper().Texts, "Leave it");
        var first = string.Join(' ', Paper().Texts);
        Assert.Contains("1 of 2", first);
        Press("1 of 2");
        _map.Frame(4);
        Assert.Contains("2 of 2", Paper().Texts);
        Assert.NotEqual(first.Replace("1 of 2", ""), string.Join(' ', Paper().Texts).Replace("2 of 2", ""));
        Press("2 of 2");
        _map.Frame(4);
        Assert.Contains("1 of 2", Paper().Texts);
    }

    [Fact]
    public void InALevelWithoutMachinesNobodyLooks()
    {
        _map.Do("""{"op": "delete", "objects": ["back-axle", "front-axle"]}""");
        Wait();
        var started = _background.Started;
        _map.Box("other", new(2, 0, 2), new(2.5f, 1, 2.5f));
        Wait();
        Assert.Equal(started, _background.Started);
        Assert.False(IsThere);
    }
}
