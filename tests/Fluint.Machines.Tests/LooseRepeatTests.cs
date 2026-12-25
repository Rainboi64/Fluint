//
// LooseRepeatTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Machines.Tests;

/// <summary>A repeat falls as one piece when it is loose, and each of its copies by itself when what it repeats is.</summary>
public sealed class LooseRepeatTests : IDisposable
{
    private readonly MachineHost _host = new();

    /// <summary>A floor, and a box of one metre that is 2 m above it, in a row of four.</summary>
    public LooseRepeatTests()
    {
        _host.Do("""
            [{"op": "create_box", "name": "floor", "min": [-20, -1, -20], "max": [20, 0, 20]}, {"op": "create_box", "name": "a", "min": [0, 2, 0], "max": [1, 3, 1]},
             {"op": "repeat", "objects": ["a"], "count": 4, "step": [3, 0, 0], "name": "row"}]
            """);
    }

    public void Dispose()
    {
        _host.Dispose();
    }

    private LevelBounds Others => _host.Level.Repeats.Of(_host.Find("row"))!.Bounds!.Value;

    private MovingPart[] Parts => [.. _host.Motion.Parts.Where(part => part.IsLoose)];

    [Fact]
    public void WhenWhatItRepeatsIsLoose_EachFallsByItself()
    {
        _host.Do("""{"op": "create_box", "name": "table", "min": [5, 0, -1], "max": [8, 1, 2]}""");
        _host.Do("""{"op": "set_loose", "objects": ["a"]}""");
        _host.Runner.RunTo(_host.Level, 3);
        Assert.Equal(4, Parts.Length);
        Assert.Equal(4, _host.Loose.Inspect(_host.Level).Things);
        var row = _host.Find("row");
        Assert.Null(_host.Motion.PartOf(row));
        // The third of them has fallen on the table.
        Assert.Equal([-2, -1, -2], Enumerable.Range(0, 3).Select(i => (int)Math.Round(_host.Motion.PartOfCopy(row, i)!.Motion.Moved(new Double3(0, 0, 0)).Y)));
        Assert.All(Parts, part => Assert.True(part.IsAsleep));
    }

    [Fact]
    public void OneOfThemIsHeldAndThrown_AndTheOthersStay()
    {
        _host.Do("""{"op": "set_loose", "objects": ["a"]}""");
        _host.Runner.RunTo(_host.Level, 2);
        var row = _host.Find("row");
        var part = _host.Motion.PartOfCopy(row, 1)!; // The third box, which lies at 6 to 7.
        var others = Parts.Where(one => one != part).Select(one => one.Middle).ToList();
        var (what, middle) = (LevelMotion.MoverOf(part)!.Value, part.Middle.ToVector3());
        for (var i = 1; i <= 60; i++)
        {
            Assert.True(_host.Hand.Hold(_host.Level, what, middle, middle + new Vector3(0, 2, 0)));
            _host.Runner.RunTo(_host.Level, 2 + i / 60.0);
        }

        Assert.Equal(middle.Y + 2, part.Middle.Y, 0.05);
        _host.Hand.LetGo(_host.Level, new Vector3(0, 1, 6));
        _host.Runner.RunTo(_host.Level, _host.Motion.Time + LevelMotion.TimeStep);
        Assert.Equal(6, part.Speed.Z, 0.05);
        Assert.Equal(others, Parts.Where(one => one != part).Select(one => one.Middle));
    }

    [Fact]
    public void KeptItIsWhereItLies_AndNoRepeatAnyMore()
    {
        _host.Do("""{"op": "create_box", "name": "table", "min": [5, 0, -1], "max": [8, 1, 2]}""");
        _host.Do("""{"op": "set_loose", "objects": ["a"]}""");
        _host.Runner.RunTo(_host.Level, 3);
        _host.Do("""{"op": "keep_things"}""");
        var group = _host.Find("row");
        Assert.False(_host.Level.Registry.Has<Repeat>(group));
        var blocks = _host.Level.MembersOf(group).ToList();
        Assert.Equal(4, blocks.Count);
        Assert.Equal([0f, 0f, 0f, 1f], blocks.Select(block => MathF.Round(_host.Level.BoundsOf(block)!.Value.Min.Y, 1)).Order());
        Assert.All(blocks, block => Assert.True(_host.Level.Registry.Has<Loose>(block)));
        Assert.Equal([0f, 3f, 6f, 9f], blocks.Select(block => MathF.Round(_host.Level.BoundsOf(block)!.Value.Min.X, 1) + 0f).Order());
    }

    [Fact]
    public void TheWholeFallsAsOnePiece_AndStaysARepeat()
    {
        _host.Do("""{"op": "set_loose", "objects": ["row"]}""");
        _host.Runner.RunTo(_host.Level, 3);
        Assert.Single(Parts);
        _host.Do("""{"op": "keep_things"}""");
        Assert.True(_host.Level.Registry.Has<Repeat>(_host.Find("row")));
        Assert.Equal(0, _host.Level.BoundsOf(_host.Find("a"))!.Value.Min.Y, 0.02f);
        Assert.Equal(0, Others.Min.Y, 0.02f);
        Assert.Equal(10, Others.Max.X, 0.02f);
    }

    [Fact]
    public void FallingApart_EachFallsByItself()
    {
        _host.Do("""{"op": "set_loose", "objects": ["row"], "apart": true}""");
        _host.Runner.RunTo(_host.Level, 1);
        Assert.Equal(4, Parts.Length);
    }

    [Fact]
    public void WhenOnlyAPartIsLoose_ItSaysSo_AndTheOthersStandStill()
    {
        _host.Do("""[{"op": "create_box", "name": "b", "min": [0, 5, 0], "max": [1, 6, 1]}, {"op": "group", "objects": ["a", "b"], "name": "pair"}, {"op": "repeat", "objects": ["pair"], "count": 2, "step": [0, 0, 5], "name": "pairs"}, {"op": "set_loose", "objects": ["b"]}]""");
        Assert.Contains(_host.Loose.Inspect(_host.Level).Problems, problem => problem.Code == "partly_loose_repeat");
        _host.Runner.RunTo(_host.Level, 1);
        Assert.Single(Parts);
    }

    [Fact]
    public void AMirroredOneFallsToo()
    {
        _host.Do("""[{"op": "create_wedge", "name": "w", "min": [0, 1, 5], "max": [1, 2, 7]}, {"op": "set_loose", "objects": ["w"]}, {"op": "repeat", "objects": ["w"], "kind": "mirror", "at": [-1, 0, 0], "axis": [1, 0, 0], "name": "two"}]""");
        _host.Runner.RunTo(_host.Level, 2);
        _host.Do("""{"op": "keep_things"}""");
        var blocks = _host.Level.MembersOf(_host.Find("two")).Select(block => _host.Level.BoundsOf(block)!.Value).OrderBy(box => box.Min.X).ToList();
        Assert.Equal(2, blocks.Count);
        Assert.Equal((-3f, 0f), (MathF.Round(blocks[0].Min.X, 1), MathF.Round(blocks[0].Min.Y, 1)));
    }
}
