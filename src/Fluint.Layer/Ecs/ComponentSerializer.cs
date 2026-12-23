//
// ComponentSerializer.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Fluint.Layer.Ecs;

/// <summary>
///     Writes a component value as JSON, field by field, and reads it back into another version of the struct.
///     Fields are matched by name: a new field gets its default, a removed one is dropped, and a number may
///     become wider.
/// </summary>
/// <remarks>
///     The JSON library only ever sees types that both versions share. It remembers every type it has handled, so
///     giving it a struct of the module would keep the old DLL in memory.
/// </remarks>
internal sealed class ComponentSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        IncludeFields = true,
        IgnoreReadOnlyProperties = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Converters = { new StableIdConverter() }
    };

    // Per instance, not static, for the same reason.
    private readonly Dictionary<Type, (string Name, FieldInfo Field)[]> _fields = [];

    /// <summary>
    ///     Converts a value. Throws <see cref="NotSupportedException" /> when something in it would be lost on
    ///     the way, because losing part of a document without a word is worse than refusing.
    /// </summary>
    public object Convert(object value, Type target)
    {
        var json = Write(value);
        var copy = Read(json, value.GetType());

        if (FindDifference(value, copy, value.GetType().Name) is { } field)
        {
            throw new NotSupportedException(
                $"{field} does not survive being written as JSON and read back, so the value would be damaged");
        }

        return Read(json, target);
    }

    private JsonElement Write(object value)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            Write(writer, value, value.GetType());
        }

        using var document = JsonDocument.Parse(buffer.ToArray());
        return document.RootElement.Clone();
    }

    private void Write(Utf8JsonWriter writer, object? value, Type type)
    {
        if (!type.IsCollectible)
        {
            JsonSerializer.Serialize(writer, value, type, Options);
        }
        else if (type.IsEnum)
        {
            // By name, so that inserting a value into the enum does not change what old data means.
            writer.WriteStringValue(value!.ToString());
        }
        else if (IsOwnStruct(type))
        {
            writer.WriteStartObject();
            foreach (var (name, field) in FieldsOf(type))
            {
                writer.WritePropertyName(name);
                Write(writer, field.GetValue(value), field.FieldType);
            }

            writer.WriteEndObject();
        }
        else
        {
            throw new NotSupportedException(
                $"{type} is defined in the module (or uses a type that is) and is neither a struct nor an enum");
        }
    }

    private object Read(JsonElement json, Type type)
    {
        if (!type.IsCollectible)
        {
            return json.Deserialize(type, Options)!;
        }

        if (type.IsEnum)
        {
            return Enum.Parse(type, json.GetString()!);
        }

        if (!IsOwnStruct(type))
        {
            throw new NotSupportedException($"{type} is neither a struct nor an enum");
        }

        // CreateInstance runs a parameterless constructor if the struct has one, so new fields get their
        // declared defaults.
        var result = Activator.CreateInstance(type)!;

        foreach (var (name, field) in FieldsOf(type))
        {
            if (json.TryGetProperty(name, out var value))
            {
                field.SetValue(result, Read(value, field.FieldType));
            }
        }

        return result;
    }

    private string? FindDifference(object? original, object? copy, string path)
    {
        if (Equals(original, copy))
        {
            return null;
        }

        if (original is null || copy is null)
        {
            return path;
        }

        var type = original.GetType();

        if (IsOwnStruct(type))
        {
            return FieldsOf(type)
                .Select(entry => FindDifference(entry.Field.GetValue(original), entry.Field.GetValue(copy),
                    $"{path}.{entry.Name}"))
                .FirstOrDefault(difference => difference is not null);
        }

        // Collections and most classes compare by reference, so two equal copies look different. For those the
        // written form has to be enough. Everything else said "different" and means it.
        var comparesByReference = original is IEnumerable and not string
                                  || type.GetMethod(nameof(Equals), [typeof(object)])!.DeclaringType == typeof(object);

        return comparesByReference
               && JsonSerializer.Serialize(original, Options) == JsonSerializer.Serialize(copy, Options)
            ? null
            : path;
    }

    private static bool IsOwnStruct(Type type)
    {
        return type is { IsCollectible: true, IsValueType: true, IsEnum: false, IsGenericType: false };
    }

    private (string Name, FieldInfo Field)[] FieldsOf(Type type)
    {
        if (_fields.TryGetValue(type, out var fields))
        {
            return fields;
        }

        fields = type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Select(field => (NameOf(field), field))
            .ToArray();
        _fields.Add(type, fields);
        return fields;
    }

    /// <summary>An auto-property <c>Speed</c> is stored in a hidden field called <c>&lt;Speed&gt;k__BackingField</c>.</summary>
    private static string NameOf(FieldInfo field)
    {
        return field.IsDefined(typeof(CompilerGeneratedAttribute), false) && field.Name.StartsWith('<')
            ? field.Name[1..field.Name.IndexOf('>')]
            : field.Name;
    }

    private sealed class StableIdConverter : JsonConverter<StableId>
    {
        public override StableId Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            return StableId.TryParse(reader.GetString(), out var id) ? id : StableId.None;
        }

        public override void Write(Utf8JsonWriter writer, StableId value, JsonSerializerOptions options)
        {
            writer.WriteStringValue(value.ToString());
        }
    }
}
