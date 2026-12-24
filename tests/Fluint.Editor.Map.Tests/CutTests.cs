//
// CutTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using System.Reflection;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Levels.Tests;
using Xunit;
using static Fluint.Editor.Map.Tests.MapDriver;

namespace Fluint.Editor.Map.Tests;

/// <summary>What is drawn on a block goes out of it or into it, in every view. Below the ground it goes too.</summary>
public class CutTests
{
    private const LevelView Space = LevelView.Perspective;

    private static Vector3 V(float x, float y, float z)
    {
        return new Vector3(x, y, z);
    }

    /// <summary>The block tool, a grid of half a metre, and a block "a" of 4 × 2 × 4 metres that stands on the origin.</summary>
    private static MapDriver OnBlock(string shape = "create_box")
    {
        var map = new MapDriver();
        map.Session.Grid = new LevelGrid(0.5f, true);
        map.Box("a", V(-2, 0, -2), V(2, 2, 2));
        map.Map.State.Shape = shape;
        map.Press(Key.B);
        return map;
    }

    // A square of one metre on the side of the block that a view looks at, and which way is out of it.
    private static (Vector3[] Corners, Vector3 Out) On(LevelView view)
    {
        return view switch
        {
            LevelView.Bottom => ([V(0, 0, 0), V(1, 0, 0), V(1, 0, 1), V(0, 0, 1)], -Vector3.UnitY),
            LevelView.Back => ([V(0, 0.5f, -2), V(1, 0.5f, -2), V(1, 1.5f, -2), V(0, 1.5f, -2)], -Vector3.UnitZ),
            LevelView.Front => ([V(0, 0.5f, 2), V(1, 0.5f, 2), V(1, 1.5f, 2), V(0, 1.5f, 2)], Vector3.UnitZ),
            LevelView.Left => (Side(-1), -Vector3.UnitX),
            LevelView.Right => (Side(1), Vector3.UnitX),
            _ => ([V(0, 2, 0), V(1, 2, 0), V(1, 2, 1), V(0, 2, 1)], Vector3.UnitY)
        };

        static Vector3[] Side(float out_)
        {
            return [V(2 * out_, 0.5f, 0), V(2 * out_, 0.5f, 1), V(2 * out_, 1.5f, 1), V(2 * out_, 1.5f, 0)];
        }
    }

    private static void DrawIt(MapDriver map, LevelView view, bool lines, params Vector3[] corners)
    {
        if (!lines)
        {
            map.Drag(view, corners[0], corners[2]);
            return;
        }

        foreach (var corner in corners.Append(corners[0]))
        {
            map.Click(view, corner);
        }
    }

    private static void Type(MapDriver map, string number)
    {
        foreach (var sign in number)
        {
            map.Press(sign switch { '-' => Key.Minus, '.' => Key.Period, _ => Key.D0 + (sign - '0') });
        }
    }

    private static void Done(MapDriver map)
    {
        map.Press(Key.Enter);
        map.Frame();
        Assert.False(map.Map.Transform.IsRunning);
        Assert.Null(map.Session.History.Transaction);
        Assert.Empty(map.Host.Packet.GetSingleton<ILevelChecker>().Check(map.Document).Findings);
    }

    private static double Volume(MapDriver map, string name = "a")
    {
        Assert.True(map.Document.TryGetSolid(Assert.Single(map.Document.FindByName(name)), out var solid));
        return Math.Abs(solid.SignedVolume());
    }

    private static string[] Names(MapDriver map)
    {
        return [.. map.Document.Objects().Select(map.Document.NameOf)];
    }

    private static string[] Labels(MapDriver map, LevelView view)
    {
        var painter = DispatchProxy.Create<IMapPainter, Painter>();
        ((Painter)(object)painter).Shown = map.Map.ViewOf(map.Of(view))!;
        map.Map.Draw(painter);
        return [.. ((Painter)(object)painter).Texts];
    }

    public static TheoryData<LevelView, bool, string> EveryWay()
    {
        var all = new TheoryData<LevelView, bool, string>();
        foreach (var view in Enum.GetValues<LevelView>())
        {
            foreach (var how in new[] { "scroll", "digits", "touchpad" })
            {
                all.Add(view, false, how);
                all.Add(view, true, how);
            }
        }

        return all;
    }

    [Theory]
    [MemberData(nameof(EveryWay))]
    public void InEveryViewAShapeGoesIntoTheBlock_AndOut_AndRightThrough(LevelView view, bool lines, string how)
    {
        using var map = OnBlock();
        var before = Level.State(map.Document);
        var (corners, away) = On(view);
        DrawIt(map, view, lines, corners);
        Assert.True(map.Map.Transform.IsRunning, map.Map.Message.Text);
        switch (how)
        {
            case "scroll":
                map.Wheel(view == Space ? -2 : -1); // A flat view begins with one step.
                break;
            case "touchpad":
                map.Swipe(view == Space ? -44 : -22, true);
                break;
            default:
                Type(map, "-1");
                break;
        }

        Assert.Contains("1 m deep", Labels(map, view));
        Assert.Equal(31, Volume(map), 3);
        Done(map);
        Assert.Equal(["a"], Names(map));
        Assert.Equal(["a"], map.Selected());
        Assert.Equal(2, map.Session.History.Undo.Count);
        map.Press(Key.LeftSuper, Key.Z);
        Assert.Equal(before, Level.State(map.Document));

        DrawIt(map, view, lines, corners);
        if (how == "digits")
        {
            Type(map, "-9");
        }
        else
        {
            map.Wheel(-20);
        }

        Assert.Contains("right through", Labels(map, view));
        Done(map);
        Assert.Equal(view is LevelView.Top or LevelView.Bottom or Space ? 30 : 28, Volume(map), 2);
        Assert.Equal(["a"], Names(map));
        map.Press(Key.LeftSuper, Key.Z);

        DrawIt(map, view, lines, corners);
        Type(map, "1");
        Done(map);
        Assert.Equal(32, Volume(map), 3);
        var made = Assert.Single(map.Selected());
        Near(LevelBounds.Around([.. corners, .. corners.Select(corner => corner + away)])!.Value, map.Bounds(made));
        map.Press(Key.LeftSuper, Key.Z);

        DrawIt(map, view, lines, corners);
        map.Press(Key.Escape);
        map.Frame();
        Assert.Equal(before, Level.State(map.Document));
        Assert.Null(map.Session.History.Transaction);
    }

    [Fact]
    public void In3DTheMouseCuts()
    {
        using var map = OnBlock();
        DrawIt(map, Space, false, On(Space).Corners);
        map.Input.MouseLocation += new Vector2(0, 40);
        map.Frame();
        Assert.True(Volume(map) < 32);
        Assert.Contains("cut into the block", map.Map.Hint);
        Done(map);
        Assert.Equal(["a"], Names(map));
    }

    [Theory]
    [InlineData(LevelView.Top)]
    [InlineData(LevelView.Front)]
    [InlineData(LevelView.Left)]
    public void AFlatViewBeginsWithAnInset_AndTheMouseDoesNotChangeIt(LevelView view)
    {
        using var map = OnBlock();
        var camera = map.Session.Cameras[view.Id()];
        DrawIt(map, view, false, On(view).Corners);
        Assert.Equal(31.5, Volume(map), 3);
        map.Input.MouseLocation += new Vector2(3, 35);
        map.Frame();
        Assert.Equal(31.5, Volume(map), 3);
        map.Wheel(1); // As it was.
        Assert.Equal(32, Volume(map), 3);
        map.Wheel(1); // And out.
        Assert.Contains("0.5 m", Labels(map, view));
        Assert.Equal(["a", "box-1"], Names(map).Order());
        Assert.Equal(camera, map.Session.Cameras[view.Id()]);
        Done(map);

        // The next one begins like the last one.
        map.Press(Key.LeftSuper, Key.Z);
        DrawIt(map, view, false, On(view).Corners);
        Assert.Equal(["a", "box-1"], Names(map).Order());
        Type(map, "-1.5");
        Done(map);
        Assert.Equal(30.5, Volume(map), 3);
    }

    [Fact]
    public void AThinBlockIsNotCutThroughUnasked()
    {
        using var map = OnBlock();
        map.Box("floor", V(-4, 0, 2), V(4, 0.5f, 4));
        DrawIt(map, LevelView.Top, false, V(-3, 0, 2), V(-2, 0, 2), V(-2, 0, 3));
        Assert.Contains("0.25 m deep", Labels(map, LevelView.Top));
        map.Wheel(-5);
        Assert.Contains("right through", Labels(map, LevelView.Top));
        Done(map);
        Assert.Equal(8 - 0.5, Volume(map, "floor"), 3);
        DrawIt(map, LevelView.Top, false, V(2, 0, 2), V(3, 0, 2), V(3, 0, 3));
        Assert.Contains("right through", Labels(map, LevelView.Top)); // Asked for the last time.
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AShapeThatReachesOverTheEdgeCutsWhatThereIs(bool lines)
    {
        using var map = OnBlock();
        DrawIt(map, LevelView.Top, lines, V(1, 2, 0), V(3, 2, 0), V(3, 2, 1), V(1, 2, 1));
        Type(map, "-1");
        Done(map);
        Assert.Equal(31, Volume(map), 3);
        Assert.Equal(["a"], Names(map));
    }

    [Fact]
    public void AShapeThatOnlyTouchesTheBlockIsBesideIt()
    {
        using var map = OnBlock();
        map.Map.State.LastBlock = new LevelBounds(V(0, 0, 0), V(1, 1, 1));
        // The first corner is that of the block, so the mouse may well be on it.
        map.Drag(LevelView.Top, V(1.98f, 0, 1.98f), V(3, 0, 3));
        Assert.False(map.Map.Transform.IsRunning);
        Near(new LevelBounds(V(2, 0, 2), V(3, 1, 3)), map.Bounds("box-1"));
        map.Press(Key.Enter);

        // And the other way it is on it, although it began a little beside it.
        map.Drag(LevelView.Top, V(-2.03f, 0, -2.03f), V(-1, 0, -1));
        Assert.True(map.Map.Transform.IsRunning);
        Done(map);
        Assert.Equal(31.5, Volume(map), 3);
    }

    [Fact]
    public void ItLiesOnTheNearestSurface()
    {
        using var map = OnBlock();
        map.Box("b", V(-1, 2, -1), V(1, 3, 1));
        DrawIt(map, LevelView.Top, false, V(0, 0, 0), V(0.5f, 0, 0), V(0.5f, 0, 0.5f));
        Type(map, "-0.5");
        Done(map);
        Assert.Equal(32, Volume(map), 3);
        Assert.Equal(4 - 0.125, Volume(map, "b"), 3);
    }

    [Fact]
    public void ASlopeIsCutFlatFromTheFront()
    {
        using var map = OnBlock();
        map.Session.Selection = LevelSelection.Empty;
        Assert.True(map.Host.Editor.ExecuteJson(map.Session, """{"op": "create_wedge", "name": "ramp", "min": [-2, 2, -2], "max": [2, 4, 2], "rises": "north"}""").Ok);
        map.Frame();
        DrawIt(map, LevelView.Top, true, V(-1, 0, 1), V(1, 0, 1), V(1, 0, 0), V(-1, 0, 0));
        Type(map, "-0.5");
        Done(map);
        // Between z 0 and 1 the ramp is 1 m to 0.5 m high. Nothing of it is left above the floor of the cut.
        Assert.True(Volume(map, "ramp") < 16 - 0.9);
        Assert.Equal(["a", "ramp"], Names(map).Order());
    }

    [Fact]
    public void ACylinderCutsARoundHoleInAFlatView()
    {
        using var map = OnBlock("create_cylinder");
        DrawIt(map, LevelView.Front, false, V(-0.5f, 0.5f, 2), V(0.5f, 0.5f, 2), V(0.5f, 1.5f, 2));
        Type(map, "-1");
        Done(map);
        Assert.InRange(Volume(map), 32 - Math.PI / 4, 32 - 0.7);
    }

    [Theory]
    [InlineData(LevelView.Top)]
    [InlineData(Space)]
    public void AShapeWithoutAHoleSaysSo_AndBuildsNothingInstead(LevelView view)
    {
        using var map = OnBlock("create_stairs");
        var before = Level.State(map.Document);
        DrawIt(map, view, false, V(-1, 2, -2), V(1, 2, -2), V(1, 2, 2));
        Type(map, "-1");
        Assert.True(map.Map.Message.IsProblem);
        Assert.Contains("No hole can have the shape", map.Map.Message.Text);
        Assert.Contains("cannot be cut", Labels(map, view));
        Assert.Contains("cannot be cut", map.Map.Hint);
        Done(map);
        Assert.Equal(before, Level.State(map.Document));
        Assert.Contains("No hole", map.Map.Message.Text); // Still there to be read.

        DrawIt(map, view, false, V(-1, 2, -2), V(1, 2, -2), V(1, 2, 2));
        map.Wheel(-50);
        Assert.True(map.Map.Message.IsProblem);
        map.Wheel(5); // Up from one step below, not from fifty.
        Assert.False(map.Map.Message.IsProblem);
        Done(map);
        Assert.Equal(2f, map.Bounds("stairs-1").Min.Y, 3);
    }

    [Theory]
    [InlineData(LevelView.Top, false)]
    [InlineData(LevelView.Top, true)]
    [InlineData(Space, false)]
    [InlineData(Space, true)]
    public void ACopyOfAPrefabIsNotCut_AndSaysWhy(LevelView view, bool lines)
    {
        using var map = OnBlock();
        Assert.True(map.Host.Editor.ExecuteJson(map.Session, """{"op": "make_prefab", "objects": ["a"], "prefab": "rock", "name": "rock"}""").Ok);
        map.Frame();
        var before = Level.State(map.Document);
        DrawIt(map, view, lines, On(view).Corners);
        Assert.True(map.Map.Transform.IsRunning);
        Type(map, "-0.5");
        Assert.True(map.Map.Message.IsProblem);
        Assert.Contains("is a copy of the prefab \"prefabs/rock", map.Map.Message.Text);
        Done(map);
        Assert.Equal(before, Level.State(map.Document));

        DrawIt(map, view, lines, On(view).Corners);
        Type(map, "0.5");
        Done(map);
        Assert.Equal(2, map.Document.Objects().Count); // On it one can build.
    }

    [Fact]
    public void WhatHasGrownIsNotCut_AndSaysWhy()
    {
        using var map = new MapDriver();
        map.Host.Project.Write("flows/tree.flow", File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "samples", "tree.flow")));
        Assert.True(map.Host.Editor.ExecuteJson(map.Session, """{"op":"grow","flow":"tree","name":"oak","position":[0,0,0],"settings":{"levels":0}}""").Ok);
        var clock = Stopwatch.StartNew();
        while (map.Document.Growths.Of(map.Document.IdOf(map.Document.FindByName("oak")[0])).Progress < 1)
        {
            map.Frame();
            Assert.True(clock.Elapsed.TotalSeconds < 20);
            Thread.Sleep(1);
        }

        map.Session.Grid = new LevelGrid(0.05f, true);
        map.Press(Key.B);
        map.MoveTo(LevelView.Front, V(0, 0.5f, 0));
        map.Wheel(12); // Close enough for the thin trunk.
        Assert.Equal(["oak"], Names(map));
        map.Drag(LevelView.Front, V(0, 0.5f, 0), V(0.5f, 1, 0));
        Assert.True(map.Map.Transform.IsRunning);
        Type(map, "-1");
        Assert.Contains("oak has grown", map.Map.Message.Text);
        Done(map);
        Assert.Equal(["oak"], Names(map));
    }

    [Theory]
    [InlineData(LevelView.Top)]
    [InlineData(LevelView.Front)]
    [InlineData(LevelView.Left)]
    [InlineData(Space)]
    public void OnABlockThatWasJustDrawnOneCanDraw(LevelView view)
    {
        using var map = new MapDriver();
        map.Session.Grid = new LevelGrid(0.5f, true);
        map.Map.State.LastBlock = new LevelBounds(V(0, 0, 0), V(1, 2, 1));
        map.Press(Key.B);
        map.Drag(LevelView.Top, V(-2, 0, -2), V(2, 0, 2));
        var (corners, _) = On(view);
        map.MoveTo(view, corners[0]);
        Assert.Contains("cut into it", map.Map.Hint);
        DrawIt(map, view, false, corners);
        Type(map, "-0.5");
        Done(map);
        Assert.Equal(["box-1"], Names(map));
        Assert.Equal(31.5, Volume(map, "box-1"), 3);
        Assert.Equal(2, map.Session.History.Undo.Count);
    }

    [Fact]
    public void AClickOnAHandleBeginsALineThere()
    {
        using var map = OnBlock();
        map.Press(Key.LeftSuper, Key.Z);
        map.Map.State.LastBlock = new LevelBounds(V(0, 0, 0), V(1, 2, 1));
        map.Drag(LevelView.Top, V(-2, 0, -2), V(2, 0, 2));
        DrawIt(map, LevelView.Top, true, V(-2, 0, -2), V(-1, 0, -2), V(-1, 0, -1), V(-2, 0, -1));
        Assert.True(map.Map.Transform.IsRunning, map.Map.Hint);
        Done(map);
        Assert.Equal(31.5, Volume(map, "box-1"), 3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void In3DItGoesBelowTheGround(bool lines)
    {
        using var map = OnBlock();
        map.Press(Key.LeftSuper, Key.Z);
        DrawIt(map, Space, lines, V(0, 0, 0), V(1, 0, 0), V(1, 0, 1), V(0, 0, 1));
        Assert.Contains("below the ground", map.Map.Hint);
        Type(map, "-0.5");
        Assert.Contains("0.5 m down", Labels(map, Space));
        Done(map);
        Near(new LevelBounds(V(0, -0.5f, 0), V(1, 0, 1)), map.Bounds(Assert.Single(Names(map))));

        // The top view knows where the ground is, although the last block began below it.
        map.Press(Key.Enter);
        map.Drag(LevelView.Top, V(-2, 0, -2), V(-1, 0, -1));
        Type(map, "2");
        Near(new LevelBounds(V(-2, 0, -2), V(-1, 2, -1)), map.Bounds(Assert.Single(map.Selected())));
    }

    [Theory]
    [InlineData(LevelView.Top, false, "down")]
    [InlineData(LevelView.Top, true, "down")]
    [InlineData(LevelView.Front, false, "to the back")]
    [InlineData(LevelView.Left, true, "to the back")]
    public void BesideEverythingAFlatViewGoesPastThePlaneToo(LevelView view, bool lines, string way)
    {
        using var map = OnBlock();
        map.Press(Key.LeftSuper, Key.Z);
        map.Map.State.LastBlock = new LevelBounds(V(0, 0, 0), V(1, 1, 1));
        var flat = map.Map.ViewOf(map.Of(view))!;
        var (depth, isUp) = ((int)flat.Depth, flat.Forward[(int)flat.Depth] < 0);
        var from = isUp ? 0 : 1; // The side away from the viewer.
        DrawIt(map, view, lines, Vector3.Zero, flat.Right, flat.Right + flat.Up, flat.Up);
        var name = Assert.Single(Names(map));
        Assert.DoesNotContain(Labels(map, view), text => text.Contains(way));

        map.Wheel(-2); // From 1 to 0.5 and past 0.
        Expect(-0.5f);
        Assert.Contains($"0.5 m {way}", Labels(map, view));
        map.Wheel(-1);
        Expect(-1);
        map.Wheel(2);
        Expect(0.5f);
        Type(map, "-2.25");
        Expect(-2.25f);
        Assert.Contains($"2.25 m {way}", Labels(map, view));
        map.Wheel(1); // What was typed is over.
        Expect(-2);
        Type(map, "3");
        Expect(3);
        Assert.Single(map.Session.History.Undo);
        Done(map);
        map.Press(Key.LeftSuper, Key.Z);
        Assert.Empty(map.Document.Objects());

        void Expect(float amount)
        {
            var box = map.Bounds(name);
            var to = isUp ? from + amount : from - amount;
            Assert.Equal(Math.Min(from, to), box.Min[depth], 4);
            Assert.Equal(Math.Max(from, to), box.Max[depth], 4);
        }
    }

    // The interface has more than is needed here.
    public class Painter : DispatchProxy
    {
        public MapView? Shown;

        public List<string> Texts { get; } = [];

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            Texts.AddRange(args?.OfType<string>() ?? []);
            return method!.Name == "get_View" ? Shown : method.ReturnType is { IsValueType: true } type && type != typeof(void) ? Activator.CreateInstance(type) : null;
        }
    }
}
