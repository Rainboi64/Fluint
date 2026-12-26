//
// SettingsOfItems.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using Fluint.Layer.Levels;
using Fluint.Layer.Playing;
using Fluint.Layer.Properties;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Engine;

/// <summary>The settings of the scripts on something, and of those in a copy of a prefab, are properties of it.</summary>
public sealed class SettingsOfItems(ILevelScripts scripts) : IItemPropertySource
{
    public IEnumerable<ItemProperty> Of(IItem item)
    {
        return ItemCatalog.OfSettings(item switch
        {
            LevelItem at => scripts.SettingsOf(at.Document, at.Entity),
            WorldObject { Source: { } source } => scripts.SettingsOf(source.Document, source.Entity),
            _ => []
        });
    }
}
