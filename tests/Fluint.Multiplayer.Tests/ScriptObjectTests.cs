//
// ScriptObjectTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Scripts;
using Fluint.Layer.VirtualFileSystem;
using Xunit;

namespace Fluint.Multiplayer.Tests;

/// <summary>Which scripts an object has is known to everybody in a shared level.</summary>
public sealed class ScriptObjectTests : IDisposable
{
    private readonly World _world = new();

    public void Dispose()
    {
        _world.Dispose();
    }

    [Fact]
    public void TheListIsSharedAndUndone()
    {
        _world.Modules.Packet.GetSingleton<IVirtualFileSystem>().Write("scripts/a.script", """
            {"fluint_script":1}
            {"variable":"Speed","type":"number","setting":true}
            {"name":"start","box":"start"}
            """u8.ToArray());
        _world.Box(_world.HostSession, "stone");
        var ann = _world.Join("Ann");
        _world.Must(_world.HostSession, """{"op":"add_script","objects":["stone"],"script":"a","settings":{"Speed":2}}""");
        _world.Settle();
        Assert.True(ann.Level.Registry.TryGet<ObjectScripts>(ann.Level.FindByName("stone").Single(), out var scripts));
        Assert.Equal("2", Assert.Single(scripts.Items).Settings["Speed"]);
        _world.AssertSame();

        Assert.True(_world.Editor.Undo(_world.HostSession).Ok);
        _world.Settle();
        Assert.False(ann.Level.Registry.Has<ObjectScripts>(ann.Level.FindByName("stone").Single()));
        _world.AssertSame();
    }
}
