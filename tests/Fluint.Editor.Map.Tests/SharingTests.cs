//
// SharingTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>What a shared level changes for the person who drags. Who shares it does not matter here.</summary>
public sealed class SharingTests
{
    private static Vector3 V(float x, float y, float z)
    {
        return new Vector3(x, y, z);
    }

    private static LevelSharing Share(MapDriver map)
    {
        var sharing = new LevelSharing(LevelSharingState.Joined, 2);
        sharing.SetPeople(
        [
            new LevelPerson { Number = 1, Name = "Hana", Color = "#ffffff", Access = LevelAccess.Build, AgentAccess = LevelAccess.Build },
            new LevelPerson { Number = 2, Name = "Me", Color = "#000000", Access = LevelAccess.Build }
        ], false);
        map.Document.Sharing = sharing;
        return sharing;
    }

    private static MapDriver WithSelectedBox()
    {
        var map = new MapDriver();
        map.Box("a", V(0, 0, 0), V(1, 1, 1));
        map.Press(Key.LeftSuper, Key.A);
        return map;
    }

    [Fact]
    public void TheSelectionIsHeldFromTheFirstMovementUntilTheButtonIsReleased()
    {
        using var map = WithSelectedBox();
        var sharing = Share(map);
        map.Click(LevelView.Top, V(0.5f, 0, 0.5f));
        Assert.Empty(sharing.Outbox); // Selecting does not hold.

        map.Hold(map.On(LevelView.Top, V(0.5f, 0, 0.5f)), map.On(LevelView.Top, V(2.5f, 0, 0.5f)));
        var hold = Assert.Single(sharing.Holds.Values);
        Assert.Equal((map.Session, 2), (hold.Session, hold.Person));
        Assert.True(sharing.Outbox.Count(edit => edit.Kind == LevelSharedEditKind.Change) > 3); // Others see it move.

        map.Input.Release(MouseButton.Left);
        map.Frame();
        Assert.Empty(sharing.Holds);
        Assert.Equal(LevelSharedEditKind.DragBegun, sharing.Outbox[0].Kind);
        Assert.Equal(LevelSharedEditKind.DragEnded, sharing.Outbox[^1].Kind);
    }

    [Fact]
    public void WhatSomebodyElseHoldsStaysAndTheStatusBarNamesThem()
    {
        using var map = WithSelectedBox();
        var before = map.Bounds("a");
        var sharing = Share(map);
        sharing.Hold(new LevelHold(map.Document.IdOf(map.Document.FindByName("a").Single()), 1, true, 5));

        map.Drag(LevelView.Top, V(0.5f, 0, 0.5f), V(2.5f, 0, 0.5f));
        Assert.Contains("a is being moved by Hana's agent.", map.Map.Message.Text);
        map.Press(Key.G);
        Assert.False(map.Map.Transform.IsRunning);

        MapDriver.Near(before, map.Bounds("a"));
        Assert.Null(map.Session.History.Transaction);
        Assert.Empty(sharing.Outbox);
    }

    [Fact]
    public void ARefusalInTheMiddleOfADragIsShownAndTheToolGoesOn()
    {
        using var map = WithSelectedBox();
        var sharing = Share(map);
        map.Hold(map.On(LevelView.Top, V(0.5f, 0, 0.5f)), map.On(LevelView.Top, V(2.5f, 0, 0.5f)));

        // This is what the multiplayer module does when the host says no.
        map.Session.History.Transaction!.Refusal = "Hana lets you only look.";
        map.Session.History.Transaction.Changes.Clear();
        sharing.Tell("\"move\" was taken back: Hana lets you only look.", map.Session);
        map.Input.MouseLocation += new Vector2(20, 0);
        map.Frame(2);
        Assert.Contains("Hana lets you only look", map.Map.Message.Text);
        map.Input.Release(MouseButton.Left);
        map.Frame(2);

        Assert.Null(map.Session.History.Transaction);
        Assert.Equal(["create_box"], map.Session.History.Undo.Select(step => step.Label));
        map.Document.Sharing = null;
        map.Press(Key.G);
        Assert.True(map.Map.Transform.IsRunning);
    }
}
