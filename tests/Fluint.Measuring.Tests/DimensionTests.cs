//
// DimensionTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Measuring;
using Xunit;

namespace Fluint.Measuring.Tests;

/// <summary>What dimensions measure, and what becomes of them when the things they hold on to change.</summary>
public sealed class DimensionTests : IDisposable
{
    private readonly MeasuringHost _host = new();

    public void Dispose()
    {
        _host.Dispose();
    }

    private static void Is(double expected, DimensionReading reading)
    {
        Assert.NotNull(reading.Value);
        Assert.Equal(expected, reading.Value.Value, 4);
    }

    private static string Corners(string a, string b, string more = "")
    {
        return $$"""{"from": {"object": "box", "at": {{a}} }, "to": {"object": "box", "at": {{b}} }{{more}} }""";
    }

    // ---------------------------------------------------------------------------------------------------------
    // Measuring
    // ---------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("straight", 3.7416574)]
    [InlineData("x", 2)]
    [InlineData("y", 1)]
    [InlineData("z", 3)]
    [InlineData("top", 3.6055513)]
    [InlineData("front", 2.236068)]
    [InlineData("side", 3.1622777)]
    public void BetweenTwoCorners_TheWaySaysWhichPartCounts(string way, double expected)
    {
        _host.Box();
        Is(expected, _host.Measure(Corners("[0,0,0]", "[2,1,3]", $", \"way\": \"{way}\"")));
        var dimension = _host.Dimension();
        Assert.Equal((MeasuredSpot.Corner, MeasuredSpot.Corner), (dimension.From.Spot, dimension.To.Spot));
    }

    [Fact]
    public void AnEdgeAlone_IsMeasuredFromEndToEnd()
    {
        _host.Box();
        Is(3, _host.Measure($$"""{"from": {"object": "box", "edge": {{_host.Edge("box", (0, 0, 0), (0, 0, 3))}} } }"""));
    }

    [Fact]
    public void ParallelFaces_AreMeasuredAtRightAngles_AndLeaningOnesAsAnAngle()
    {
        _host.Box();
        var (left, right, up) = (_host.Face("box", -1, 0, 0), _host.Face("box", 1, 0, 0), _host.Face("box", 0, 1, 0));
        var reading = _host.Measure($$"""{"from": {"object": "box", "face": {{left}} }, "to": {"object": "box", "face": {{right}} } }""");
        Is(2, reading);
        Assert.Equal(DimensionKind.Distance, reading.Kind);

        reading = _host.Measure($$"""{"from": {"object": "box", "face": {{left}} }, "to": {"object": "box", "face": {{up}} } }""", "corner");
        Is(90, reading);
        Assert.Equal(DimensionKind.Angle, reading.Kind);
    }

    [Fact]
    public void AnAngleOfASlope_IsMeasuredOnTheSideThatIsMeant()
    {
        _host.Do("""{"op": "create_wedge", "name": "ramp", "min": [0, 0, 0], "max": [4, 2, 2], "rises": "east"}""");
        var (low, high, end) = ((0.0, 0.0, 2.0), (4.0, 2.0, 2.0), (4.0, 0.0, 2.0));
        var reading = _host.Measure($$"""{"from": {"object": "ramp", "edge": {{_host.Edge("ramp", low, end)}} }, "to": {"object": "ramp", "edge": {{_host.Edge("ramp", low, high)}} } }""");
        Is(Math.Atan2(2, 4) * 180 / Math.PI, reading);
        Assert.True(reading.Center.Length - 2 < 1e-4);
        Assert.InRange(reading.Radius, 0.2, 1.5); // It can be seen where nobody says how far out it goes.
    }

    [Fact]
    public void SomethingRound_ShowsItsDiameter()
    {
        _host.Do("""{"op": "create_cylinder", "name": "post", "min": [0, 0, 0], "max": [2, 1, 2], "sides": 32}""");
        Assert.True(_host.Level.TryGetSolid(_host.Find("post"), out var solid));
        var top = solid.Vertices.Where(vertex => _host.Level.PoseOf(_host.Find("post")).ToWorld((Double3)vertex.Position).Y > 0.9).Select(vertex => vertex.Id).ToHashSet();
        var edge = solid.Topology.Edges.First(side => top.Contains(side.A) && top.Contains(side.B));
        var reading = _host.Measure($$"""{"from": {"object": "post", "edge": [{{edge.A}}, {{edge.B}}]} }""");
        Is(2, reading);
        Assert.Equal((DimensionKind.Circle, false), (reading.Kind, reading.IsRadius));

        // Its centre is a place like any other.
        Is(5, _host.Measure($$"""{"from": {"object": "post", "edge": [{{edge.A}}, {{edge.B}}]}, "to": {"at": [6, 1, 1]} }""", "far"));
        Assert.Equal(MeasuredSpot.CircleCenter, _host.Dimension("far").From.Spot);
    }

    [Theory]
    [InlineData("""{"from": {"object": "box", "at": [0,0,0]}, "to": {"object": "box", "at": [0,0,0]}}""", "nothing_between")]
    [InlineData("""{"from": {"object": "box", "at": [0,0,0]}, "to": {"object": "box", "at": [0,1,0]}, "way": "top"}""", "nothing_between")]
    [InlineData("""{"from": {"object": "box", "at": [0,0,0]}}""", "missing_parameter")]
    [InlineData("""{"from": {"object": "box", "corner": 99}, "to": {"at": [0,0,0]}}""", "unknown_corner")]
    [InlineData("""{"from": {"object": "box", "face": 99}, "to": {"at": [0,0,0]}}""", "unknown_face")]
    public void WhatCannotBeMeasured_IsRefusedWithAReason(string request, string code)
    {
        _host.Box();
        var before = _host.Level.Objects().Count();
        Assert.Equal(code, _host.Fail("""{"op": "create_dimension", """ + request[1..]).Code);
        Assert.Equal(before, _host.Level.Objects().Count());
    }

    // ---------------------------------------------------------------------------------------------------------
    // Following
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void ItFollowsWhatItHoldsOnTo_AndUndoToo()
    {
        _host.Box();
        _host.Do("""{"op": "create_box", "name": "other", "min": [5, 0, 0], "max": [6, 1, 3]}""");
        Is(3, _host.Measure("""{"from": {"object": "box", "at": [2,0,0]}, "to": {"object": "other", "at": [5,0,0]}}"""));

        _host.Do("""{"op": "translate", "objects": ["other"], "by": [1.5, 0, 0]}""");
        Is(4.5, _host.Read());
        _host.Do("""{"op": "resize", "objects": ["box"], "min": [0, 0, 0], "max": [3, 1, 3]}""");
        Is(3.5, _host.Read());
        _host.Editor.Undo(_host.Session);
        _host.Editor.Undo(_host.Session);
        Is(3, _host.Read());
    }

    [Fact]
    public void ItsLineTurnsWithTheThing_WhenBothEndsAreOnIt()
    {
        _host.Box();
        _host.Measure(Corners("[0,0,0]", "[2,0,0]", """, "aside": [0, 0, -1]"""));
        _host.Do("""{"op": "rotate", "objects": ["box"], "axis": "y", "degrees": 90, "pivot": [0, 0, 0]}""");
        var reading = _host.Read();
        Is(2, reading);
        var aside = (reading.LineFrom + reading.LineTo) / 2 - reading.Middle;
        Assert.Equal(1, Math.Abs(aside.X), 4);
        Assert.Equal(0, aside.Z, 4);
    }

    [Fact]
    public void MovingItsLine_ChangesOnlyThat()
    {
        _host.Box();
        _host.Measure(Corners("[0,0,0]", "[2,0,0]"));
        _host.Do("""{"op": "set_dimension", "dimension": "measure", "aside": [0, 0, -2]}""");
        var reading = _host.Read();
        Is(2, reading);
        Assert.Equal(-2, reading.LineFrom.Z, 4);
        Assert.Equal(0, reading.From.Z, 4);
    }

    // ---------------------------------------------------------------------------------------------------------
    // When something is gone
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void WhenItsObjectIsDeleted_ItStaysWhereItIsAndHasNoNumber()
    {
        _host.Box();
        _host.Do("""{"op": "create_box", "name": "other", "min": [5, 0, 0], "max": [6, 1, 3]}""");
        var before = _host.Measure("""{"from": {"object": "box", "at": [2,0,0]}, "to": {"object": "other", "at": [5,0,0]}}""");
        _host.Do("""{"op": "delete", "objects": ["other"]}""");

        var lost = _host.Read();
        Assert.Null(lost.Value);
        Assert.Equal((false, true), (lost.IsFromLost, lost.IsToLost));
        Assert.True((lost.To - before.To).Length < 1e-4);
        Assert.True((lost.LineTo - before.LineTo).Length < 1e-4);
        Assert.Contains("measure: lost, box to something that is gone", _host.List());

        _host.Editor.Undo(_host.Session);
        Is(3, _host.Read());
        _host.Editor.Redo(_host.Session);
        Assert.True(_host.Read().IsToLost);

        // Something new to hold on to.
        _host.Do("""{"op": "create_box", "name": "third", "min": [9, 0, 0], "max": [10, 1, 1]}""");
        _host.Do("""{"op": "set_dimension", "dimension": "measure", "to": {"object": "third", "at": [9,0,0]}}""");
        Is(7, _host.Read());
    }

    [Fact]
    public void DeletedTogetherWithItsObject_NothingIsLeft()
    {
        _host.Box();
        _host.Measure(Corners("[0,0,0]", "[2,0,0]"));
        _host.Do("""{"op": "delete", "objects": ["box", "measure"]}""");
        Assert.Empty(_host.Level.Objects());
    }

    // ---------------------------------------------------------------------------------------------------------
    // Part of the level
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void ACopyOfBoth_MeasuresTheCopy()
    {
        _host.Box();
        _host.Measure(Corners("[0,0,0]", "[2,0,0]"));
        var made = _host.Do("""{"op": "duplicate", "objects": ["box", "measure"], "offset": [10, 0, 0]}""").Created;
        var copies = made.Select(created => _host.Level.Registry.TryGetEntity(created.Id, out var entity) ? entity : default).ToList();
        var copy = Assert.Single(copies, _host.Level.Registry.Has<Dimension>);
        var box = Assert.Single(copies, entity => _host.Level.KindOf(entity) == LevelObjectKind.Solid);
        _host.Level.Registry.TryGet<Dimension>(copy, out var dimension);
        Assert.Equal((_host.Level.IdOf(box), _host.Level.IdOf(box)), (dimension.From.Thing, dimension.To.Thing));
        var reading = _host.Dimensions.Read(_host.Level, dimension);
        Is(2, reading);
        Assert.Equal(10, Math.Min(reading.From.X, reading.To.X), 4);
    }

    [Fact]
    public void ItIsSavedWithTheLevel_AndIsInNoSizeOfIt()
    {
        _host.Box();
        _host.Measure(Corners("[0,0,0]", "[2,0,0]", """, "aside": [0, 0, -50]"""));
        _host.Do("""{"op": "create_guide", "name": "line", "at": [100, 0, 0], "along": [0, 1, 0]}""");
        Assert.Equal(new Vector3(2, 1, 3), _host.Level.Bounds()!.Value.Max);

        _host.Packet.GetSingleton<ILevelDocuments>().Save(_host.Level, "measure.level");
        var opened = _host.Packet.GetSingleton<ILevelDocuments>().Open("measure.level");
        opened.Registry.TryGet<Dimension>(Assert.Single(opened.FindByName("measure")), out var dimension);
        Assert.Equal(_host.Dimension(), dimension);
        opened.Registry.TryGet<Guide>(Assert.Single(opened.FindByName("line")), out var guide);
        Assert.False(guide.IsPlane);
    }

    // An end that holds on to no object names none in the file, and has to be read again.
    [Fact]
    public void WhatIsLost_AndWhatEndsInEmptySpace_IsSavedWithTheLevel()
    {
        _host.Box();
        _host.Do("""{"op": "create_box", "name": "other", "min": [5, 0, 0], "max": [6, 1, 3]}""");
        _host.Measure("""{"from": {"object": "box", "at": [2,0,0]}, "to": {"object": "other", "at": [5,0,0]}}""");
        _host.Do("""{"op": "create_dimension", "name": "free", "from": {"at": [0,0,9]}, "to": {"at": [4,0,9]}}""");
        _host.Do("""{"op": "delete", "objects": ["other"]}""");

        _host.Packet.GetSingleton<ILevelDocuments>().Save(_host.Level, "measure.level");
        var opened = _host.Packet.GetSingleton<ILevelDocuments>().Open("measure.level");
        foreach (var name in (string[])["measure", "free"])
        {
            _host.Level.Registry.TryGet<Dimension>(Assert.Single(_host.Level.FindByName(name)), out var before);
            opened.Registry.TryGet<Dimension>(Assert.Single(opened.FindByName(name)), out var after);
            Assert.Equal(before, after);
        }
    }

    // A box of 2 x 1 x 3 at 0, 5 and 10. From the corner of the first to the same corner of the last.
    private DimensionReading OverARow()
    {
        _host.Box();
        _host.Do("""{"op": "repeat", "objects": ["box"], "count": 3, "step": [5, 0, 0], "name": "row"}""");
        return _host.Measure($$"""{"from": {"object": "box", "corner": {{_host.Corner("box", 0, 0, 0)}} }, "to": {"object": "row", "at": [10, 0, 0]} }""");
    }

    private DimensionReading Now()
    {
        _host.Level.Registry.TryGet<Dimension>(_host.Find("measure"), out var dimension);
        return _host.Dimensions.Read(_host.Level, dimension);
    }

    [Fact]
    public void OnOneOfTheOthersOfARepeat_ItGoesWhereTheNumbersPutThat()
    {
        Is(10, OverARow());
        _host.Do("""{"op": "set_repeat", "object": "row", "step": [7, 0, 0]}""");
        Is(14, Now());
        _host.Do("""{"op": "translate", "objects": ["row"], "by": [0, 0, 4]}""");
        Is(14, Now());
        _host.Do("""{"op": "translate", "objects": ["box"], "by": [1, 0, 0]}""");
        Is(14, Now()); // All of them have moved.
        _host.Do("""{"op": "set_repeat", "object": "row", "count": 2}""");
        Assert.True(Now().IsToLost);
        _host.Do("""{"op": "set_repeat", "object": "row", "count": 5}""");
        Is(14, Now());
    }

    [Fact]
    public void ARepeatThatBecomesPlain_LetsGoOfItWhereItIs()
    {
        OverARow();
        _host.Do("""{"op": "make_plain", "objects": ["row"]}""");
        var now = Now();
        Assert.True(now.IsToLost);
        Assert.False(now.IsFromLost);
        Assert.Equal(10, now.To.X, 3);
    }

    [Fact]
    public void AcrossAMirror()
    {
        _host.Box();
        _host.Do("""{"op": "repeat", "objects": ["box"], "kind": "mirror", "at": [4, 0, 0], "axis": [1, 0, 0], "name": "pair"}""");
        Is(8, _host.Measure($$"""{"from": {"object": "box", "corner": {{_host.Corner("box", 0, 0, 0)}} }, "to": {"object": "pair", "at": [8, 0, 0]} }"""));
        _host.Do("""{"op": "set_repeat", "object": "pair", "at": [5, 0, 0]}""");
        Is(10, Now());
        _host.Do("""{"op": "translate", "objects": ["pair"], "by": [3, 0, 1]}""");
        Is(10, Now());
    }

    [Fact]
    public void AGuideCannotBeRepeated()
    {
        _host.Do("""{"op": "create_guide", "at": [0, 0, 0], "facing": [1, 0, 0], "name": "axis"}""");
        Assert.Equal("not_groupable", _host.Fail("""{"op": "repeat", "objects": ["axis"]}""").Code);
    }
}
