//
// IItemPropertySource.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;

namespace Fluint.Layer.Properties;

/// <summary>
///     Properties that one thing has and another of its kind has not, such as the settings of the scripts on it. What a component or an entity class describes needs none of this.
///     Every class that implements this is found by the module scan, and <see cref="IItemProperties" /> gives them to everybody.
/// </summary>
[Initialization(InitializationMethod.Instanced)]
public interface IItemPropertySource : IModule
{
    /// <summary>What an item has, in the order for the screen.</summary>
    IEnumerable<ItemProperty> Of(IItem item);
}
