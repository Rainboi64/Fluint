//
// CommonEntities.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Lights;

namespace Fluint.Levels.Operations;

/// <summary>Classes that most games know by these names.</summary>
public sealed class CommonEntities : IEntityCatalog
{
    public IReadOnlyList<string> Classes { get; } = ["player_start", LevelLighting.SunClass, LevelLighting.LampClass, LevelLighting.SkyClass, LevelLighting.MistClass, "spawn_point", "trigger", "sound"];

    public IReadOnlyList<EntityForm> Forms { get; } = [.. LevelLighting.Forms, new EntityForm("trigger", typeof(Trigger)) { IsUnseen = true }];

    private sealed record Trigger;
}
