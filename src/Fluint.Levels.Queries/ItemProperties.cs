//
// ItemProperties.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Playing;
using Fluint.Layer.Properties;
using Fluint.Layer.Scripts;

namespace Fluint.Levels.Queries;

/// <summary>Collects the properties from the components and from the entity classes of all modules that are there at the moment.</summary>
public sealed class ItemProperties(ModulePacket packet) : IItemProperties
{
    // It empties itself when modules are replaced, so nothing here keeps an old one.
    private readonly InstancedView<Forms> _forms = packet.ViewInstances(modules => new Forms([.. modules.OfType<IEntityCatalog>().SelectMany(catalog => catalog.Forms).DistinctBy(form => form.ClassName, StringComparer.Ordinal)], modules.OfType<ILevelScripts>().FirstOrDefault()));

    public IReadOnlyList<ItemProperty> All => Now().All;

    public IReadOnlyList<ItemProperty> Of(IItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var form = item.Class.Length == 0 ? null : Array.Find(_forms.Value.All, form => form.ClassName == item.Class);
        return Now().All.Where(property => property.Fits(item))
            .Concat(ItemCatalog.OfItself(item, form)).Concat(ItemCatalog.OfSettings(SettingsOf(item))).ToArray();
    }

    public ItemProperty? Find(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Now().ByName.GetValueOrDefault(name) ?? ItemCatalog.OfItself(name) ?? ItemCatalog.OfSetting(name);
    }

    private IReadOnlyList<ActorSetting> SettingsOf(IItem item)
    {
        return _forms.Value.Scripts is not { } scripts ? [] : item switch
        {
            LevelItem at => scripts.SettingsOf(at.Document, at.Entity),
            WorldObject { Source: { } source } => scripts.SettingsOf(source.Document, source.Entity),
            _ => []
        };
    }

    private Known Now()
    {
        var (forms, version) = (_forms.Value, ComponentTypes.Version);
        if (forms.Known is not { } known || known.Version != version)
        {
            var all = ItemCatalog.Common().Concat(ItemCatalog.OfComponents()).Concat(forms.All.SelectMany(ItemCatalog.OfClass)).DistinctBy(property => property.Name).ToArray();
            forms.Known = known = new Known(version, all, all.ToDictionary(property => property.Name, StringComparer.Ordinal));
        }

        return known;
    }

    private sealed class Forms(EntityForm[] all, ILevelScripts? scripts)
    {
        public ILevelScripts? Scripts => scripts;

        public EntityForm[] All => all;

        // Several scripts can be checked at once. What is replaced here is never changed.
        public volatile Known? Known;
    }

    private sealed record Known(int Version, ItemProperty[] All, Dictionary<string, ItemProperty> ByName);
}
