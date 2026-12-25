//
// CatchTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Linq;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>Corners, edges and the like that the mouse catches. The flat views show a metre as 40 points, and the numbers here are on no grid.</summary>
public class CatchTests
{
    private static MapCatch? At(MapDriver map, LevelView view, Vector3 place, Vector2 beside = default, CatchOptions? options = null)
    {
        map.Input.MouseLocation = map.On(view, place) + beside;
        map.Frame();
        return map.Map.Catch(map.Map.Pointer, options);
    }

    // Exactly there: an operation rounds to the grid otherwise.
    private static void Put(MapDriver map, string name, Vector3 min, Vector3 max)
    {
        var grid = map.Session.Grid;
        map.Session.Grid = grid with { Snap = false };
        map.Box(name, min, max);
        map.Session.Grid = grid;
    }

    private static MapDriver WithBox()
    {
        var map = new MapDriver();
        Put(map, "Box", new Vector3(0.13f, 0, 0.17f), new Vector3(2.13f, 1.1f, 1.97f));
        return map;
    }

    [Theory]
    [InlineData(CatchKind.Corner, 2.13f, 1.97f)]
    [InlineData(CatchKind.Middle, 1.13f, 1.97f)]
    [InlineData(CatchKind.Center, 1.13f, 1.07f)]
    public void InAFlatView_WhatIsNearestToTheViewerIsCaught(CatchKind kind, float x, float z)
    {
        using var map = WithBox();
        var found = At(map, LevelView.Top, new Vector3(x, 0, z), new Vector2(4, -3));

        Assert.Equal(kind, found?.Kind);
        MapDriver.Near(new Vector3(x, 1.1f, z), found!.Value.Point);
        Assert.Equal(map.Document.IdOf(map.Document.FindByName("Box").Single()), found.Value.Id);
    }

    [Fact]
    public void OnAnEdge_TheGridStillSaysWhereAlongIt()
    {
        using var map = WithBox();
        map.Session.Grid = new LevelGrid(0.25f, true);
        var found = At(map, LevelView.Top, new Vector3(1.56f, 0, 1.97f), new Vector2(0, 4));

        Assert.Equal(CatchKind.Edge, found?.Kind);
        MapDriver.Near(new Vector3(1.5f, 1.1f, 1.97f), found!.Value.Point);
    }

    [Fact]
    public void WhereTwoEdgesCrossAsSeenFromAbove()
    {
        using var map = WithBox();
        Put(map, "Beam", new Vector3(-1, 2, 0.6f), new Vector3(3, 2.3f, 0.9f));
        var found = At(map, LevelView.Top, new Vector3(2.13f, 0, 0.9f), new Vector2(3, -3));

        Assert.Equal(CatchKind.Crossing, found?.Kind);
        MapDriver.Near(new Vector3(2.13f, 2.3f, 0.9f), found!.Value.Point);
    }

    [Fact]
    public void In3D_OnlyWhatCanBeSeenIsCaught()
    {
        using var map = WithBox();
        var front = new Vector3(2.13f, 1.1f, 1.97f);
        Assert.Equal(front, At(map, LevelView.Perspective, front, new Vector2(4, 4))?.Point);
        Assert.NotEqual(CatchKind.Corner, At(map, LevelView.Perspective, new Vector3(0.13f, 0, 0.17f))?.Kind);

        // The same place on the ground counts as soon as nothing is in front of it.
        map.Input.MouseLocation = map.On(LevelView.Perspective, new Vector3(0.13f, 0, 0.17f));
        map.Frame();
        map.Session.Selection = LevelSelection.Of(map.Document.IdOf(map.Document.FindByName("Box").Single()));
        map.Press(Key.H);
        Put(map, "Low", new Vector3(0.13f, -1, 0.17f), new Vector3(1, 0, 1));
        Assert.Equal(CatchKind.Corner, map.Map.Catch(map.Map.Pointer)?.Kind);
    }

    [Fact]
    public void TheCentreOfACircleIsCaught_AndNoneOfTheManySidesOfIt()
    {
        using var map = new MapDriver();
        map.Session.Grid = new LevelGrid(0.25f, false);
        var made = map.Host.Editor.ExecuteJson(map.Session, """{"op":"create_cylinder","name":"Post","min":[0.1,0,0.1],"max":[2.3,1,2.3],"sides":32}""");
        Assert.True(made.Ok, made.Error?.Message);
        map.Frame();

        var center = At(map, LevelView.Top, new Vector3(1.2f, 0, 1.2f), new Vector2(3, 0));
        Assert.Equal(CatchKind.Center, center?.Kind);
        MapDriver.Near(new Vector3(1.2f, 1, 1.2f), center!.Value.Point);
        Assert.Equal(1.1f, center.Value.Radius, 2);

        Assert.Equal(CatchKind.Edge, At(map, LevelView.Top, new Vector3(2.3f, 0, 1.2f))?.Kind);
    }

    [Fact]
    public void WhatIsMovedGoesExactlyToTheCornerOfSomethingElse()
    {
        using var map = WithBox();
        map.Session.Grid = new LevelGrid(0.5f, true);
        Put(map, "Small", new Vector3(-3, 0, -3), new Vector3(-1.5f, 0.5f, -1.5f));
        map.Session.Selection = LevelSelection.Empty;

        // Grabbed on its line, away from any of its corners. Its corner ends some points beside the one of the box.
        map.Hold(map.On(LevelView.Top, new Vector3(-2.6f, 0, -1.5f)), map.On(LevelView.Top, new Vector3(-2.6f + 1.63f + 0.1f, 0, -1.5f + 1.67f - 0.08f)));
        Assert.Equal(CatchKind.Corner, map.Map.Caught?.Kind);
        map.Input.Release(MouseButton.Left);
        map.Frame();

        map.Frame();
        MapDriver.Near(new Vector3(0.13f, 0.5f, 0.17f), map.Bounds("Small").Max);
        Assert.Null(map.Map.Caught);
    }

    [Fact]
    public void WithTheKeyForNoSnapping_AndWhenSwitchedOff_NothingIsCaught()
    {
        using var map = WithBox();
        var corner = new Vector3(2.13f, 0, 1.97f);
        Assert.NotNull(At(map, LevelView.Top, corner));

        map.Input.Press(Key.LeftControl);
        Assert.Null(At(map, LevelView.Top, corner));
        map.Input.Release(Key.LeftControl);
        map.Map.Actions.ToggleCatching();
        Assert.Null(At(map, LevelView.Top, corner));
        map.Map.Actions.ToggleCatching();
        Assert.NotNull(At(map, LevelView.Top, corner));
    }

    [Fact]
    public void ABlockIsDrawnFromCornerToCorner()
    {
        using var map = WithBox();
        map.Session.Grid = new LevelGrid(0.5f, true);
        Put(map, "Other", new Vector3(-3.4f, 0, -3.3f), new Vector3(-2.4f, 1, -2.3f));
        map.Press(Key.B);
        map.Drag(map.On(LevelView.Top, new Vector3(-2.4f, 0, -2.3f)) + new Vector2(4, 4), map.On(LevelView.Top, new Vector3(0.13f, 0, 0.17f)) - new Vector2(4, 4));

        var made = map.Document.BoundsOf(map.Session.SelectedObjects().Single())!.Value;
        MapDriver.Near(new Vector3(-2.4f, 0, -2.3f), made.Min with { Y = 0 });
        MapDriver.Near(new Vector3(0.13f, 0, 0.17f), made.Max with { Y = 0 });
    }

    // Every point is clicked a little beside a corner, and the grid would put it somewhere else.
    [Theory]
    [InlineData(LevelView.Top)]
    [InlineData(LevelView.Perspective)]
    public void APipeGoesFromCornerToCorner(LevelView view)
    {
        using var map = Drawing(Key.U);
        Vector3 from = new(0.13f, 1.1f, 1.97f), to = new(-2.4f, 1.1f, -2.3f);
        Beside(map, view, from, to);
        map.Press(Key.Enter);

        var made = map.Bounds("pipe-1");
        MapDriver.Near(((from + to) / 2) with { Y = 0 }, ((made.Min + made.Max) / 2) with { Y = 0 });
    }

    [Fact]
    public void AnOutlineThatIsTurnedBeginsAtACorner()
    {
        using var map = Drawing(Key.K);
        Beside(map, LevelView.Top, new Vector3(2.13f, 0, 1.97f));
        Beside(map, LevelView.Top, new(4, 0, 1), new(4, 0, 0), new(2.13f, 0, 1.97f), new(4.05f, 0, 0.5f));

        var made = map.Bounds("spin-1");
        Assert.Equal((2.13f, 5.87f, 1.97f), (made.Min.X, made.Max.X, made.Max.Z), Within);
    }

    private static readonly IEqualityComparer<(float, float, float)> Within = EqualityComparer<(float, float, float)>.Create((a, b) =>
        Math.Abs(a.Item1 - b.Item1) + Math.Abs(a.Item2 - b.Item2) + Math.Abs(a.Item3 - b.Item3) < 1e-3f, _ => 0);

    private static MapDriver Drawing(Key tool)
    {
        var map = new MapDriver(tools: [new SelectTool(), new SpinTool(), new FollowTool()]);
        Put(map, "Box", new Vector3(0.13f, 0, 0.17f), new Vector3(2.13f, 1.1f, 1.97f));
        Put(map, "Other", new Vector3(-3.4f, 0, -3.3f), new Vector3(-2.4f, 1.1f, -2.3f));
        map.Session.Grid = new LevelGrid(0.5f, true);
        map.Session.Selection = LevelSelection.Empty;
        map.Press(tool);
        return map;
    }

    private static void Beside(MapDriver map, LevelView view, params Vector3[] points)
    {
        foreach (var point in points)
        {
            var at = map.On(view, point + new Vector3(point.X < 0 || point.X > 2 ? -0.08f : 0.08f, 0, -0.08f)); // On the top of the block, near its corner.
            map.Drag(at, at);
            map.Frame(30); // So that two clicks near each other are no double click.
        }
    }

    [Fact]
    public void ALineIsDrawnSquareToASlantedEdge()
    {
        using var map = WithBox();
        Assert.True(map.Host.Editor.ExecuteJson(map.Session, """{"op":"rotate","objects":["Box"],"axis":"y","degrees":30}""").Ok);
        map.Frame();
        var solid = map.Map.Scene.Find(map.Document.IdOf(map.Document.FindByName("Box").Single()))!;
        var (from, to) = solid.Edges.Select(edge => (From: solid.Points[edge.From], To: solid.Points[edge.To])).First(edge => edge.From.Y > 1 && edge.To.Y > 1);
        var way = Vector3.Normalize(to - from);
        var away = Vector3.Normalize(Vector3.Cross(way, Vector3.UnitY)) * (Vector3.Dot(Vector3.Cross(way, Vector3.UnitY), from - solid.Bounds.Center) > 0 ? 1 : -1);
        var found = At(map, LevelView.Top, from + away * 1.3f + way * 0.05f, default, new CatchOptions { From = from });

        Assert.Equal(CatchKind.Square, found?.Kind);
        Assert.Equal(0, Vector3.Dot(found!.Value.Point - from, way), 3);
    }

    [Fact]
    public void ASideThatIsPulledGoesAsFarAsTheCornerUnderTheMouse()
    {
        using var map = WithBox();
        map.Session.Grid = new LevelGrid(0.5f, true);
        Put(map, "Low", new Vector3(3, 0, 0), new Vector3(4, 0.5f, 1));
        map.Session.Selection = LevelSelection.Of(map.Document.IdOf(map.Document.FindByName("Low").Single()));
        map.Frame();
        map.Drag(map.On(LevelView.Front, new Vector3(3.5f, 0.5f, 0)), map.On(LevelView.Front, new Vector3(3.2f, 1.1f, 0)));
        Assert.Equal(1, map.Bounds("Low").Max.Y, 3); // The edge is not under the mouse.

        map.Drag(map.On(LevelView.Front, new Vector3(3.5f, 1, 0)), map.On(LevelView.Front, new Vector3(2.13f, 1.1f, 0)) + new Vector2(3, 3));
        Assert.Equal(1.1f, map.Bounds("Low").Max.Y, 3);
    }

    [Fact]
    public void SomethingInACopyIsCaughtToo()
    {
        using var map = WithBox();
        var made = map.Host.Editor.ExecuteJson(map.Session, """{"op":"group","objects":["Box"],"name":"Set"}""");
        Assert.True(made.Ok, made.Error?.Message);
        map.Frame();
        Assert.Equal(CatchKind.Corner, At(map, LevelView.Top, new Vector3(2.13f, 0, 1.97f))?.Kind);

        // But not while the group around it is what moves.
        var group = map.Document.IdOf(map.Document.FindByName("Set").Single());
        Assert.Null(At(map, LevelView.Top, new Vector3(2.13f, 0, 1.97f), default, new CatchOptions { Except = new System.Collections.Generic.HashSet<Fluint.Layer.Ecs.StableId> { group } }));
    }
}
