//
// IItemProperties.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;

namespace Fluint.Layer.Properties;

/// <summary>
///     Which properties the things in a level have. There is no list of them anywhere: they come from the components with a <see cref="Values.ValueAttribute" /> on their values, and
///     from the entity classes of modules, so a module that brings something new brings its properties with it.
/// </summary>
/// <remarks>Do not keep what it gives longer than a moment, or let go of it when modules are replaced.</remarks>
[Initialization(InitializationMethod.Singleton)]
public interface IItemProperties : IModule
{
    /// <summary>All that anything can have now. What an item has as its own values is not among them.</summary>
    IReadOnlyList<ItemProperty> All
    {
        get;
    }

    /// <summary>All that an item can have, with those that belong to it alone, in the order for the screen.</summary>
    IReadOnlyList<ItemProperty> Of(IItem item);

    /// <summary>A property by its name, or null when there is none.</summary>
    ItemProperty? Find(string name);
}
