//
// IEntityCatalog.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;

namespace Fluint.Layer.Levels;

/// <summary>
///     Classes of entities that a game or a module knows, such as <c>player_start</c>. The editor offers them all; every other
///     name can still be typed. Every class that implements this is found by the module scan.
/// </summary>
[Initialization(InitializationMethod.Instanced)]
public interface IEntityCatalog : IModule
{
    /// <summary>Their names, as they are written into the level.</summary>
    IReadOnlyList<string> Classes
    {
        get;
    }

    /// <summary>What some of them have. The editor then shows their values with the right controls. A class need not have one.</summary>
    IReadOnlyList<EntityForm> Forms => [];
}
