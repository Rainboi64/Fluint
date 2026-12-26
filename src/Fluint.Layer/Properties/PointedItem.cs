//
// PointedItem.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;

namespace Fluint.Layer.Properties;

/// <summary>An object that somebody pointed at, as a value of a setting: <c>{"id":"6c1e-4","name":"hinge"}</c>.</summary>
/// <param name="Id">Which one. None when only its name is known.</param>
/// <param name="Name">What it was called.</param>
public readonly record struct PointedItem(StableId Id, string Name)
{
    /// <summary>Reads one. A text is only a name.</summary>
    /// <returns>Null when it is none.</returns>
    public static PointedItem? Read(string? json)
    {
        if (json == null)
        {
            return null;
        }

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind == JsonValueKind.String)
        {
            return root.GetString() is { Length: > 0 } only ? new PointedItem(StableId.None, only) : null;
        }

        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var name = root.TryGetProperty("name", out var named) && named.ValueKind == JsonValueKind.String ? named.GetString()! : "";
        var id = root.TryGetProperty("id", out var given) && given.ValueKind == JsonValueKind.String && StableId.TryParse(given.GetString()!, out var known) ? known : StableId.None;
        return id.IsNone && name.Length == 0 ? null : new PointedItem(id, name);
    }

    public string Write()
    {
        return Id.IsNone ? JsonSerializer.Serialize(Name) : LevelJson.Serialize(new { id = Id.ToString(), name = Name });
    }

    /// <summary>Settings of what was copied, that mean the copies of what they meant before.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="ids">What became of each that was copied.</param>
    /// <param name="nameOf">What a copy is called.</param>
    public static PropertyMap Mapped(PropertyMap settings, IReadOnlyDictionary<StableId, StableId> ids, Func<StableId, string> nameOf)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(nameOf);
        return settings.Where(setting => setting.Value.StartsWith('{')).ToList()
            .Aggregate(settings, (map, setting) => Read(setting.Value) is { } item && ids.TryGetValue(item.Id, out var copy) ? map.With(setting.Key, new PointedItem(copy, nameOf(copy)).Write()) : map);
    }
}
