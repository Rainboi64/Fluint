//
// ConvergenceTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Multiplayer.Tests;

/// <summary>Whatever happens in which order: at the end everybody has the same level, to the last byte.</summary>
public sealed class ConvergenceTests
{
    // More of them for a night: FLUINT_TEST_SEEDS=1000 dotnet test
    public static TheoryData<int> Seeds => [.. Enumerable.Range(1, int.TryParse(Environment.GetEnvironmentVariable("FLUINT_TEST_SEEDS"), out var count) ? count : 20)];

    [Fact]
    public void ChangesFromEverybodyReachEverybody()
    {
        using var world = new World();
        world.Box(world.HostSession, "before");
        var ann = world.Join("Ann");
        var ben = world.Join("Ben");

        world.Box(world.HostSession, "h", 2);
        world.Box(ann.Session, "a", 4);
        world.Box(ben.Agent, "b", 6);
        Assert.Single(ann.Level.FindByName("a")); // Without waiting for anybody.
        world.Settle();

        world.AssertSame();
        Assert.Equal(4, world.Level.Objects().Count);
        Assert.Equal(ann.Level.Registry.PeerId, World.Id(world.Level, "a").Peer);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomWorkWithRandomDelaysEndsTheSame(int seed)
    {
        var random = new Random(seed);
        using var world = new World();
        for (var i = 0; i < 4; i++)
        {
            world.Box(world.HostSession, $"box-{i}", i * 2);
        }

        var players = new[] { world.Join("Ann"), world.Join("Ben"), world.Join("Cem") };
        var users = players.SelectMany(player => new[] { player.Session, player.Agent }).Append(world.HostSession)
            .Append(world.Level.OpenSession("host-bot", LevelUserKind.Agent)).ToArray();
        for (var step = 0; step < 2500; step++)
        {
            world.Now += random.Next(30);
            switch (random.Next(10))
            {
                case 0 when random.Next(30) == 0:
                    players[random.Next(players.Length)].AtHost.FallBehind();
                    break;
                case < 4:
                    Work(world, users[random.Next(users.Length)], random);
                    break;
                case 4:
                    world.Host.Pump(world.Now);
                    break;
                case 5 when random.Next(12) == 0:
                    var someone = players[random.Next(players.Length)];
                    world.Host.Allow(someone.Number, LevelAccess.Look, random.Next(2) == 0);
                    break;
                case 5:
                    foreach (var player in players)
                    {
                        world.Host.Allow(player.Number, LevelAccess.Build, false);
                        world.Host.Allow(player.Number, LevelAccess.Build, true);
                    }

                    break;
                default:
                    var one = players[random.Next(players.Length)];
                    one.Deliver(random.Next(4), random.Next(4));
                    one.Side.Pump(world.Now);
                    break;
            }
        }

        foreach (var user in users)
        {
            if (user.History.Transaction != null)
            {
                world.Editor.Commit(user);
            }
        }

        world.Settle();
        world.AssertSame();
        var accepted = world.Host.Sequence;
        var refused = players.Sum(player => player.Notices.Count(text => text.Contains("was taken back") || text.Contains("was stopped")));
        Assert.True(accepted > 250, $"Only {accepted} changes.");
        Assert.True(refused > 5, $"Only {refused} refusals.");
        Assert.Empty(world.Host.Sharing.Holds);
        Assert.All(players, player => Assert.Empty(player.Level.Sharing!.Holds));

        // And everybody who may build can still take back what is theirs.
        foreach (var player in players)
        {
            world.Host.Allow(player.Number, LevelAccess.Build, false);
            world.Host.Allow(player.Number, LevelAccess.Build, true);
        }

        world.Settle();
        foreach (var user in users)
        {
            while (user.History.Undo.Count > 0)
            {
                world.Editor.Undo(user);
            }
        }

        world.Settle();
        world.AssertSame();
    }

    [Fact]
    public void FirstOneWinsAndTheOtherIsTold()
    {
        using var world = new World();
        world.Box(world.HostSession, "crate");
        var ann = world.Join("Ann");
        var ben = world.Join("Ben");

        world.Must(ann.Session, """{"op":"translate","objects":["crate"],"by":[1,0,0]}""");
        world.Must(ben.Session, """{"op":"translate","objects":["crate"],"by":[0,0,5]}""");
        world.Settle();

        world.AssertSame();
        Assert.Contains(ben.Notices, text => text.Contains("Ann changed crate at the same moment"));
        Assert.DoesNotContain(ann.Notices, text => text.Contains("taken back"));
        Assert.Empty(ben.Session.History.Undo);
        Assert.Single(ann.Session.History.Undo);
    }

    [Fact]
    public void OutlinesAreTheSameForEverybody()
    {
        // What two people do with the block tool: a wedge-shaped hole in one's slab, while the other builds a star beside it.
        using var world = new World();
        world.Must(world.HostSession, """{"op":"create_box","name":"slab","min":[-4,0,-4],"max":[4,1,4]}""");
        var ann = world.Join("Ann");
        var ben = world.Join("Ben");
        world.Must(ann.Session, """{"op":"subtract","objects":["slab"],"points":[[0,1,0],[2,1,0],[2,1,1],[1,1,1],[1,1,2.33],[0,1,2]],"by":[0,-1.01,0]}""");
        world.Must(ben.Session, """{"op":"create_prism","name":"star","points":[[6,0,0],[7,0,0.4],[8,0,0],[7.6,0,1],[8,0,2],[7,0,1.6],[6,0,2],[6.4,0,1]],"by":[0,2.7,0.3]}""");
        world.Settle();
        world.AssertSame();
        Assert.Equal(2, world.Level.Objects().Count);
        Assert.Empty(ann.Notices);
        world.Editor.Undo(ann.Session);
        world.Settle();
        world.AssertSame();
    }

    [Fact]
    public void DifferentThingsAboutOneObjectDoNotGetInEachOthersWay()
    {
        using var world = new World();
        world.Box(world.HostSession, "crate");
        var ann = world.Join("Ann");
        var ben = world.Join("Ben");

        world.Must(ann.Session, """{"op":"translate","objects":["crate"],"by":[1,0,0]}""");
        world.Must(ben.Session, """{"op":"set_material","objects":["crate"],"material":"brick"}""");
        world.Settle();

        world.AssertSame();
        Assert.Equal(1.5f, world.Level.PoseOf(world.Level.FindByName("crate").Single()).Position.X);
    }

    [Fact]
    public void UndoNeverOverwritesALaterChangeOfSomebodyElse()
    {
        using var world = new World();
        world.Box(world.HostSession, "crate");
        var ann = world.Join("Ann");
        var ben = world.Join("Ben");
        world.Must(ann.Session, """{"op":"translate","objects":["crate"],"by":[1,0,0]}""");
        world.Settle();
        world.Must(ben.Session, """{"op":"translate","objects":["crate"],"by":[1,0,0]}""");
        world.Settle();

        var undone = world.Editor.Undo(ann.Session);
        world.Settle();

        Assert.Contains(undone.Warnings, text => text.Contains("Ben changed it after you"));
        Assert.Equal(2.5f, world.Level.PoseOf(world.Level.FindByName("crate").Single()).Position.X);
        world.AssertSame();
    }

    [Fact]
    public void UndoThatCrossesALaterChangeOnTheWayIsRefused()
    {
        using var world = new World();
        world.Box(world.HostSession, "crate");
        var ann = world.Join("Ann");
        world.Must(ann.Session, """{"op":"translate","objects":["crate"],"by":[1,0,0]}""");
        world.Settle();

        world.Must(world.HostSession, """{"op":"translate","objects":["crate"],"by":[1,0,0]}""");
        world.Host.Pump(world.Now);
        world.Editor.Undo(ann.Session); // She cannot know yet.
        Assert.Empty(ann.Session.History.Undo);
        world.Settle();

        Assert.Equal(2.5f, world.Level.PoseOf(world.Level.FindByName("crate").Single()).Position.X);
        Assert.Single(ann.Session.History.Undo);
        Assert.Empty(ann.Session.History.Redo);
        world.AssertSame();
    }

    [Fact]
    public void WhatWasUndoneBeforeItWasRefusedDoesNotComeBackIntoTheHistory()
    {
        using var world = new World();
        world.Box(world.HostSession, "crate");
        var ann = world.Join("Ann");
        world.Must(world.HostSession, """{"op":"translate","objects":["crate"],"by":[0,0,3]}""");
        world.Host.Pump(world.Now);

        world.Must(ann.Session, """{"op":"translate","objects":["crate"],"by":[1,0,0]}""");
        world.Editor.Undo(ann.Session);
        world.Settle();

        world.AssertSame();
        Assert.Empty(ann.Session.History.Undo);
        Assert.Empty(ann.Session.History.Redo);
    }

    [Fact]
    public void ADeletedObjectComesBackWithUndoUnderItsOldId()
    {
        using var world = new World();
        world.Box(world.HostSession, "crate");
        var id = World.Id(world.Level, "crate");
        var ann = world.Join("Ann");
        world.Must(ann.Session, """{"op":"delete","objects":["crate"]}""");
        world.Settle();
        Assert.Empty(world.Level.Objects());

        world.Editor.Undo(ann.Session);
        world.Settle();

        Assert.Equal(id, World.Id(world.Level, "crate"));
        world.AssertSame();
    }

    [Fact]
    public void NegativeZeroIsNotZero()
    {
        using var world = new World();
        world.Box(world.HostSession, "crate");
        var ann = world.Join("Ann");
        foreach (var session in new[] { ann.Session, world.HostSession })
        {
            foreach (var zero in new[] { -0f, 0f })
            {
                world.Editor.Edit(session, "zero", context =>
                {
                    var entity = context.Document.FindByName("crate").Single();
                    context.Document.Registry.Set(entity, new Pose(new Vector3(0, zero, 0), Quaternion.Identity));
                });
                world.Settle();
                world.AssertSame();
            }
        }
    }

    [Fact]
    public void ComponentsNobodyKnowsTravelAsTheyAre()
    {
        using var world = new World();
        world.Box(world.HostSession, "crate");
        var entity = world.Level.FindByName("crate").Single();
        world.Level.Registry.Set(entity, new UnknownComponents(PropertyMap.Empty.With("future.glow", "{ \"a\" : [1.0,  2] }")));
        var ann = world.Join("Ann");
        world.AssertSame();

        world.Must(ann.Session, """{"op":"delete","objects":["crate"]}""");
        world.Settle();
        Assert.Empty(world.Level.Objects());
        world.Editor.Undo(ann.Session);
        world.Settle();

        world.AssertSame();
        Assert.Contains("{ \"a\" : [1.0,  2] }", World.State(world.Level));
    }

    [Fact]
    public void SomebodyWhoFellBehindGetsANewCopyAndKeepsTheirOwnWork()
    {
        using var world = new World();
        world.Box(world.HostSession, "crate");
        var ann = world.Join("Ann");
        var ben = world.Join("Ben");
        for (var i = 0; i < Limits.BehindMessages + 50; i++)
        {
            world.Must(world.HostSession, """{"op":"translate","objects":["crate"],"by":[1,0,0]}""");
            world.Host.Pump(world.Now);
            if (i % 100 == 0)
            {
                ben.Deliver(int.MaxValue, int.MaxValue);
                ben.Side.Pump(world.Now);
            }
        }

        world.Box(ann.Session, "mine", 5);
        world.Settle();

        world.AssertSame();
        Assert.Single(world.Level.FindByName("mine"));
    }

    [Fact]
    public void ADragIsSentWhileItHappensAndIsOneStepToUndo()
    {
        using var world = new World();
        world.Box(world.HostSession, "crate");
        var ann = world.Join("Ann");
        world.Editor.Begin(ann.Session, "move", [World.Id(ann.Level, "crate")]);
        for (var i = 1; i <= 10; i++)
        {
            world.Editor.Rollback(ann.Session, true);
            world.Must(ann.Session, $$"""{"op":"translate","objects":["crate"],"by":[{{i}},0,0]}""");
            if (i == 5)
            {
                world.Settle();
                Assert.Equal(5.5f, world.Level.PoseOf(world.Level.FindByName("crate").Single()).Position.X);
            }
        }

        world.Editor.Commit(ann.Session);
        world.Settle();
        world.AssertSame();
        Assert.Equal(10.5f, world.Level.PoseOf(world.Level.FindByName("crate").Single()).Position.X);

        world.Editor.Undo(ann.Session);
        world.Settle();
        world.AssertSame();
        Assert.Equal(0.5f, world.Level.PoseOf(world.Level.FindByName("crate").Single()).Position.X);
    }

    private static void Work(World world, LevelSession session, Random random)
    {
        var level = session.Document;
        var names = level.Objects().Select(level.NameOf).Distinct().ToList();
        var any = names.Count == 0 ? "none" : names[random.Next(names.Count)];
        var other = names.Count == 0 ? "none" : names[random.Next(names.Count)];
        if (session.History.Transaction != null)
        {
            switch (random.Next(6))
            {
                case 0:
                    world.Editor.Commit(session);
                    return;
                case 1:
                    world.Editor.Rollback(session);
                    return;
                default:
                    world.Editor.Rollback(session, true);
                    Try(() => world.Do(session, $$"""{"op":"translate","objects":["@selection"],"by":[{{random.Next(9)}},0,{{random.Next(9)}}]}"""));
                    return;
            }
        }

        switch (random.Next(12))
        {
            case 0:
                Try(() => world.Do(session, $$"""{"op":"create_box","min":[{{random.Next(9)}},0,0],"max":[10,1,1]}"""));
                break;
            case 1:
                Try(() => world.Do(session, $$"""{"op":"delete","objects":["{{any}}"]}"""));
                break;
            case 2:
                Try(() => world.Do(session, $$"""{"op":"set_material","objects":["{{any}}"],"material":"m{{random.Next(3)}}"}"""));
                break;
            case 3:
                Try(() => world.Do(session, $$"""{"op":"group","objects":["{{any}}","{{other}}"],"name":"g{{random.Next(1000)}}"}"""));
                break;
            case 4:
                Try(() => world.Do(session, $$"""{"op":"duplicate","objects":["{{any}}"],"offset":[1,0,0]}"""));
                break;
            case 5:
            case 6:
                Try(() => world.Editor.Undo(session));
                break;
            case 7:
                Try(() => world.Editor.Redo(session));
                break;
            case 8:
            case 9:
                var ids = level.FindByName(any).Select(level.IdOf).ToList();
                session.Selection = LevelSelection.Of(ids);
                Try(() => world.Editor.Begin(session, "move", ids));
                break;
            default:
                Try(() => world.Do(session, $$"""{"op":"translate","objects":["{{any}}"],"by":[{{random.Next(1, 9)}},0,0]}"""));
                break;
        }
    }

    // Many of these cannot work, such as undoing nothing. That is part of the test.
    private static void Try(Action action)
    {
        try
        {
            action();
        }
        catch (LevelEditException)
        {
        }
    }
}
