//
// KeepTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
using Fluint.Layer.Scripts;
using Fluint.Layer.VirtualFileSystem;
using Xunit;

namespace Fluint.Multiplayer.Tests;

/// <summary>Everybody plays for themselves. What one of them keeps is a step of theirs, and everybody has it.</summary>
public sealed class KeepTests : IDisposable
{
    private const string Row = """
        {"fluint_script":1,"beat":1}
        {"variable":"Made","type":"whole","of":"level"}
        {"name":"start","box":"start","then":"each"}
        {"name":"places","box":"points-along","set":{"points":[[0,0,30],[LAST,0,30]],"every":2}}
        {"name":"each","box":"for-each","from":{"list":"places"},"then":{"each":"post"}}
        {"name":"post","box":"make-block","from":{"at":"each.item"},"then":"count"}
        {"name":"count","box":"increase:Made"}
        """;

    private readonly World _world = new();

    private ILevelRunner Clock => _world.Modules.Packet.GetSingleton<ILevelRunner>();

    public void Dispose()
    {
        _world.Dispose();
    }

    private Player AnnWithBlocks(int count)
    {
        _world.Modules.Packet.GetSingleton<IVirtualFileSystem>().Write("scripts/row.script", System.Text.Encoding.UTF8.GetBytes(Row.Replace("LAST", $"{(count * 2) - 2}")));
        _world.Box(_world.HostSession, "site");
        _world.Must(_world.HostSession, """{"op":"add_script","objects":["site"],"script":"row"}""");
        return _world.Join("Ann");
    }

    private EditResult Keep(LevelSession session)
    {
        return _world.Do(session, KeepRequest.For(session.Document, _world.Modules.Packet.GetSingleton<ILevelScripts>()));
    }

    [Fact]
    public void WhatAGuestKeepsArrivesAsOneStepOfTheirs()
    {
        var ann = AnnWithBlocks(20);
        Clock.RunTo(ann.Level, 0.1);
        _world.Settle();
        Assert.Empty(_world.Level.FindByName("row"));
        var steps = ann.Session.History.Undo.Count;
        Assert.True(Keep(ann.Session) is { Ok: true });
        Clock.Stop(ann.Level);
        _world.Settle();
        _world.AssertSame();
        Assert.Equal(20, _world.Level.MembersOf(_world.Level.FindByName("row").Single()).Count());
        Assert.Equal("20", _world.Level.Values.ValueOf("Made"));
        Assert.Equal(steps + 1, ann.Session.History.Undo.Count);

        Assert.True(_world.Editor.Undo(ann.Session).Ok);
        _world.Settle();
        _world.AssertSame();
        Assert.Empty(_world.Level.FindByName("row"));
    }

    [Fact]
    public void TooMuchForOneStepIsSaidBeforeTheRunIsOver()
    {
        var ann = AnnWithBlocks(2500);
        Clock.RunTo(ann.Level, 0.1);
        var refused = Keep(ann.Session);
        Assert.Equal("too_many_objects", refused.Error!.Code);
        Assert.Contains("2500 of them new blocks", refused.Error.Message);
        Assert.Equal(MotionState.Paused, ann.Level.Motion.State);
        Assert.Equal(2500, ann.Level.Motion.Things.Count);
    }

    [Theory]
    [InlineData(2000, "")]
    [InlineData(9000, "post")]
    public void AlmostTooMuchArrives(int count, string prefab)
    {
        var folder = Directory.CreateTempSubdirectory("fluint-keep-");
        try
        {
            using var world = new World(project: folder.FullName);
            var modules = world.Modules.Packet;
            modules.GetSingleton<IVirtualFileSystem>().Write("scripts/row.script", System.Text.Encoding.UTF8.GetBytes(Row.Replace("LAST", $"{(count * 2) - 2}")
                .Replace("\"box\":\"make-block\"", prefab.Length > 0 ? "\"box\":\"place-prefab\",\"set\":{\"prefab\":\"prefabs/post.prefab\"}" : "\"box\":\"make-block\"")));
            world.Box(world.HostSession, "site");
            world.Box(world.HostSession, "leaf", 3);
            world.Must(world.HostSession, """{"op":"make_prefab","objects":["leaf"],"prefab":"post","name":"first"}""");
            world.Must(world.HostSession, """{"op":"add_script","objects":["site"],"script":"row"}""");
            var (ann, clock) = (world.Join("Ann"), modules.GetSingleton<ILevelRunner>());
            clock.RunTo(ann.Level, 0.1);
            var result = world.Do(ann.Session, KeepRequest.For(ann.Level, modules.GetSingleton<ILevelScripts>()));
            Assert.True(result.Ok, result.Error?.Message);
            clock.Stop(ann.Level);
            world.Settle();
            Assert.Empty(ann.Notices);
            world.AssertSame();
            Assert.Equal(count, world.Level.MembersOf(world.Level.FindByName("row").Single()).Count());
        }
        finally
        {
            folder.Delete(true);
        }
    }
}
