//
// LooseMarkTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
using Xunit;

namespace Fluint.Machines.Tests;

/// <summary>The mark is a component like any other: it is copied, saved, undone and goes with prefabs.</summary>
public class LooseMarkTests
{
    private static MachineHost Built()
    {
        var host = new MachineHost();
        host.Block("a", 0, 5);
        host.Block("b", 1, 5);
        host.Do("""[{"op": "group", "objects": ["a", "b"], "name": "g"}, {"op": "set_loose", "objects": ["g"], "apart": true}]""");
        return host;
    }

    private static string Marks(MachineHost host)
    {
        return string.Join(", ", host.Level.Objects().Where(host.Level.Registry.Has<Loose>)
            .Select(entity => host.Level.Registry.TryGet<Loose>(entity, out var mark) ? $"{host.Level.NameOf(entity)}{(mark.Apart ? " apart" : "")}" : "").Order(StringComparer.Ordinal));
    }

    private static int Things(MachineHost host)
    {
        return host.Loose.Inspect(host.Level).Things;
    }

    [Fact]
    public void ItIsUndoneAndDoneAgain()
    {
        using var host = Built();
        var (before, steps) = (host.State(), host.Session.History.Undo.Count);
        host.Do("""{"op": "set_loose", "objects": ["g"], "loose": false}""");
        Assert.Equal(("", 0), (Marks(host), Things(host)));
        Assert.Equal(steps + 1, host.Session.History.Undo.Count);
        Assert.True(host.Editor.Undo(host.Session).Ok);
        Assert.Equal((before, 2), (host.State(), Things(host)));
    }

    [Fact]
    public void ACopyIsLooseToo()
    {
        using var host = Built();
        host.Do("""{"op": "duplicate", "objects": ["g"], "offset": [0, 0, 3]}""");
        Assert.Equal(4, Things(host));
        host.Runner.RunTo(host.Level, 1);
        Assert.Equal(4, host.Motion.Parts.Count);
    }

    [Fact]
    public void ItIsSavedAtRest()
    {
        using var host = Built();
        var documents = host.Packet.GetSingleton<ILevelDocuments>();
        host.Runner.RunTo(host.Level, 0.5);
        documents.Save(host.Level, "levels/loose.level");
        var opened = documents.Open("levels/loose.level");
        Assert.Equal(MotionState.Stopped, opened.Motion.State);
        Assert.Equal(2, host.Loose.Inspect(opened).Things);
        Assert.Equal(host.Level.PoseOf(host.Find("a")), opened.PoseOf(opened.FindByName("a").Single()));
    }

    [Fact]
    public void TakenApartTheMembersStillFall()
    {
        using var host = Built();
        host.Do("""{"op": "ungroup", "groups": ["g"]}""");
        Assert.Equal(("a, b", 2), (Marks(host), Things(host)));
    }

    [Fact]
    public void APrefabKeepsIt()
    {
        using var host = Built();
        host.Do("""{"op": "make_prefab", "objects": ["g"], "prefab": "pair"}""");
        // One piece now, because a copy is one thing.
        Assert.Equal(("g", 1), (Marks(host), Things(host)));
        host.Do("""{"op": "place_copy", "prefab": "pair", "position": [0, 2, 5], "name": "second"}""");
        Assert.Equal(("g, second", 2), (Marks(host), Things(host)));
        host.Runner.RunTo(host.Level, 1);
        Assert.Equal(2 - 9.81 / 2, host.Shown("second").Position.Y, 0.02);
        host.Runner.Stop(host.Level);
        host.Do("""{"op": "detach_copy", "objects": ["second"]}""");
        Assert.Equal(("g, second", 2), (Marks(host), Things(host)));
    }

    [Fact]
    public void APrefabOfOnePiece_StaysOnePiece()
    {
        using var host = Built();
        host.Do("""[{"op": "set_loose", "objects": ["g"], "apart": false}, {"op": "make_prefab", "objects": ["g"], "prefab": "pair"}]""");
        Assert.Equal(("g", 1), (Marks(host), Things(host)));
        var prefab = host.Packet.GetSingleton<ILevelDocuments>().Open("prefabs/pair.prefab");
        Assert.Equal(1, host.Loose.Inspect(prefab).Things);
        Assert.Equal(["a", "b", "g"], prefab.Objects().Select(prefab.NameOf).Order());

        // Taken out of the prefab again it is as it was, and not a group in a group.
        host.Do("""{"op": "place_copy", "prefab": "pair", "position": [0, 2, 5], "name": "second"}""");
        host.Do("""{"op": "detach_copy", "objects": ["second"]}""");
        Assert.Equal(("g, second", 2), (Marks(host), Things(host)));
        Assert.Equal(["second.a", "second.b"], host.Level.MembersOf(host.Find("second")).Select(host.Level.NameOf).Order());

        // A copy that is not loose stands still, whatever its prefab says, but its parts fall as one piece when it is detached.
        host.Do("""[{"op": "place_copy", "prefab": "pair", "position": [0, 2, 9], "name": "third"}, {"op": "set_loose", "objects": ["third"], "loose": false}]""");
        Assert.Equal(2, Things(host));
        host.Do("""{"op": "detach_copy", "objects": ["third"]}""");
        Assert.Equal(3, Things(host));
    }

    [Fact]
    public void WhatHasAMarkOfItsOwnInALooseGroup_StaysAPieceOfItsOwnInThePrefab()
    {
        using var host = Built();
        host.Block("c", 2, 5);
        host.Do("""[{"op": "group", "objects": ["a", "b", "c"], "name": "all"}, {"op": "set_loose", "objects": ["c", "all"]}, {"op": "set_loose", "objects": ["g"], "loose": false}]""");
        Assert.Equal(2, Things(host));
        host.Do("""{"op": "make_prefab", "objects": ["all"], "prefab": "all"}""");
        Assert.Equal(2, host.Loose.Inspect(host.Packet.GetSingleton<ILevelDocuments>().Open("prefabs/all.prefab")).Things);
    }

    [Fact]
    public void TheNearestMarkCounts()
    {
        using var host = Built();
        host.Block("c", 2, 5);
        host.Do("""[{"op": "group", "objects": ["g", "c"], "name": "outer"}, {"op": "set_loose", "objects": ["outer"]}]""");
        // a and b fall apart, c is all that is left of the outer group.
        Assert.Equal(3, Things(host));
        Assert.Equal("not_a_group", host.Fail("""{"op": "set_loose", "objects": ["c"], "apart": true}""").Code);
    }

    [Fact]
    public void TheLevelCheckNamesWhatCannotFall()
    {
        using var host = Built();
        var rule = host.Packet.GetInstances<ILevelRule>().Single(rule => rule.Name == "loose");
        Assert.Empty(rule.Check(new LevelRuleContext(host.Level, new Dictionary<string, double?>())));
        // A part of a machine may be loose: then the machine feels its weight.
        host.Joint("hinge", "turn", "g", null, "\"at\": [0, 0, 0], \"axis\": [0, 0, 1]");
        Assert.Empty(rule.Check(new LevelRuleContext(host.Level, new Dictionary<string, double?>())));
        host.Do("""[{"op": "create_box", "name": "open", "min": [5, 0, 0], "max": [6, 1, 1]}, {"op": "delete_faces", "object": "open", "faces": ["up"]}, {"op": "set_loose", "objects": ["open"]}]""");
        Assert.Contains("it has no weight", Assert.Single(rule.Check(new LevelRuleContext(host.Level, new Dictionary<string, double?>()))).Message);
    }
}
