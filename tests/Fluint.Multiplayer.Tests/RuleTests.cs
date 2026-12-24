//
// RuleTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Xunit;

namespace Fluint.Multiplayer.Tests;

/// <summary>Who may do what, and who holds what.</summary>
public sealed class RuleTests
{
    private const string Move = """{"op":"translate","objects":["crate"],"by":[1,0,0]}""";

    [Fact]
    public void EverybodyStartsWithLooking()
    {
        using var world = new World();
        world.Box(world.HostSession, "crate");
        var player = new Player("Ann");
        world.Players.Add(player);
        world.Host.Welcome(player.AtHost, "Ann", world.Now);
        world.Settle();

        var error = world.Do(player.Level.OpenSession("Ann"), Move).Error;

        Assert.Equal("only_looking", error?.Code);
        Assert.Contains("Hana can allow", error?.Hint);
    }

    [Fact]
    public void AnAgentNeverMayMoreThanItsPerson()
    {
        using var world = new World();
        world.Box(world.HostSession, "crate");
        var ann = world.Join("Ann", LevelAccess.Look);
        Assert.Equal("only_looking", world.Do(ann.Agent, Move).Error?.Code);

        world.Host.Allow(ann.Number, LevelAccess.Build, false);
        world.Host.Allow(ann.Number, LevelAccess.Look, true);
        world.Settle();
        Assert.Equal("only_looking", world.Do(ann.Agent, Move).Error?.Code);
        Assert.True(world.Do(ann.Session, Move).Ok);
        world.Settle();
        world.AssertSame();
    }

    [Fact]
    public void WhatSomebodyDragsNobodyElseCanChange()
    {
        using var world = new World();
        world.Box(world.HostSession, "crate");
        var ann = world.Join("Ann");
        var ben = world.Join("Ben");
        world.Editor.Begin(ann.Session, "move", [World.Id(ann.Level, "crate")]);
        world.Settle();

        foreach (var other in new[] { ben.Session, ben.Agent, ann.Agent, world.HostSession })
        {
            var error = world.Do(other, Move).Error;
            Assert.Equal("held", error?.Code);
            Assert.Contains("crate is being moved by Ann.", error?.Message);
        }

        Assert.Contains("Ann", Assert.Throws<LevelEditException>(() => world.Editor.Begin(ben.Session, "move", [World.Id(ben.Level, "crate")])).Message);
        world.Editor.Commit(ann.Session);
        world.Settle();
        Assert.True(world.Do(ben.Session, Move).Ok);
        world.Settle();
        world.AssertSame();
    }

    [Fact]
    public void OfTwoWhoGrabAtTheSameMomentOneGetsIt()
    {
        using var world = new World();
        world.Box(world.HostSession, "crate");
        var ann = world.Join("Ann");
        var ben = world.Join("Ben");
        foreach (var player in new[] { ann, ben })
        {
            world.Editor.Begin(player.Session, "move", [World.Id(player.Level, "crate")]);
            world.Must(player.Session, Move);
        }

        world.Settle();

        var hold = Assert.Single(world.Host.Sharing.Holds.Values);
        var (winner, loser) = hold.Person == ann.Number ? (ann, ben) : (ben, ann);
        Assert.Contains(winner.Name, loser.Session.History.Transaction?.Refusal);
        Assert.Contains(loser.Notices, text => text.Contains(winner.Name));
        Assert.Equal(World.State(world.Level), World.State(loser.Level));
        Assert.Equal("refused", world.Do(loser.Session, Move).Error?.Code);
        world.Editor.Rollback(loser.Session, true);
        world.Editor.Commit(loser.Session);
        world.Editor.Commit(winner.Session);
        world.Settle();
        world.AssertSame();
        Assert.Empty(loser.Session.History.Undo);
    }

    [Fact]
    public void AHeldGroupHoldsWhatIsInItAndWhatWouldGoIn()
    {
        using var world = new World();
        world.Box(world.HostSession, "crate");
        world.Box(world.HostSession, "other", 5);
        world.Must(world.HostSession, """{"op":"group","objects":["crate"],"name":"pile"}""");
        var ann = world.Join("Ann");
        world.Editor.Begin(world.HostSession, "move", [World.Id(world.Level, "pile")]);
        world.Settle();

        Assert.Equal("held", world.Do(ann.Session, Move).Error?.Code);
        world.Editor.Commit(world.HostSession);
        world.Settle();
        Assert.True(world.Do(ann.Session, Move).Ok);
    }

    [Fact]
    public void AGuestWhoLeavesInTheMiddleOfADragLetsGo()
    {
        using var world = new World();
        world.Box(world.HostSession, "crate");
        var ann = world.Join("Ann");
        world.Editor.Begin(ann.Session, "move", [World.Id(ann.Level, "crate")]);
        world.Settle();
        Assert.Single(world.Host.Sharing.Holds);

        ann.AtHost.End("The other program is gone.");
        world.Host.Pump(world.Now);

        Assert.Empty(world.Host.Sharing.Holds);
        Assert.True(world.Do(world.HostSession, Move).Ok);
        Assert.Contains(world.Host.Sharing.Notices, notice => notice.Text.StartsWith("Ann left."));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnAgentThatForgetsToLetGoLosesTheHold(bool isAtHost)
    {
        using var world = new World();
        world.Box(world.HostSession, "crate");
        var ann = world.Join("Ann");
        var agent = isAtHost ? world.Level.OpenSession("bot", LevelUserKind.Agent) : ann.Agent;
        world.Editor.Begin(agent, "move", [World.Id(agent.Document, "crate")]);
        world.Must(agent, Move);
        world.Settle();
        Assert.Equal("held", world.Do(ann.Session, Move).Error?.Code);

        world.Now += Limits.AgentHoldSeconds * 1000;
        world.Settle();

        Assert.True(world.Do(ann.Session, """{"op":"set_material","objects":["crate"],"material":"brick"}""").Ok);
        Assert.Equal("refused", world.Do(agent, Move).Error?.Code);
        world.Editor.Commit(agent);
        world.Settle();
        world.AssertSame();
        Assert.Equal(1.5f, world.Level.PoseOf(world.Level.FindByName("crate").Single()).Position.X);

        // What it had done until then is still its own to undo.
        world.Editor.Undo(agent);
        world.Settle();
        world.AssertSame();
        Assert.Equal(0.5f, world.Level.PoseOf(world.Level.FindByName("crate").Single()).Position.X);
    }

    [Fact]
    public void APersonMayHoldAsLongAsTheyWant()
    {
        using var world = new World();
        world.Box(world.HostSession, "crate");
        var ann = world.Join("Ann");
        world.Editor.Begin(ann.Session, "move", [World.Id(ann.Level, "crate")]);
        world.Settle();
        world.Now += Limits.AgentHoldSeconds * 5000;
        world.Settle();
        Assert.Single(world.Host.Sharing.Holds);
    }

    [Fact]
    public void WhoClosesTheirSessionLetsGo()
    {
        using var world = new World();
        world.Box(world.HostSession, "crate");
        var ann = world.Join("Ann");
        world.Editor.Begin(ann.Session, "move", [World.Id(ann.Level, "crate")]);
        world.Settle();
        ann.Level.CloseSession(ann.Session);
        world.Settle();
        Assert.Empty(world.Host.Sharing.Holds);
        world.AssertSame();
    }

    [Fact]
    public void LosingTheRightToBuildEndsTheDrag()
    {
        using var world = new World();
        world.Box(world.HostSession, "crate");
        var ann = world.Join("Ann");
        world.Editor.Begin(ann.Session, "move", [World.Id(ann.Level, "crate")]);
        world.Settle();

        world.Host.Allow(ann.Number, LevelAccess.Look, false);
        world.Must(ann.Session, Move); // It has not arrived yet.
        Assert.Empty(world.Host.Sharing.Holds);
        world.Settle();

        Assert.Contains("lets you only look", ann.Session.History.Transaction?.Refusal);
        world.Editor.Commit(ann.Session);
        world.Settle();
        world.AssertSame();
    }

    [Fact]
    public void ARemovedPersonIsOutAndTheirLevelStaysAsAPicture()
    {
        using var world = new World();
        world.Box(world.HostSession, "crate");
        var ann = world.Join("Ann");
        world.Host.Remove(ann.Number);
        world.Settle();

        Assert.Equal(LevelSharingState.Ended, ann.Level.Sharing!.State);
        Assert.Contains("Hana removed you", ann.Level.Sharing.EndReason);
        Assert.Equal("not_connected", world.Do(ann.Session, Move).Error?.Code);
        Assert.False(ann.Level.Sharing.MaySave);
        Assert.Single(world.Host.Sharing.People);
    }

    [Fact]
    public void WorkThatWasNotConfirmedIsReported()
    {
        using var world = new World();
        world.Box(world.HostSession, "crate");
        var ann = world.Join("Ann");
        world.Must(ann.Session, Move);
        world.Box(ann.Session, "tower", 5);

        ann.Side.Pump(world.Now);
        ann.Side.Line.End("The connection was lost.");
        ann.Side.Pump(world.Now);

        Assert.Contains("translate (crate)", ann.Level.Sharing!.EndReason);
        Assert.Contains("tower", ann.Level.Sharing.EndReason);
        Assert.Single(ann.Level.FindByName("tower")); // Still to be seen.
    }

    [Fact]
    public void PeopleAreShownWithWhatTheySee()
    {
        using var world = new World();
        world.Box(world.HostSession, "crate");
        var ann = world.Join("Ann", LevelAccess.Look);
        var second = world.Join("Ann");
        var version = second.Level.Sharing!.Version;
        ann.Session.Selection = LevelSelection.Of(World.Id(ann.Level, "crate"));
        ann.Session.Cameras["1"] = new LevelCamera(new(1, 2, 3), new(0, 0, 0), 2);
        world.Settle();

        var seen = second.Level.Sharing.Find(ann.Number)!;
        Assert.Equal(World.Id(world.Level, "crate"), Assert.Single(seen.Presence.Selected));
        Assert.Equal(("top", 2f), (seen.Presence.View, seen.Presence.Camera.Zoom));
        Assert.True(second.Level.Sharing.Version > version);
        Assert.Equal(["Hana", "Ann", "Ann 2"], second.Level.Sharing.People.Select(person => person.Name));
        Assert.Equal(3, second.Level.Sharing.People.Select(person => person.Color).Distinct().Count());
        Assert.Equal("Ann's agent", seen.NameOf(true));

        // They see the direction of the view that was used last, whatever number it has over there.
        var map = ann.Map;
        map.Views["7"] = new MapViewInfo(LevelView.Perspective);
        map.ActiveView = "7";
        ann.Session.Cameras["7"] = new LevelCamera(new(4, 5, 6), new(0, 1, 0), 60) { View = LevelView.Perspective };
        world.Settle();
        seen = second.Level.Sharing.Find(ann.Number)!;
        Assert.Equal(("perspective", ann.Session.Cameras["7"]), (seen.Presence.View, seen.Presence.Camera));
        map.Views["9"] = new MapViewInfo(LevelView.Back);
        map.ActiveView = "9";
        ann.Session.Cameras["9"] = new LevelCamera(new(4, 5, 6), new(4, 5, 6), 0.5f);
        world.Settle();
        Assert.Equal("back", second.Level.Sharing.Find(ann.Number)!.Presence.View);

        version = second.Level.Sharing.Version;
        world.Settle();
        Assert.Equal(version, second.Level.Sharing.Version); // Nothing to draw again when nothing happens.
    }

    [Fact]
    public void PointersOfPeopleAndTheirAgentsArriveEverywhereAndGoWithThem()
    {
        using var world = new World();
        world.Box(world.HostSession, "crate");
        var ann = world.Join("Ann", LevelAccess.Look);
        var ben = world.Join("Ben");
        ann.Session.Work.PointAt(new(1, 2, 3), "stairs\u202e here?", LevelView.Top, World.Id(ann.Level, "crate"));
        world.HostSession.Work.PointAt(new(7, 0, 0));
        world.Must(ben.Agent, """{"op":"create_box","name":"b","min":[0,0,0],"max":[2,2,2]}""");
        world.Settle();

        foreach (var sharing in new[] { world.Level.Sharing!, ben.Level.Sharing! })
        {
            var pointer = sharing.WorkOf(ann.Number, false)!.Pointer!;
            Assert.Equal((new(1, 2, 3), LevelView.Top, "stairs here?", World.Id(world.Level, "crate")), (pointer.Position, pointer.View, pointer.Note, pointer.Object));
            Assert.InRange(LevelWork.Now - pointer.Time, 0, 10_000);
        }

        Assert.Equal(new(7, 0, 0), ann.Level.Sharing!.WorkOf(LevelSharing.HostNumber, false)!.Pointer!.Position);
        var agent = ann.Level.Sharing.WorkOf(ben.Number, true)!;
        Assert.Equal(new(1, 1, 1), agent.Pointer!.Position);
        Assert.Equal(World.Id(world.Level, "b"), Assert.Single(agent.Changed).Object);
        Assert.NotEmpty(world.Level.Sharing!.WorkOf(ben.Number, true)!.Changed);
        Assert.Null(ann.Level.Sharing.WorkOf(ann.Number, false)); // Nobody is somebody else to themselves.

        // News about others is no movement, and pointing at the same place again is one.
        var before = agent.Pointer;
        ann.Session.Work.PointAt(new(5, 0, 0));
        world.Settle();
        Assert.Same(before, agent.Pointer);
        ben.Agent.Work.PointAt(before.Position);
        world.Settle();
        Assert.NotSame(before, agent.Pointer);

        ben.AtHost.End("The connection was lost.");
        world.Players.Remove(ben);
        world.Settle();
        Assert.Null(world.Level.Sharing.WorkOf(ben.Number, true));
        Assert.Null(ann.Level.Sharing.WorkOf(ben.Number, true));
        ann.Side.Line.End("The connection was lost.");
        ann.Side.Pump(world.Now);
        Assert.Null(ann.Level.Sharing.WorkOf(LevelSharing.HostNumber, false));
        Assert.False(world.Level.Sharing.Holds.Count > 0);
    }

    [Fact]
    public void HoweverMuchSomebodyMovesOthersHearOfItTenTimesASecond()
    {
        using var world = new World();
        var ann = world.Join("Ann");
        var ben = world.Join("Ben");
        while (ben.AtHost.TryTake(out _))
        {
        }

        var messages = 0;
        for (var i = 0; i < 1000; i++)
        {
            // Ann's own program is limited as well, so this one is not hers.
            var look = new Look(WirePresence.Of(LevelPresence.None with { Pointer = new LevelPointer(new(i, 0, 0), LevelWork.Now) { Number = i } }), WirePresence.Of(LevelPresence.None));
            ann.AtHost.Receive(look.ToBytes());
            world.Host.Pump(world.Now++);
            while (ann.AtHost.TryTake(out _))
            {
            }

            while (ben.AtHost.TryTake(out _))
            {
                messages++;
            }
        }

        Assert.InRange(messages, 5, 12);
    }

    [Theory]
    [InlineData("  Ann\u202e\n ", "Ann")]
    [InlineData("Ann's agent", "Anns agent")]
    [InlineData("\t'\"", null)]
    public void NamesAreMadeSafe(string name, string? shown)
    {
        Assert.Equal(shown, PersonNames.Clean(name));
    }

    [Fact]
    public void ALevelThatIsNotSharedIsAsBefore()
    {
        using var host = new TestHost();
        var level = new LevelDocument();
        var session = level.OpenSession("me");
        Assert.True(host.Editor.ExecuteJson(session, """{"op":"create_box","name":"crate","min":[0,0,0],"max":[1,1,1]}""").Ok);
        host.Editor.Begin(session, "move", [level.IdOf(level.FindByName("crate").Single())]);
        Assert.Equal(0, session.History.Transaction!.Drag);
        Assert.True(host.Editor.ExecuteJson(level.OpenSession("you"), Move).Ok);
        host.Editor.Commit(session);
        Assert.Null(level.Sharing);
    }
}
