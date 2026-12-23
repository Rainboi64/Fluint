//
// CommonEntities.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using Fluint.Layer.Levels;

namespace Fluint.Levels.Operations;

/// <summary>Classes that most games know by these names.</summary>
public sealed class CommonEntities : IEntityCatalog
{
    public IReadOnlyList<string> Classes { get; } = ["player_start", "light", "spawn_point", "trigger", "sound"];
}
