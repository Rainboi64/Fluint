//
// VisitTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Tools;
using Fluint.Editor.Map.Walking;
using Fluint.Implementation.Geometry.Tests.Support;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Machines.Editor;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>Somebody who only looks at a level and plays with it: what their hands do, and that they never change it.</summary>
public sealed class VisitTests : IDisposable
{
    private const string View = "2";

    private readonly ScriptedInput _hands = new();
    private readonly VisitInput _heard;
    private readonly MapDriver _map;
    private readonly ILevelRunner _runner;

    // A ball that lies on a slab.
    public VisitTests()
    {
        var host = new Levels.Tests.TestHost(workspace: new LevelWorkspace(Directory.CreateTempSubdirectory("fluint-map-").FullName));
        _runner = host.Packet.GetSingleton<ILevelRunner>();
        _map = new MapDriver(host, []) { Alone = View };
        IReadOnlyList<IMapOverlay> overlays = [new MachineOverlay(_runner, host.Packet.GetSingleton<ILevelHand>())];
        _map.Map.Overlays = () => overlays;
        _map.Box("slab", new(-6, -1, -6), new(6, 0, 6));
        _map.Box("block", new(-1, 0, -1), new(1, 2, 1));
        Assert.True(host.Editor.ExecuteJson(_map.Session, """{"op":"set_loose","objects":["block"]}""").Ok);
        _map.Session.Selection = LevelSelection.Empty;
        _heard = new VisitInput(_map.Map);
        Frame();
    }

    public void Dispose()
    {
        _map.Dispose();
    }

    private LevelCamera Camera => _map.Session.Cameras[View];

    private void Frame(int count = 1)
    {
        for (var i = 0; i < count; i++)
        {
            _heard.Follow(_hands);
            _map.Map.Update(_heard, 1 / 60.0, View, true, default);
            _hands.NextFrame();
        }
    }

    private Vector2 On(Vector3 place)
    {
        Assert.True(_map.Map.ViewOf(View)!.TryToScreen(place, out var point));
        return _map.Map.State.Panes[View].Position + point;
    }

    private void Drag(Vector2 from, Vector2 by, Action? beforeLettingGo = null)
    {
        _hands.MouseLocation = from;
        Frame();
        _hands.Press(MouseButton.Left);
        Frame();
        for (var i = 1; i <= 10; i++)
        {
            _hands.MouseLocation = from + by * (i / 10f);
            Frame();
        }

        beforeLettingGo?.Invoke();
        _hands.Release(MouseButton.Left);
        Frame();
    }

    [Fact]
    public void WhileNothingRuns_ADragTurnsTheView_AlsoOnSomethingLoose()
    {
        var (before, revision) = (Camera, _map.Document.ContentRevision);
        Drag(On(new Vector3(0, 1, 0)), new Vector2(60, 0));
        Assert.NotEqual(before.Position, Camera.Position);
        Assert.Equal(revision, _map.Document.ContentRevision);
        Assert.Empty(_map.Selected());
    }

    [Fact]
    public void WhileItPlays_ADragTakesWhatIsLoose_AndTurnsTheViewElsewhere()
    {
        Assert.False(_heard.CanTake(On(new Vector3(0, 1, 0))));
        _runner.Play(_map.Document);
        Frame(3);
        Assert.True(_heard.CanTake(On(new Vector3(0, 1, 0))));
        Assert.False(_heard.CanTake(On(new Vector3(-4, 0, 1))));
        var before = Camera;
        Drag(On(new Vector3(0, 1, 0)), new Vector2(0, -60), () => Assert.NotNull(_map.Document.Motion.Hand));
        Assert.Null(_map.Document.Motion.Hand);
        Assert.Equal(before, Camera);

        Drag(On(new Vector3(-4, 0, 1)), new Vector2(60, 0), () => Assert.Null(_map.Document.Motion.Hand));
        Assert.NotEqual(before, Camera);
    }

    [Fact]
    public void TwoFingersOnAScreenMoveTheView_AndOnATouchpadTheyTurnIt()
    {
        var before = Camera;
        _hands.MouseLocation = On(new Vector3(0, 1, 0));
        Slide(true);
        MapDriver.Near(Vector3.Normalize(before.Target - before.Position), Vector3.Normalize(Camera.Target - Camera.Position));
        Assert.NotEqual(before.Position, Camera.Position);
        before = Camera;
        Slide(false);
        Assert.True(Vector3.Distance(Vector3.Normalize(before.Target - before.Position), Vector3.Normalize(Camera.Target - Camera.Position)) > 0.05f);

        void Slide(bool isOnScreen)
        {
            _heard.Follow(_hands, isOnScreen, true);
            _map.Map.Update(_heard, 1 / 60.0, View, true, new GestureSnapshot { PanDelta = new Vector2(40, 0), IsTouchpadScroll = true, HasBegun = true });
            _hands.NextFrame();
        }
    }

    [Fact]
    public void WalkingHoldsTheMouse_AlsoAfterAFingerOnTheScreen_ButNeverAFinger()
    {
        _hands.MouseLocation = On(new Vector3(0, 1, 0));
        _map.Map.State.Walks[View] = MapWalk.Flying;
        _heard.Follow(_hands, true);
        _map.Map.Update(_heard, 1 / 60.0, View, true, default);
        Assert.Null(_hands.HeldAt);
        Frame(2);
        Assert.NotNull(_hands.HeldAt);
    }

    [Fact]
    public void NoKeyChangesTheLevel()
    {
        _map.Session.Selection = LevelSelection.Of(_map.Document.IdOf(_map.Document.FindByName("block")[0]));
        var revision = _map.Document.ContentRevision;
        foreach (var key in Enum.GetValues<Key>().Where(key => key != Key.Unknown).Distinct())
        {
            foreach (var with in (Key?[])[null, Key.LeftSuper, Key.LeftControl])
            {
                Key[] keys = with is { } modifier ? [modifier, key] : [key];
                _hands.Press(keys);
                Frame();
                _hands.Release(keys);
                Frame();
                Assert.True(revision == _map.Document.ContentRevision, $"{string.Join("+", keys)} has changed the level.");
            }
        }
    }

    [Fact]
    public void OnFoot_FromHighAbove_OneStandsInFrontOfWhatOneLookedAt()
    {
        _map.Session.Cameras[View] = new LevelCamera(new Vector3(20.5f, 30, 4), new Vector3(3.5f, 0, 4), 60) { View = LevelView.Perspective };
        Frame();
        Landing.Land(_map.Map, _map.Map.ViewOf(View)!);
        // Two steps back. After three the slab ends.
        Assert.True(Vector3.Distance(Camera.Position, new Vector3(5.5f, 1.7f, 4)) < 0.1f, $"{Camera.Position}");
        Assert.Equal(Camera.Position.Y, Camera.Target.Y, 3);
        Assert.True(Camera.Target.X < Camera.Position.X);

        // From close by, one stays where one is.
        var there = Camera;
        Landing.Land(_map.Map, _map.Map.ViewOf(View)!);
        Assert.Equal(there, Camera);
    }
}
