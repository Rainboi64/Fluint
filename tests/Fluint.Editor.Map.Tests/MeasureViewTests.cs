//
// MeasureViewTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.IO;
using System.Linq;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Ecs;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Measuring;
using Fluint.Layer.UI.Panels;
using Fluint.Measuring.Editor;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>Dimensions and guides by hand. The flat views show a metre as 40 points.</summary>
public sealed class MeasureViewTests : IDisposable
{
    private const LevelView Top = LevelView.Top, Space = LevelView.Perspective;

    private readonly MapDriver _map;
    private readonly IDimensions _dimensions;

    // A block of 4 x 1 x 2 metres, and one of a metre to the right of it.
    public MeasureViewTests()
    {
        var host = new Levels.Tests.TestHost(workspace: new LevelWorkspace(Directory.CreateTempSubdirectory("fluint-map-").FullName));
        _dimensions = host.Packet.GetSingleton<IDimensions>();
        _map = new MapDriver(host, [new SelectTool(), new MeasureTool(_dimensions), new GuideTool()]);
        IReadOnlyList<IMapOverlay> overlays = [new DimensionOverlay(_dimensions), new GuideOverlay()];
        IReadOnlyList<ICatchSource> sources = [new GuideCatch()];
        (_map.Map.Overlays, _map.Map.CatchSources) = (() => overlays, () => sources);
        _map.Box("wide", new(-3, 0, -1), new(1, 1, 1));
        _map.Box("small", new(3, 0, -1), new(4, 1, 0));
        _map.Session.Selection = LevelSelection.Empty;
        _map.Frame();
    }

    public void Dispose()
    {
        _map.Dispose();
    }

    private List<Entity> All<T>() where T : struct
    {
        return [.. _map.Document.Objects().Where(_map.Document.Registry.Has<T>)];
    }

    private (Dimension Dimension, DimensionReading Reading) Only()
    {
        return Of(Assert.Single(All<Dimension>()));
    }

    private (Dimension Dimension, DimensionReading Reading) Of(Entity entity)
    {
        Assert.True(_map.Document.Registry.TryGet<Dimension>(entity, out var dimension));
        return (dimension, _dimensions.Read(_map.Document, dimension));
    }

    private Pose Guide(out bool isPlane)
    {
        var entity = Assert.Single(All<Guide>());
        Assert.True(_map.Document.Registry.TryGet<Guide>(entity, out var guide));
        isPlane = guide.IsPlane;
        return _map.Document.PoseOf(entity);
    }

    private static Vector3 WayOf(Pose pose)
    {
        return pose.DirectionToWorld(new Double3(0, 1, 0)).ToVector3();
    }

    // ---------------------------------------------------------------------------------------------------------
    // Measuring
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void AnEdgeIsMeasuredWithOneClickAndOneForItsLine()
    {
        _map.Press(Key.D);
        Assert.Equal(MeasureTool.ToolId, _map.Map.State.Tool);
        _map.Click(Top, new(-2, 0, 1));
        Assert.Empty(All<Dimension>()); // Only shown until now.
        _map.Click(Top, new(-1.5f, 0, 2));

        var (_, reading) = Only();
        Assert.Equal(4, reading.Value!.Value, 4);
        Assert.Equal(2, reading.LineFrom.Z, 4);
        Assert.Equal([_map.Document.NameOf(All<Dimension>()[0])], _map.Selected());

        _map.Host.Editor.Undo(_map.Session);
        Assert.Empty(All<Dimension>());
    }

    [Theory]
    [InlineData(1.5f, -2.5f, DimensionWay.X, 2)] // Above both points: only across.
    [InlineData(4.6f, -0.5f, DimensionWay.Z, 1)] // Beside both: only the other way.
    public void WhereTheLineIsPulled_SaysWhatCounts(float x, float z, DimensionWay way, double expected)
    {
        _map.Map.State.Tool = MeasureTool.ToolId;
        _map.Click(Top, new(1, 0, -1));
        _map.Click(Top, new(3, 0, 0));
        // Between and beside the points.
        _map.Click(Top, way == DimensionWay.X ? new(2, 0, z) : new(x, 0, z));

        var (dimension, reading) = Only();
        Assert.Equal(way, dimension.Way);
        Assert.Equal(expected, reading.Value!.Value, 4);
    }

    [Fact]
    public void AChainGoesOnInOneLineWithOneClickEach()
    {
        _map.Map.State.Tool = MeasureTool.ToolId;
        _map.Click(Top, new(-3, 0, -1));
        _map.Click(Top, new(1, 0, -1));
        _map.Click(Top, new(-1, 0, -2));
        Assert.Single(All<Dimension>());
        _map.Click(Top, new(3, 0, -1));
        _map.Click(Top, new(4, 0, -1));

        var readings = All<Dimension>().ConvertAll(entity => Of(entity).Reading);
        Assert.Equal([4, 2, 1], readings.Select(reading => Math.Round(reading.Value!.Value, 4)));
        Assert.All(readings, reading => Assert.Equal(-2, reading.LineFrom.Z, 4));

        _map.Press(Key.Escape);
        _map.Press(Key.Escape);
        Assert.Equal("select", _map.Map.State.Tool);
    }

    [Fact]
    public void TwoFacesIn3D()
    {
        _map.Session.Cameras["2"] = new LevelCamera(new Vector3(1.5f, 5, 3.5f), new Vector3(1.5f, 1, 0), 60) { View = Space };
        _map.Map.State.Tool = MeasureTool.ToolId;
        // From the top of one to the top of the other, which is a metre higher.
        _map.Click(Space, new(-0.7f, 1, 0.3f));
        Assert.Empty(All<Dimension>());
        _map.Do("""{"op": "translate", "objects": ["small"], "by": [0, 1, 0]}""");
        _map.Click(Space, new(3.25f, 2, -0.25f));
        _map.Click(Space, new(2, 1.5f, 0));

        var (dimension, reading) = Only();
        Assert.Equal((MeasuredSpot.Face, MeasuredSpot.Face), (dimension.From.Spot, dimension.To.Spot));
        Assert.Equal(1, reading.Value!.Value, 4);
    }

    [Fact]
    public void OnTheWheelItIsUnderItsKey()
    {
        IReadOnlyList<IMapSlices> slices = [new EditSlices(), new MeasuringSlices()];
        _map.Map.Slices = () => slices;
        _map.Map.Typed(Key.D, Key.D).Run!();
        _map.Frame();
        Assert.Equal(MeasureTool.ToolId, _map.Map.State.Tool);
        _map.Map.Typed(Key.Y).Run!();
        _map.Frame();
        Assert.Equal(GuideTool.ToolId, _map.Map.State.Tool);
        _map.Map.Typed(Key.Z).Run!();
        _map.Frame();
        Assert.Equal("select", _map.Map.State.Tool);
        _map.Map.Typed(Key.D, Key.Y).Run!();
        Assert.Equal(GuideTool.ToolId, _map.Map.State.Tool);
    }

    // The two slopes of a roof: an edge of each, and then the arc between them goes as far as the mouse.
    [Fact]
    public void TheAngleBetweenTwoEdges()
    {
        _map.Do("""{"op": "create_wedge", "name": "west", "min": [-2, 0, 2], "max": [0, 2, 4], "rises": "east"}""");
        _map.Do("""{"op": "create_wedge", "name": "east", "min": [0, 0, 2], "max": [2, 2, 4], "rises": "west"}""");
        _map.Session.Selection = LevelSelection.Empty;
        _map.Press(Key.D);
        _map.Click(LevelView.Front, new(-1.2f, 0.8f, 4));
        _map.Frame(30);
        _map.Click(LevelView.Front, new(1.2f, 0.8f, 4));
        _map.Frame(30);
        _map.Click(LevelView.Front, new(0.3f, 0.5f, 4));

        var (dimension, reading) = Only();
        Assert.Equal((DimensionKind.Angle, 90), (dimension.Kind, Math.Round(reading.Value!.Value, 3)));
        Assert.Equal(1.5, reading.Radius, 3);
        _map.Press(Key.Escape);
        _map.Session.Selection = LevelSelection.Empty;
        _map.Frame(30);
        _map.Click(LevelView.Front, new(0.75f, 2 - MathF.Sqrt(1.5f * 1.5f - 0.75f * 0.75f), 4));
        Assert.Equal([_map.Document.NameOf(Assert.Single(All<Dimension>()))], _map.Selected());
    }

    // As in a drawing: from its thin side it would only lie over what it measures.
    [Theory]
    [InlineData("[0, -1, 0]")]
    [InlineData("[0, -1, -0.2]")] // Leans a little, as in a chain whose points are not all equally deep.
    public void AFlatViewShowsWhatIsDrawnInItsPlane(string aside)
    {
        _map.Do($$"""{"op": "create_dimension", "name": "m", "from": {"object": "wide", "at": [-3, 0, 1]}, "to": {"object": "wide", "at": [1, 0, 1]}, "aside": {{aside}}} """);
        foreach (var (view, selected) in ((LevelView, string)[])[(LevelView.Front, "m"), (Top, "wide")])
        {
            _map.Session.Selection = LevelSelection.Empty;
            _map.Frame();
            _map.Click(view, new(-2.5f, -1, 1));
            Assert.Equal([selected], _map.Selected());
        }
    }

    [Fact]
    public void ItsLineIsDragged_AndAClickSelectsIt()
    {
        _map.Do("""{"op": "create_dimension", "name": "m", "from": {"object": "wide", "at": [-3, 1, 1]}, "to": {"object": "wide", "at": [1, 1, 1]}, "aside": [0, 0, 1]}""");
        _map.Session.Selection = LevelSelection.Empty;
        _map.Frame();
        _map.Click(Top, new(-2.5f, 0, 2));
        Assert.Equal(["m"], _map.Selected());

        _map.Drag(Top, new(-2.5f, 0, 2), new(-2.5f, 0, 3));
        Assert.Equal(3, Only().Reading.LineFrom.Z, 4);
        _map.Host.Editor.Undo(_map.Session);
        Assert.Equal(2, Only().Reading.LineFrom.Z, 4);

        // Hidden ones are not there for the mouse either.
        _map.Session.Selection = LevelSelection.Empty;
        _map.Map.State.ShowsDimensions = false;
        _map.Click(Top, new(-2.5f, 0, 2));
        Assert.Empty(_map.Selected());
    }

    [Fact]
    public void WhatWasDeletedLeavesItRed_AndTheRedDotFindsSomethingNew()
    {
        _map.Do("""{"op": "create_dimension", "name": "m", "from": {"object": "wide", "at": [1, 1, -1]}, "to": {"object": "small", "at": [3, 1, -1]}, "aside": [0, 0, -1]}""");
        _map.Session.Selection = LevelSelection.Of(_map.Document.IdOf(_map.Document.FindByName("small").Single()));
        _map.Press(Key.Delete);
        Assert.True(Only().Reading.IsToLost);

        _map.Box("new", new(2, 0, 2), new(4, 1, 3));
        _map.Session.Selection = LevelSelection.Empty;
        _map.Drag(Top, new(3, 0, -1), new(2, 0, 2));
        var (_, reading) = Only();
        Assert.False(reading.IsLost);
        Assert.Equal(Math.Sqrt(10), reading.Value!.Value, 4);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Guides
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void AGuideIsDraggedAwayFromAnEdge()
    {
        _map.Press(Key.Y);
        Assert.Equal(GuideTool.ToolId, _map.Map.State.Tool);
        _map.Drag(Top, new(-2, 0, 1), new(-2, 0, 2.52f));

        var pose = Guide(out var isPlane);
        Assert.False(isPlane);
        Assert.Equal(2.5f, pose.Position.Z, 4);
        Assert.Equal(1, Math.Abs(WayOf(pose).X), 4);
        _map.Host.Editor.Undo(_map.Session);
        Assert.Empty(All<Guide>());
    }

    [Fact]
    public void AfterAClickItFollowsTheMouse_AndDigitsSayHowFar()
    {
        _map.Map.State.Tool = GuideTool.ToolId;
        _map.Click(Top, new(-2, 0, 1));
        _map.MoveTo(Top, new(-2, 0, 1.5f));
        _map.MoveTo(Top, new(-2, 0, 1.6f));
        _map.Press(Key.D3);
        _map.Press(Key.Enter);
        Assert.Equal(4, Guide(out _).Position.Z, 4);

        _map.Click(Top, new(-2, 0, -1));
        _map.MoveTo(Top, new(-2, 0, -2));
        _map.MoveTo(Top, new(-2, 0, -2.1f));
        Assert.Null(_map.Map.Caught); // Not itself.
        _map.Press(Key.Escape);
        Assert.Single(All<Guide>());

        // The way the mouse goes is more, also there.
        _map.Host.Editor.Undo(_map.Session);
        _map.Click(Top, new(-2, 0, -1));
        _map.MoveTo(Top, new(-2, 0, -2));
        _map.Press(Key.D3);
        _map.Press(Key.Enter);
        Assert.Equal(-4, Guide(out _).Position.Z, 4);
    }

    [Fact]
    public void ThroughTwoPoints_AndFromAFace()
    {
        _map.Map.State.Tool = GuideTool.ToolId;
        _map.Drag(Top, new(1, 0, 1), new(3, 0, 0));
        var way = WayOf(Guide(out _));
        Assert.Equal(-0.5f, way.Z / way.X, 4);
        _map.Host.Editor.Undo(_map.Session);

        _map.Session.Grid = _map.Session.Grid with { Snap = false };
        _map.Session.Cameras["2"] = new LevelCamera(new Vector3(0, 4, 5), new Vector3(0, 1, 0), 60) { View = Space };
        // In the middle of the face, where its centre is caught too.
        var from = new Vector3(-1, 1, 0);
        _map.Drag(Space, from, from + new Vector3(0, 1.5f, 0));
        var pose = Guide(out var isPlane);
        Assert.True(isPlane);
        Assert.InRange(pose.Position.Y, 2.3f, 2.7f);
    }

    [Fact]
    public void WhatIsMovedGoesToAGuide_UnlessItIsHidden()
    {
        _map.Do("""{"op": "create_guide", "name": "g", "at": [0, 0, 2.13], "along": [1, 0, 0]}""");
        _map.Session.Selection = LevelSelection.Empty;
        _map.MoveTo(Top, new(5, 0, 2.2f));
        Assert.Equal(CatchKind.Guide, _map.Map.Catch(_map.Map.Pointer)?.Kind);
        Assert.Equal(2.13f, _map.Map.Catch(_map.Map.Pointer)!.Value.Point.Z, 4);

        _map.Map.State.ShowsGuides = false;
        _map.Frame();
        Assert.Null(_map.Map.Catch(_map.Map.Pointer));
    }

    [Fact]
    public void AGuideIsSelectedMovedAndDeletedLikeAnythingElse()
    {
        _map.Do("""{"op": "create_guide", "name": "g", "at": [0, 0, 2], "along": [1, 0, 0]}""");
        _map.Session.Selection = LevelSelection.Empty;
        _map.Click(Top, new(4, 0, 2));
        Assert.Equal(["g"], _map.Selected());
        _map.Drag(Top, new(4, 0, 2), new(4, 0, 3));
        Assert.Equal(3, Guide(out _).Position.Z, 4);
        _map.Press(Key.Delete);
        Assert.Empty(All<Guide>());
    }
}
