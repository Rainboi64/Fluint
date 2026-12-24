//
// WorldExtensions.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Linq;
using Fluint.Layer.Chat;
using Fluint.Layer.Ecs;

namespace Fluint.Chat;

/// <summary>Short ways to change the world. Only this module does that.</summary>
internal static class WorldExtensions
{
    public static void Set<T>(this ChatWorld world, StableId id, T value) where T : struct
    {
        if (world.Registry.TryGetEntity(id, out var entity))
        {
            world.Registry.Set(entity, value);
        }
    }

    public static void Remove<T>(this ChatWorld world, StableId id) where T : struct
    {
        if (world.Registry.TryGetEntity(id, out var entity))
        {
            world.Registry.Remove<T>(entity);
        }
    }

    /// <summary>A new entity as the last one below another.</summary>
    public static StableId Add<T>(this ChatWorld world, StableId parent, T value, StableId id = default) where T : struct
    {
        var siblings = world.ChildrenOf(parent);
        var index = siblings.Count == 0 ? 0 : world.Get<ChildOf>(siblings[^1])!.Value.Index + 1;
        var registry = world.Registry;
        var entity = id.IsNone ? registry.Create() : registry.Create(id);
        registry.Set(entity, new ChildOf(parent, index));
        registry.Set(entity, value);
        return registry.GetStableId(entity);
    }

    /// <summary>The player with this name, who is there from now on.</summary>
    public static StableId Player(this ChatWorld world, string name)
    {
        foreach (var row in world.Registry.View<Player>())
        {
            if (row.Item1.Name == name)
            {
                return world.Registry.GetStableId(row.Entity);
            }
        }

        var player = world.Registry.Create();
        world.Registry.Set(player, new Player(name));
        return world.Registry.GetStableId(player);
    }
}
