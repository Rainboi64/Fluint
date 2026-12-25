//
// PasteTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>Copy, cut and paste with the clipboard, inside of a level and from one to another.</summary>
public sealed class PasteTests : IDisposable
{
    private readonly MapDriver _map = new();
    private string _clipboard = "";

    public PasteTests()
    {
        Connect(_map);
        _map.Box("post", new(0, 0, 0), new(1, 2, 1));
        _map.Box("beam", new(1, 2, 0), new(4, 3, 1));
        _map.Frame();
    }

    public void Dispose()
    {
        _map.Dispose();
    }

    private void Connect(MapDriver map)
    {
        (map.Map.ReadClipboard, map.Map.WriteClipboard) = (() => _clipboard, text => _clipboard = text);
    }

    private static void Do(MapDriver map, string json)
    {
        var result = map.Host.Editor.ExecuteJson(map.Session, json);
        Assert.True(result.Ok, result.Error?.Message);
    }

    private static void Choose(MapDriver map, params string[] names)
    {
        map.Session.Selection = LevelSelection.Of(names.Select(name => map.Document.IdOf(map.Document.FindByName(name)[0])));
        map.Frame();
    }

    private static string[] Names(MapDriver map)
    {
        return [.. map.Document.Objects().Select(map.Document.NameOf).Order(StringComparer.Ordinal)];
    }

    private static Vector3 At(MapDriver map, string name)
    {
        return map.Document.PoseOf(map.Document.FindByName(name)[0]).Position;
    }

    [Fact]
    public void EveryPasteIsAStepFurther_AndIsChosen()
    {
        Choose(_map, "post");
        _map.Press(Key.LeftControl, Key.C);
        Assert.StartsWith("{\"fluint_level\"", _clipboard);
        _map.Press(Key.LeftControl, Key.V);
        _map.Press(Key.LeftControl, Key.V);
        Assert.Equal(["beam", "post", "post-1", "post-2"], Names(_map));
        Assert.Equal(["post-2"], _map.Selected());
        var step = At(_map, "post-1") - At(_map, "post");
        Assert.NotEqual(Vector3.Zero, step);
        Assert.Equal(At(_map, "post") + step * 2, At(_map, "post-2"));
        _map.Press(Key.LeftControl, Key.Z);
        Assert.Equal(["beam", "post", "post-1"], Names(_map));
    }

    [Fact]
    public void WhatWasCutOut_ComesBackWhereItWas()
    {
        var before = At(_map, "post");
        Choose(_map, "post");
        _map.Press(Key.LeftControl, Key.X);
        Assert.Equal(["beam"], Names(_map));
        _map.Press(Key.LeftControl, Key.V);
        Assert.Equal(["beam", "post"], Names(_map));
        Assert.Equal(before, At(_map, "post"));
    }

    [Fact]
    public void AGroupGoesIntoAnotherLevel_InItsPlace_WithItsJointsOnTheCopies()
    {
        Do(_map, """[{"op":"set_loose","objects":["beam"]},{"op":"create_joint","kind":"hinge","part":"beam","on":"post","name":"hinge","at":[1,2,0.5],"axis":[0,0,1]},{"op":"group","objects":["post","beam","hinge"],"name":"gate"}]""");
        Choose(_map, "gate");
        _map.Map.Actions.Copy();

        using var other = new MapDriver();
        Connect(other);
        other.Box("post", new(8, 0, 0), new(9, 1, 1));
        other.Frame();
        other.Map.Actions.Paste();
        Assert.False(other.Map.Message.IsProblem, other.Map.Message.Text);
        var gate = other.Document.FindByName("gate")[0];
        Assert.Equal(3, other.Document.AllMembersOf(gate).Count);
        Assert.Equal(["gate"], other.Selected());
        Assert.Equal(At(_map, "beam"), At(other, "beam"));
        Assert.True(other.Document.Registry.TryGet<Joint>(other.Document.FindByName("hinge")[0], out var joint));
        Assert.Equal(other.Document.IdOf(other.Document.FindByName("beam")[0]), joint.Part);
        Assert.True(other.Document.Registry.TryGetEntity(joint.On, out var on));
        Assert.Contains(on, other.Document.AllMembersOf(gate));
    }

    [Fact]
    public void AJointWithoutWhatItIsOn_IsLeftOut()
    {
        Do(_map, """[{"op":"set_loose","objects":["beam"]},{"op":"create_joint","kind":"hinge","part":"beam","on":"post","name":"hinge","at":[1,2,0.5],"axis":[0,0,1]}]""");
        Choose(_map, "beam", "hinge");
        _map.Map.Actions.Copy();
        using var other = new MapDriver();
        Connect(other);
        other.Map.Actions.Paste();
        Assert.Equal(["beam"], Names(other));
    }

    [Fact]
    public void OtherTextOnTheClipboard_SaysSo_AndDamagedObjectsChangeNothing()
    {
        _clipboard = "a letter to somebody";
        _map.Map.Actions.Paste();
        Assert.True(_map.Map.Message.IsProblem);
        _clipboard = "{\"fluint_level\":1}\n{broken";
        _map.Map.Actions.Paste();
        Assert.True(_map.Map.Message.IsProblem);
        _clipboard = "";
        _map.Map.Actions.Paste();
        Assert.Equal(["beam", "post"], Names(_map));
    }
}
