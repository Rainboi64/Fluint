//
// PropertyMap.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Fluint.Layer.Levels;

/// <summary>
///     Named values that never change after creation. Each value is a piece of JSON text, so a number stays a
///     number and a list stays a list all the way into the exported file.
/// </summary>
/// <remarks>
///     Two maps with the same names and values are equal, which undo relies on. To "change" one, use
///     <see cref="With" /> or <see cref="Without" />; they return a new map.
/// </remarks>
[JsonConverter(typeof(PropertyMapConverter))]
public sealed class PropertyMap : IEquatable<PropertyMap>, IReadOnlyCollection<KeyValuePair<string, string>>
{
    private readonly ImmutableSortedDictionary<string, string> _values;

    private PropertyMap(ImmutableSortedDictionary<string, string> values)
    {
        _values = values;
    }

    public static PropertyMap Empty
    {
        get;
    } = new(ImmutableSortedDictionary.Create<string, string>(StringComparer.Ordinal));

    public int Count => _values.Count;

    /// <summary>The value's JSON text, for example <c>5</c>, <c>"red"</c> or <c>[1,0,0]</c>; null when absent.</summary>
    public string? this[string name] => _values.GetValueOrDefault(name);

    /// <summary>A map with this value added or replaced. The text must be valid JSON; it is kept as written.</summary>
    /// <exception cref="JsonException">The text is not JSON.</exception>
    public PropertyMap With(string name, string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        using (JsonDocument.Parse(json))
        {
            return new PropertyMap(_values.SetItem(name, json));
        }
    }

    public PropertyMap With(string name, JsonElement value)
    {
        return With(name, value.GetRawText());
    }

    public PropertyMap WithText(string name, string text)
    {
        return With(name, JsonSerializer.Serialize(text));
    }

    public PropertyMap WithNumber(string name, double number)
    {
        return With(name, JsonSerializer.Serialize(number));
    }

    public PropertyMap Without(string name)
    {
        return new PropertyMap(_values.Remove(name));
    }

    public bool Equals(PropertyMap? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null || other.Count != Count)
        {
            return false;
        }

        foreach (var (name, value) in _values)
        {
            if (other[name] != value)
            {
                return false;
            }
        }

        return true;
    }

    public override bool Equals(object? obj)
    {
        return Equals(obj as PropertyMap);
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var (name, value) in _values)
        {
            hash.Add(name);
            hash.Add(value);
        }

        return hash.ToHashCode();
    }

    public IEnumerator<KeyValuePair<string, string>> GetEnumerator()
    {
        return _values.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }
}

internal sealed class PropertyMapConverter : JsonConverter<PropertyMap>
{
    public override PropertyMap Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("Expected an object with names and values, like {\"intensity\": 5}.");
        }

        var map = PropertyMap.Empty;
        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (string.IsNullOrWhiteSpace(property.Name))
            {
                throw new JsonException("A property name cannot be empty.");
            }

            map = map.With(property.Name, property.Value);
        }

        return map;
    }

    public override void Write(Utf8JsonWriter writer, PropertyMap value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        foreach (var (name, json) in value)
        {
            writer.WritePropertyName(name);
            writer.WriteRawValue(json);
        }

        writer.WriteEndObject();
    }
}
