//
// WalkTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>Walking through the 3D view: flying through everything, and on foot with floors and walls.</summary>
public class WalkTests
{
    private const string Spatial = "2";
    private const float Eyes = 1.7f;

    private static Vector3 At(MapDriver map)
    {
        return map.Session.Cameras[Spatial].Position;
    }

    private static MapWalk? How(MapDriver map)
    {
        return map.Map.State.Walks.TryGetValue(Spatial, out var walk) ? walk : null;
    }

    private static void Do(MapDriver map, string operations)
    {
        var result = map.Host.Editor.ExecuteJson(map.Session, operations);
        Assert.True(result.Ok, result.Error?.Message);
        map.Frame();
    }

    // Looks level to the east from a place, with the mouse in the 3D view, and flies.
    private static MapDriver Flying(MapDriver map, Vector3 eyes, Vector3? towards = null)
    {
        map.Session.Cameras[Spatial] = new LevelCamera(eyes, eyes + (towards ?? Vector3.UnitX), 60) { View = LevelView.Perspective };
        var pane = map.Map.State.Panes[Spatial];
        map.Input.MouseLocation = pane.Position + pane.Size / 2;
        map.Frame();
        map.Press(Key.GraveAccent);
        Assert.Equal(MapWalk.Flying, How(map));
        return map;
    }

    private static void Twice(MapDriver map, Key key)
    {
        map.Press(key);
        map.Press(key);
    }

    private static MapDriver OnFoot(MapDriver map, Vector3 feet, Vector3? towards = null)
    {
        Flying(map, feet + new Vector3(0, Eyes, 0), towards);
        Twice(map, Key.Space);
        Assert.Equal(MapWalk.OnFoot, How(map));
        map.Frame((int)(1.2 / map.Time)); // Until the eyes have come to rest.
        return map;
    }

    private static void Hold(MapDriver map, double seconds, params Key[] keys)
    {
        map.Input.Press(keys);
        map.Frame((int)Math.Round(seconds / map.Time));
        map.Input.Release(keys);
        map.Frame();
    }

    private static void Floor(MapDriver map)
    {
        map.Box("floor", new Vector3(-20, -1, -20), new Vector3(20, 0, 20));
    }

    // ---------------------------------------------------------------------------------------------------------
    // Flying
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void FlyingIsLevel_WhereverOneLooks_AndGoesThroughWallsAndFloors()
    {
        using var map = new MapDriver();
        Floor(map);
        map.Box("wall", new Vector3(2, 0, -5), new Vector3(3, 4, 5));
        Flying(map, new Vector3(0, 1, 0), new Vector3(1, -1, 0));
        Hold(map, 1, Key.W);
        Assert.InRange(At(map).X, 7.2f, 8.4f); // 8 metres per second, and a wall between.
        Assert.Equal(1, At(map).Y, 3);

        // Down through the floor: it neither stops there nor walks.
        Hold(map, 0.5, Key.LeftShift);
        Assert.True(At(map).Y < -2, $"It is at {At(map)}.");
        Assert.Equal(MapWalk.Flying, How(map));
        Hold(map, 1, Key.Space);
        Assert.True(At(map).Y > 3, $"It is at {At(map)}.");
        Assert.Null(map.Alone); // Space does not make the view larger here.
        Assert.Equal(2, map.Session.History.Undo.Count); // The floor and the wall.
    }

    [Fact]
    public void LetGo_ItHoversAfterAShortGlide()
    {
        using var map = new MapDriver();
        Flying(map, new Vector3(0, 5, 0));
        map.Input.Press(Key.W);
        map.Frame(30);
        map.Input.Release(Key.W);
        var before = At(map);
        map.Frame(60);
        var after = At(map);
        Assert.InRange(Vector3.Distance(before, after), 0.05f, 0.6f);
        map.Frame(60);
        Assert.Equal(after, At(map));
    }

    [Fact]
    public void ForwardTwiceIsFaster_AndTheWheelSetsTheSpeed()
    {
        using var map = new MapDriver();
        Flying(map, new Vector3(0, 5, 0));
        Hold(map, 1, Key.W);
        var walked = At(map).X;
        map.Frame(60);
        var from = At(map).X;
        map.Press(Key.W);
        Hold(map, 1, Key.W);
        Assert.InRange((At(map).X - from) / walked, 1.7f, 2.3f);

        var before = map.Map.State.FlySpeed;
        var at = At(map);
        map.Frame(60);
        at = At(map);
        map.Wheel(2);
        Assert.Equal(before * 1.44f, map.Map.State.FlySpeed, 2);
        Assert.Equal(at, At(map)); // It does not zoom.
    }

    [Theory]
    [InlineData(MapWalk.Flying)]
    [InlineData(MapWalk.OnFoot)]
    public void ItGoesEquallyFar_WithTenAndWith144FramesPerSecond(MapWalk how)
    {
        var ends = new List<Vector3>();
        foreach (var rate in new[] { 10, 60, 144 })
        {
            using var map = new MapDriver { Time = 1.0 / rate };
            Floor(map);
            map.Box("step", new Vector3(3, 0, -5), new Vector3(20, 0.25f, 5));
            map.Box("wall", new Vector3(-20, 0, 1), new Vector3(20, 3, 2));
            _ = how == MapWalk.OnFoot ? OnFoot(map, new Vector3(0, 0, 0), new Vector3(1, 0, 0.3f)) : Flying(map, new Vector3(0, 1.7f, 0), new Vector3(1, 0, 0.3f));
            map.Input.Press(Key.W);
            map.Frame(rate * 2);
            map.Input.Release(Key.W);
            map.Frame(rate);
            ends.Add(At(map));
        }

        Assert.True(ends[0].X > 5);
        Assert.True(Vector3.Distance(ends[0], ends[2]) < 0.15f && Vector3.Distance(ends[1], ends[2]) < 0.1f, string.Join("  ", ends));
    }

    // ---------------------------------------------------------------------------------------------------------
    // The mode
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheMouseLooksAround_WithNothingHeldDown_AndThePointerIsInTheMiddle()
    {
        using var map = new MapDriver();
        Flying(map, new Vector3(0, 5, 0));
        map.Frame();
        var pane = map.Map.State.Panes[Spatial];
        Assert.Equal(pane.Position + pane.Size / 2, map.Input.HeldAt);
        for (var i = 0; i < 10; i++)
        {
            map.Input.Move(new Vector2(36, 0)); // Also past the border of the view.
            map.Frame();
        }

        var view = map.Map.ViewOf(Spatial)!;
        MapDriver.Near(new Vector3(0, 0, 1), view.Forward); // 90 degrees to the right of east is south.
        Assert.Equal(new Vector3(0, 5, 0), At(map));
        Assert.Equal(pane.Size / 2, map.Map.Pointer);
    }

    [Fact]
    public void EscLeaves_AfterTheToolHasBeenGivenUp_AndTheCameraStays()
    {
        using var map = new MapDriver();
        map.Box("box", new Vector3(3, 4, -1), new Vector3(5, 6, 1));
        Flying(map, new Vector3(0, 5, 0));
        map.Press(Key.B);
        Assert.Equal(BlockTool.ToolId, map.Map.State.Tool);
        map.Press(Key.Escape);
        Assert.Equal(SelectTool.ToolId, map.Map.State.Tool);
        Assert.Equal(MapWalk.Flying, How(map));
        var camera = map.Session.Cameras[Spatial];
        map.Press(Key.Escape);
        Assert.Null(How(map));
        Assert.Null(map.Input.HeldAt);
        Assert.Equal(camera, map.Session.Cameras[Spatial]);

        // The keys are what they were.
        map.Press(Key.Space);
        Assert.Equal(Spatial, map.Alone);
    }

    [Fact]
    public void WhatIsInTheMiddleIsSelectedAndMoved_WhileWalking()
    {
        using var map = new MapDriver();
        map.Box("box", new Vector3(3, 4, -1), new Vector3(5, 6, 1));
        Flying(map, new Vector3(0, 5, 0));
        map.Frame(2);
        map.Input.Press(MouseButton.Left);
        map.Frame();
        map.Input.Release(MouseButton.Left);
        map.Frame(2);
        Assert.Equal(["box"], map.Selected());

        // S goes back, and does not scale. G follows the mouse, and the camera does not turn meanwhile.
        Hold(map, 0.1, Key.S);
        Assert.False(map.Map.Transform.IsRunning);
        map.Frame(60);
        var camera = map.Session.Cameras[Spatial];
        map.Press(Key.G);
        Assert.True(map.Map.Transform.IsRunning);
        for (var i = 0; i < 5; i++)
        {
            map.Input.Move(new Vector2(12, 0));
            map.Frame();
        }

        map.Input.Press(MouseButton.Left);
        map.Frame();
        map.Input.Release(MouseButton.Left);
        map.Frame(2);
        Assert.False(map.Map.Transform.IsRunning);
        Assert.Equal(camera, map.Session.Cameras[Spatial]);
        Assert.NotEqual(new Vector3(3, 4, -1), map.Bounds("box").Min);
    }

    [Fact]
    public void WithCommandTheKeysForMovingStillDoWhatTheyDo()
    {
        using var map = new MapDriver();
        map.Box("box", new Vector3(3, 4, -1), new Vector3(5, 6, 1));
        Flying(map, new Vector3(0, 5, 0));
        map.Press(Key.LeftSuper, Key.A);
        Assert.Equal(["box"], map.Selected());
        Assert.Equal(new Vector3(0, 5, 0), At(map));
    }

    [Fact]
    public void OnATouchpadTwoFingersLookAround_AndThePointerIsFree()
    {
        using var map = new MapDriver();
        Flying(map, new Vector3(0, 5, 0));
        map.Swipe(20, true);
        map.Frame();
        Assert.Null(map.Input.HeldAt);
        Assert.Equal(new Vector3(0, 5, 0), At(map));
        Assert.True(Math.Abs(map.Map.ViewOf(Spatial)!.Forward.Y) > 0.05f);
        var forward = map.Map.ViewOf(Spatial)!.Forward;
        map.Input.MouseLocation += new Vector2(50, 20);
        map.Frame(2);
        MapDriver.Near(forward, map.Map.ViewOf(Spatial)!.Forward);

        // A wheel is a mouse again.
        map.Wheel(1);
        map.Frame(2);
        Assert.NotNull(map.Input.HeldAt);
    }

    [Fact]
    public void InAnotherViewTheLettersMeanWhatTheyAlwaysDo_AndTheModeIsStillThere()
    {
        using var map = new MapDriver();
        map.Box("box", new Vector3(-1, 0, -1), new Vector3(1, 1, 1));
        map.Session.Selection = LevelSelection.Of(map.Document.IdOf(Assert.Single(map.Document.FindByName("box"))));
        Flying(map, new Vector3(0, 5, 0));
        Assert.Equal(["box"], map.Selected());
        map.Swipe(1, true);
        map.Frame();
        map.MoveTo(LevelView.Top, new Vector3(3, 0, 3));
        map.Press(Key.S);
        Assert.True(map.Map.Transform.IsRunning);
        map.Press(Key.Escape);
        Assert.Equal(MapWalk.Flying, How(map));
    }

    [Fact]
    public void WhoeverNeedsThePointerGetsIt_WhereTheCrossWas()
    {
        using var map = new MapDriver();
        Flying(map, new Vector3(0, 5, 0));
        map.Frame();
        var cross = map.Input.HeldAt;
        map.Map.IsWaiting = true;
        map.Frame();
        Assert.Null(map.Input.HeldAt);
        Assert.Equal(cross, map.Input.MouseLocation);
        map.Map.IsWaiting = false;
        map.Frame(2);
        Assert.NotNull(map.Input.HeldAt);
        map.Map.Close(); // As when the module is replaced.
        Assert.Null(map.Input.HeldAt);
        Assert.Equal(MapWalk.Flying, How(map));
    }

    [Fact]
    public void InsideOfABlockOneSeesAndPicksWhatIsOutside()
    {
        using var map = new MapDriver();
        map.Box("around", new Vector3(-1, 4, -1), new Vector3(1, 6, 1));
        map.Box("behind", new Vector3(3, 4, -1), new Vector3(5, 6, 1));
        Flying(map, new Vector3(0, 5, 0));
        map.Frame(2);
        Assert.Equal("behind", map.Document.NameOf(map.Document.Registry.TryGetEntity(map.Map.PickSurface(map.Map.Pointer).Id, out var entity) ? entity : default));
    }

    // ---------------------------------------------------------------------------------------------------------
    // On foot
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void SpaceTwiceLandsOnTheFloor_AndTwiceAgainFlies()
    {
        using var map = new MapDriver();
        Floor(map);
        Flying(map, new Vector3(0, 6, 0));
        Twice(map, Key.Space);
        Assert.Equal(MapWalk.OnFoot, How(map));
        map.Frame(120);
        Assert.Equal(Eyes, At(map).Y, 2);
        Assert.True(map.Map.Session.History.Undo.Count == 1); // Only the floor.

        Twice(map, Key.Space);
        Assert.Equal(MapWalk.Flying, How(map));
        map.Frame(60);
        var hovers = At(map);
        map.Frame(60);
        Assert.Equal(hovers, At(map));
    }

    [Fact]
    public void AWallStops_AndOneSlidesAlongIt_IntoACornerAndNoFurther()
    {
        using var map = new MapDriver();
        Floor(map);
        map.Box("east", new Vector3(3, 0, -10), new Vector3(3.25f, 3, 10));
        map.Box("south", new Vector3(-10, 0, 4), new Vector3(10, 3, 4.25f));
        OnFoot(map, Vector3.Zero);
        Hold(map, 2, Key.W);
        Assert.Equal(2.7f, At(map).X, 2);
        Assert.Equal(0, At(map).Z, 2);
        Hold(map, 0.5, Key.W, Key.D); // D is south.
        Assert.Equal(2.7f, At(map).X, 2);
        Assert.InRange(At(map).Z, 1, 2);
        Hold(map, 3, Key.W, Key.D);
        MapDriver.Near(new Vector3(2.7f, Eyes, 3.7f), At(map));
    }

    [Theory]
    [InlineData(0.75f, true)]
    [InlineData(0.5f, false)]
    public void ThroughADoorThatIsWideEnough(float width, bool fits)
    {
        using var map = new MapDriver();
        Floor(map);
        map.Box("left", new Vector3(3, 0, -10), new Vector3(3.25f, 3, 0));
        map.Box("right", new Vector3(3, 0, width), new Vector3(3.25f, 3, 10));
        map.Box("above", new Vector3(3, 2, 0), new Vector3(3.25f, 3, width));
        OnFoot(map, new Vector3(0, 0, width / 2));
        Hold(map, 2, Key.W);
        Assert.Equal(fits, At(map).X > 5);
    }

    [Fact]
    public void ALowCeilingStops()
    {
        using var map = new MapDriver();
        Floor(map);
        map.Box("roof", new Vector3(3, 1.5f, -5), new Vector3(8, 2, 5));
        OnFoot(map, Vector3.Zero);
        Hold(map, 2, Key.W);
        Assert.InRange(At(map).X, 2, 2.75f);
        Assert.Equal(Eyes, At(map).Y, 2);
    }

    [Fact]
    public void StairsGoUpAndDownByThemselves_WithoutAJerk()
    {
        using var map = new MapDriver();
        Floor(map);
        Do(map, """{"op": "create_stairs", "name": "stairs", "min": [2, 0, -1], "max": [4.8, 1.5, 1], "steps": 8, "rises": "east"}""");
        map.Box("platform", new Vector3(4.8f, 0, -1), new Vector3(9, 1.5f, 1));
        OnFoot(map, Vector3.Zero);
        map.Input.Press(Key.W);
        var last = At(map).Y;
        for (var i = 0; i < 100; i++)
        {
            map.Frame();
            Assert.InRange(At(map).Y - last, -0.001f, 0.06f);
            last = At(map).Y;
        }

        map.Input.Release(Key.W);
        map.Frame(60);
        Assert.Equal(1.5f + Eyes, At(map).Y, 2);
        Assert.InRange(At(map).X, 5, 9);
        Hold(map, 1.6, Key.S);
        map.Frame(30);
        Assert.Equal(Eyes, At(map).Y, 2);
    }

    [Theory]
    [InlineData(2f, true)] // 27 degrees
    [InlineData(6f, false)] // 56 degrees
    public void ASlopeIsWalkedUpUnlessItIsTooSteep(float height, bool isWalked)
    {
        using var map = new MapDriver();
        Floor(map);
        Do(map, LevelJson.Serialize(new { op = "create_wedge", name = "ramp", min = new Vector3(2, 0, -2), max = new Vector3(6, height, 2), rises = "east" }));
        OnFoot(map, Vector3.Zero);
        Hold(map, 1.3, Key.W);
        Assert.Equal(isWalked, At(map).Y > Eyes + 1);
        map.Frame(60);
        Assert.Equal(isWalked, At(map).Y > Eyes + 1); // And one stays there.
    }

    [Fact]
    public void OverAnEdgeOneFalls_AndLands()
    {
        using var map = new MapDriver();
        Floor(map);
        map.Box("platform", new Vector3(-3, 0, -3), new Vector3(3, 3, 3));
        OnFoot(map, new Vector3(0, 3, 0));
        Assert.Equal(3 + Eyes, At(map).Y, 2);
        Hold(map, 1.5, Key.W);
        map.Frame(90);
        Assert.Equal(Eyes, At(map).Y, 2);
        Assert.True(At(map).X > 3.29f);
    }

    [Fact]
    public void SpaceJumps_AsHighAsItIsSet_ButNotThroughTheCeiling()
    {
        using var map = new MapDriver();
        Floor(map);
        OnFoot(map, Vector3.Zero);
        Assert.Equal(1.1f, Highest(), 1);
        map.Map.State.Walker = map.Map.State.Walker with { JumpHeight = 0.5f };
        Assert.Equal(0.5f, Highest(), 1);
        map.Box("ceiling", new Vector3(-5, 2, -5), new Vector3(5, 2.25f, 5));
        Assert.Equal(0.2f, Highest(), 2);

        float Highest()
        {
            var highest = 0f;
            map.Press(Key.Space);
            for (var i = 0; i < 90; i++)
            {
                map.Frame();
                highest = Math.Max(highest, At(map).Y - Eyes);
            }

            Assert.Equal(Eyes, At(map).Y, 2);
            return highest;
        }
    }

    [Fact]
    public void InsideOfSomethingSolid_OneIsPutOnTheNearestFreeFloor()
    {
        using var map = new MapDriver();
        Floor(map);
        map.Box("block", new Vector3(0, 0, -5), new Vector3(10, 8, 5));
        Flying(map, new Vector3(0.5f, 1.7f, 0));
        Twice(map, Key.Space);
        map.Frame(60);
        Assert.Equal(MapWalk.OnFoot, How(map));
        Assert.InRange(At(map).X, -1.5f, -0.29f);
        Assert.Equal(Eyes, At(map).Y, 2);
    }

    [Fact]
    public void WithNoFreeFloorNearby_OneGoesOnFlying_AndIsTold()
    {
        using var map = new MapDriver();
        map.Box("rock", new Vector3(-30, -30, -30), new Vector3(30, 30, 30));
        Flying(map, Vector3.Zero);
        Twice(map, Key.Space);
        map.Frame(5);
        Assert.Equal(MapWalk.Flying, How(map));
        Assert.Contains("no free floor", map.Map.Message.Text);
    }

    [Fact]
    public void WithoutAnythingBelow_TheGroundAtZeroIsAFloor_AndFarUnderItThereIsNone()
    {
        using var map = new MapDriver();
        OnFoot(map, new Vector3(0, 2, 0));
        Assert.Equal(Eyes, At(map).Y, 2);
        Twice(map, Key.Space);
        Hold(map, 0.5, Key.LeftShift);
        Assert.True(At(map).Y < -1);
        Twice(map, Key.Space);
        map.Frame(60);
        Assert.Equal((MapWalk.OnFoot, Eyes), (How(map), MathF.Round(At(map).Y, 2))); // It is the nearest free floor.
        Twice(map, Key.Space);
        Hold(map, 2, Key.LeftShift);
        Twice(map, Key.Space);
        map.Frame(5);
        Assert.Equal(MapWalk.Flying, How(map));
    }

    [Fact]
    public void MarksAndHiddenThingsAreNotInTheWay_AndWhatChangesIsNoticed()
    {
        using var map = new MapDriver();
        Floor(map);
        map.Box("wall", new Vector3(3, 0, -5), new Vector3(3.25f, 3, 5));
        Do(map, """{"op": "create_entity", "name": "lamp", "class": "light", "position": [1.5, 1, 0]}""");
        OnFoot(map, Vector3.Zero);
        Hold(map, 1.5, Key.W);
        Assert.Equal(2.7f, At(map).X, 2);
        map.Map.Actions.SetHidden(map.Document.FindByName("wall").Select(map.Document.IdOf), true);
        map.Frame();
        Hold(map, 1, Key.W);
        Assert.True(At(map).X > 5, $"It is at {At(map)}.");
    }

    [Fact]
    public void CopiesOfPrefabsAreSolidToo_AlsoWhenTheyAreTurned()
    {
        using var map = new MapDriver();
        Floor(map);
        map.Box("wall", new Vector3(-0.25f, 0, -4), new Vector3(0.25f, 3, 4));
        Do(map, """{"op": "create_wedge", "name": "ramp", "min": [-0.25, 3, -4], "max": [0.25, 4, 4], "rises": "north"}""");
        Do(map, """{"op": "make_prefab", "objects": ["wall", "ramp"], "prefab": "wall", "name": "copy"}""");
        Do(map, """{"op": "rotate", "objects": ["copy"], "degrees": 45}""");
        OnFoot(map, new Vector3(-4, 0, 0));
        Hold(map, 1.3, Key.W);
        var at = At(map);
        // As far from the middle line of the wall as it is thick on this side, plus oneself.
        var away = Math.Min(Math.Abs(at.X + at.Z), Math.Abs(at.X - at.Z)) / MathF.Sqrt(2);
        Assert.Equal(0.55f, away, 1);
    }

    [Fact]
    public void AnotherModuleFindsTheFeetAgain()
    {
        using var map = new MapDriver();
        Floor(map);
        map.Box("platform", new Vector3(-3, 0, -3), new Vector3(3, 2, 3));
        OnFoot(map, new Vector3(0, 2, 0));
        var before = At(map);
        map.Map.Close();
        using var next = new MapDriver(map.Host);
        next.Session.Cameras[Spatial] = map.Session.Cameras[Spatial] with { Position = before, Target = before + Vector3.UnitX };
        next.Frame(30);
        Assert.Equal(MapWalk.OnFoot, How(next));
        MapDriver.Near(before, At(next));
    }

    [Fact]
    public void InTheWayMeansNothingMovesIt_NorIsAnythingInTheHistory()
    {
        using var map = new MapDriver();
        Floor(map);
        map.Box("box", new Vector3(2, 0, -1), new Vector3(3, 2, 1));
        var before = (map.Bounds("box"), map.Map.Session.History.Undo.Count);
        OnFoot(map, Vector3.Zero);
        Hold(map, 2, Key.W);
        Assert.Equal(before, (map.Bounds("box"), map.Map.Session.History.Undo.Count));
    }

    [Fact]
    public void WhileItPlays_ALooseThingIsInTheWayWhereItLiesNow_AndIsNotPushed()
    {
        using var map = new MapDriver();
        var runner = map.Host.Packet.GetSingleton<Fluint.Layer.Machines.ILevelRunner>();
        Floor(map);
        map.Box("crate", new Vector3(3, 6, -1), new Vector3(4, 8, 1));
        Do(map, """{"op": "set_loose", "objects": ["crate"]}""");
        OnFoot(map, Vector3.Zero);
        runner.RunTo(map.Document, 2);
        map.Map.Scene.Update(map.Document);
        map.Frame();
        var part = map.Document.Motion.PartOf(map.Document.FindByName("crate").Single())!;
        var before = part.Motion.Moved(new Fluint.Layer.Levels.Geometry.Double3(3.5, 7, 0));
        Assert.InRange(before.Y, 0.9, 1.1); // It has fallen.
        Hold(map, 2, Key.W);
        Assert.Equal(2.7f, At(map).X, 1);
        Assert.Equal(before, part.Motion.Moved(new Fluint.Layer.Levels.Geometry.Double3(3.5, 7, 0)));
        runner.Stop(map.Document);
        map.Map.Scene.Update(map.Document);
        Hold(map, 1, Key.W);
        Assert.True(At(map).X > 5, $"It is at {At(map)}."); // It is up there again.
    }

    [Theory]
    [InlineData("[0, 1, 0]")]
    [InlineData("[1, 0, 0]")]
    public void WhileItPlays_WhatOneStandsOnTakesOneAlong(string axis)
    {
        using var map = new MapDriver();
        var runner = map.Host.Packet.GetSingleton<Fluint.Layer.Machines.ILevelRunner>();
        Floor(map);
        map.Box("plate", new Vector3(-1, 0, -1), new Vector3(1, 0.25f, 1));
        Do(map, """{"op": "create_joint", "kind": "slider", "name": "lift", "part": "plate", "at": [0, 0, 0], "axis": AXIS, "speed": 1.5}""".Replace("AXIS", axis));
        OnFoot(map, new Vector3(0, 0.25f, 0));
        for (var i = 1; i <= 60; i++)
        {
            runner.RunTo(map.Document, i / 60.0);
            map.Map.Scene.Update(map.Document);
            map.Frame();
        }

        var part = map.Document.Motion.PartOf(map.Document.FindByName("plate").Single())!;
        var top = part.Motion.Moved(new Fluint.Layer.Levels.Geometry.Double3(0, 0.25, 0)).ToVector3();
        Assert.True(top.Length() > 0.5f, $"The plate is at {top}.");
        Assert.True(Vector3.Distance(top + new Vector3(0, Eyes, 0), At(map)) < 0.12f, $"The plate is at {top}, and the eyes are at {At(map)}.");
    }

    [Fact]
    public void WhatIsMovedUnderTheFeetLiftsThem()
    {
        using var map = new MapDriver();
        Floor(map);
        map.Box("lift", new Vector3(-1, 0, -1), new Vector3(1, 0.25f, 1));
        OnFoot(map, new Vector3(0, 0.25f, 0));
        for (var i = 0; i < 8; i++)
        {
            Do(map, """{"op": "translate", "objects": ["lift"], "by": [0, 0.25, 0]}""");
        }

        map.Frame(60);
        Assert.Equal(2.25f + Eyes, At(map).Y, 1);
        for (var i = 0; i < 4; i++)
        {
            Do(map, """{"op": "translate", "objects": ["lift"], "by": [0, -0.25, 0]}""");
        }

        map.Frame(60);
        Assert.Equal(1.25f + Eyes, At(map).Y, 1);
    }

    [Fact]
    public void SomebodyWhoStandsStillCostsNothing()
    {
        using var map = new MapDriver();
        Floor(map);
        OnFoot(map, Vector3.Zero);
        map.Frame(60);
        var camera = map.Session.Cameras[Spatial];
        map.Frame(60);
        Assert.Equal(camera, map.Session.Cameras[Spatial]);
    }
}
