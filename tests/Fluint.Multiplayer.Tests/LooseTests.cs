//
// LooseTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
using Xunit;

namespace Fluint.Multiplayer.Tests;

/// <summary>What is loose is known to everybody in a shared level.</summary>
public sealed class LooseTests : IDisposable
{
    private readonly World _world = new();

    public void Dispose()
    {
        _world.Dispose();
    }

    [Fact]
    public void TheMarkIsSharedAndUndone()
    {
        _world.Box(_world.HostSession, "stone");
        var ann = _world.Join("Ann");
        _world.Must(ann.Session, """{"op":"set_loose","objects":["stone"]}""");
        _world.Settle();
        Assert.True(_world.Level.Registry.Has<Loose>(_world.Level.FindByName("stone").Single()));
        _world.AssertSame();

        _world.Must(_world.HostSession, """[{"op":"group","objects":["stone"],"name":"heap"},{"op":"set_loose","objects":["heap"],"apart":true}]""");
        _world.Settle();
        Assert.True(ann.Level.Registry.TryGet<Loose>(ann.Level.FindByName("heap").Single(), out var mark) && mark.Apart);
        _world.AssertSame();

        Assert.True(_world.Editor.Undo(ann.Session).Ok);
        _world.Settle();
        Assert.False(_world.Level.Registry.Has<Loose>(_world.Level.FindByName("stone").Single()));
        _world.AssertSame();
    }
}
