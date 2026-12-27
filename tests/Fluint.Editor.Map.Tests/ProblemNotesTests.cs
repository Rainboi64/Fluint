//
// ProblemNotesTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Threading;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>A note stands at the object that something is wrong with, its button repairs it, and it is never in the way.</summary>
public sealed class ProblemNotesTests : IDisposable
{
    private const string View = "2"; // The 3D view.

    private readonly MapDriver _map;
    private readonly Clock _clock = new();
    private readonly Now _background = new();

    public ProblemNotesTests()
    {
        var host = new Levels.Tests.TestHost(workspace: new LevelWorkspace(Directory.CreateTempSubdirectory("fluint-map-").FullName));
        _map = new MapDriver(host);
        IReadOnlyList<IMapOverlay> overlays = [new ProblemNotes(host.Packet.GetSingleton<ILevelChecker>(), _background, clock: _clock)];
        _map.Map.Overlays = () => overlays;
        _map.Session.Grid = new LevelGrid(0.25f, false);
        _map.Box("table", new(-1, 0, -1), new(1, 1, 1));
        _map.Session.Selection = LevelSelection.Empty;
        Wait();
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
        _map.Frame(40); // The hand is still for long enough.
    }

    private OthersTests.Paper Paper(string view = View)
    {
        var paper = new OthersTests.Paper(_map.Map.ViewOf(view)!);
        _map.Map.Draw(paper);
        return paper;
    }

    private string Words => string.Join(' ', Paper().Texts);

    private bool IsThere => Paper().Texts.Contains("On purpose");

    private void Press(string button)
    {
        _map.Input.MouseLocation = _map.Map.State.Panes[View].Position + Paper().PlaceOf(button) + new Vector2(4, 6);
        _map.Frame();
        _map.Input.Press(MouseButton.Left);
        _map.Frame();
        _map.Input.Release(MouseButton.Left);
        _map.Frame(2);
    }

    private void Open(string name) => _map.Do($$"""{"op": "delete_faces", "object": "{{name}}", "faces": ["up"]}""");

    [Fact]
    public void TheButtonRepairsIt_AsOneStep()
    {
        Assert.False(IsThere);
        Open("table");
        _map.Frame(4);
        Assert.False(IsThere); // Not at once: somebody may still be building.
        Wait();
        Assert.Contains("\"table\" is open: a side is missing.", Words);
        Assert.DoesNotContain("problem", Words); // With a single one there is nothing to count.
        Assert.DoesNotContain("On purpose", Paper("1").Texts); // Only in one view.
        var steps = _map.Session.History.Undo.Count;
        Press("Close it");
        Assert.True(_map.Document.TryGetSolid(_map.Document.FindByName("table").Single(), out var solid) && solid.Topology.IsClosed);
        Assert.Equal(steps + 1, _map.Session.History.Undo.Count);
        Assert.Equal("Close it", _map.Session.History.Undo.Last().Label);
        Wait();
        Assert.False(IsThere);
        _map.Host.Editor.Undo(_map.Session);
        Wait();
        Assert.True(IsThere);
    }

    [Fact]
    public void OverlapsAreOnlyCounted_AndOnPurposeTheyAreQuiet()
    {
        _map.Box("beam", new(0.5f, 0.2f, 0), new(3, 0.6f, 0.4f));
        Wait();
        Assert.Equal("1 overlap", Words); // Often it is meant, so no note comes by itself.
        Press("1 overlap");
        Wait();
        Assert.Contains("\"table\" and \"beam\" overlap.", Words);
        Assert.DoesNotContain("Remove", Words);
        Press("On purpose");
        Wait();
        Assert.Equal("", Words);
        _map.Do("""{"op": "translate", "objects": ["beam"], "by": [0, 0.1, 0]}""");
        Wait();
        Assert.Equal("", Words);
        _map.Host.Editor.Undo(_map.Session);
        _map.Host.Editor.Undo(_map.Session);
        Wait();
        Assert.Equal("1 overlap", Words);
        // A real problem is not hidden by them.
        Open("table");
        _map.Box("post", new(2.5f, 0, 0), new(3.5f, 1, 1));
        Wait();
        Assert.Contains("\"table\" is open", Words);
        Press(Paper().Texts.First(text => text.StartsWith("1 of", StringComparison.Ordinal)));
        Wait();
        Assert.Contains("\"beam\" and \"post\" overlap.", Words);
    }

    [Fact]
    public void WhileSomebodyDragsOrDrawsNothingAppears()
    {
        _map.Hold(_map.On(LevelView.Top, new(-4.5f, 0, -3.5f)), _map.On(LevelView.Top, new(-4, 0, -3.3f)));
        Open("table");
        Wait();
        Assert.False(IsThere);
        _map.Input.Release(MouseButton.Left);
        _map.Frame(40);
        Assert.True(IsThere);
        _map.Map.State.Tool = BlockTool.ToolId;
        _map.Frame(4);
        Assert.False(IsThere);
        _map.Map.State.Tool = SelectTool.ToolId;
        _map.Frame(40);
        Assert.True(IsThere);
        // While something follows the mouse the note is away, and nobody looks.
        _map.Session.Selection = LevelSelection.Of(_map.Document.IdOf(_map.Document.FindByName("table").Single()));
        var started = _background.Started;
        _map.Press(Key.G);
        _map.MoveTo(LevelView.Top, new(1, 0, 1));
        Wait();
        Assert.False(IsThere);
        Assert.Equal(started, _background.Started);
    }

    [Fact]
    public void ANoteWaitsUntilTheHandIsStill()
    {
        Open("table");
        _map.Frame();
        _clock.Go(0.5);
        for (var i = 0; i < 40; i++)
        {
            _map.Input.MouseLocation = new Vector2(500 + i * 5, 100);
            _map.Frame();
            Assert.False(IsThere);
        }

        _map.Frame(40);
        Assert.True(IsThere);
        // What is there may stay while the mouse goes to its button.
        _map.Input.MouseLocation = new Vector2(480, 80);
        _map.Frame();
        Assert.True(IsThere);
    }

    [Fact]
    public void ManyAreOneQuietLine_AndItLeadsFromOneToTheNext()
    {
        _map.Do("""[{"op": "create_box", "name": "shelf", "min": [40, 0, 40], "max": [41, 1, 41]}, {"op": "create_box", "name": "case", "min": [60, 0, 40], "max": [61, 1, 41]}]""");
        Wait();
        _map.Do("""[{"op": "delete_faces", "object": "table", "faces": ["up"]}, {"op": "delete_faces", "object": "shelf", "faces": ["up"]}, {"op": "delete_faces", "object": "case", "faces": ["up"]}]""");
        Wait();
        Assert.False(IsThere); // Much at once is nothing to stand in the way with.
        var camera = _map.Session.Cameras[View];
        Press("3 problems");
        Wait();
        Assert.Contains("1 of 3", Words);
        Assert.Contains("\"table\"", Words);
        Assert.Equal(camera, _map.Session.Cameras[View]); // It can be seen from here.
        Press("1 of 3");
        Wait();
        Assert.Contains("\"shelf\"", Words);
        Assert.NotEqual(camera, _map.Session.Cameras[View]);
        Press("2 of 3");
        Wait();
        Assert.Contains("\"case\"", Words);
        Press("3 of 3");
        Wait();
        Assert.Contains("1 of 3", Words);
        Press("Close it");
        Wait();
        Assert.Contains("2 problems", Words);
    }

    [Fact]
    public void ANewProblemHasItsNote_AlsoWhenThereAreOldOnes()
    {
        _map.Box("shelf", new(3, 0, 0), new(4, 1, 1));
        _map.Box("case", new(-4, 0, 0), new(-3, 1, 1));
        _map.Do("""[{"op": "delete_faces", "object": "table", "faces": ["up"]}, {"op": "delete_faces", "object": "shelf", "faces": ["up"]}]""");
        Wait();
        Assert.Contains("2 problems", Words);
        Open("case");
        Wait();
        Assert.Contains("\"case\" is open", Words);
        // Something else changes, and the note stays.
        _map.Do("""{"op": "translate", "objects": ["shelf"], "by": [0.5, 0, 0]}""");
        Assert.True(IsThere);
        Wait();
        Assert.Contains("\"case\" is open", Words);
        // Its own object changes: what it says may be wrong, so it is gone at once.
        _map.Do("""{"op": "delete", "objects": ["case"]}""");
        _map.Frame();
        Assert.False(IsThere);
        Wait();
        Assert.Contains("2 problems", Words);
    }

    [Fact]
    public void AClickOnTheNoteDoesNotGoThroughIt()
    {
        Open("table");
        Wait();
        _map.Session.Selection = LevelSelection.Of(_map.Document.IdOf(_map.Document.FindByName("table").Single()));
        _map.Frame();
        Press(Paper().Texts.First(text => text.StartsWith("\"table\"", StringComparison.Ordinal)));
        Assert.Equal(["table"], _map.Selected());
        Assert.True(IsThere);
    }

    [Fact]
    public void SwitchedOffNobodyLooks_AndNothingIsShown()
    {
        Open("table");
        Wait();
        Assert.True(IsThere);
        _map.Map.Actions.ToggleProblems();
        _map.Frame();
        Assert.False(IsThere);
        var started = _background.Started;
        _map.Box("other", new(2, 0, 2), new(2.5f, 1, 2.5f));
        Wait();
        Assert.Equal(started, _background.Started);
        _map.Map.Actions.ToggleProblems();
        Wait();
        Assert.True(IsThere);
    }

    [Fact]
    public void WhenNothingChangesNobodyLooks()
    {
        Open("table");
        Wait();
        var started = _background.Started;
        _map.Frame(100);
        _clock.Go(100);
        _map.Frame(100);
        Assert.Equal(started, _background.Started);
    }
}
