//
// LevelJson.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels;

/// <summary>
///     The JSON form of everything in <c>Fluint.Layer.Levels</c>: requests, results and the components in a project
///     file.
/// </summary>
/// <remarks>
///     Names are <c>snake_case</c>, vectors are arrays (<c>[1, 2.5, 0]</c>), enums are words (<c>"north"</c>) and
///     ids are text. Numbers are written with exactly the digits needed to read the same number back. A name the
///     type does not have is an error, so a misspelt parameter is reported instead of ignored.
/// </remarks>
public static class LevelJson
{
    private static readonly JsonSerializerOptions Shared = CreateOptions();

    public static string Serialize(object value, bool indented = false)
    {
        var options = OptionsFor(value.GetType());
        if (indented)
        {
            options = new JsonSerializerOptions(options) { WriteIndented = true };
        }

        return JsonSerializer.Serialize(value, value.GetType(), options);
    }

    /// <exception cref="JsonException">The text is not valid JSON or does not fit the type.</exception>
    public static object Deserialize(string json, Type type)
    {
        return JsonSerializer.Deserialize(json, type, OptionsFor(type))
               ?? throw new JsonException($"Expected a value for {type.Name}, found null.");
    }

    public static T Deserialize<T>(string json)
    {
        return (T)Deserialize(json, typeof(T));
    }

    /// <summary>The settings to read or write this type with a <see cref="JsonSerializer" /> directly.</summary>
    /// <remarks>
    ///     <see cref="JsonSerializerOptions" /> remembers every type it has seen, for good. For a request type that
    ///     comes from a module that would keep the module's DLL in memory after it was replaced, so those get options
    ///     of their own.
    /// </remarks>
    public static JsonSerializerOptions OptionsFor(Type type)
    {
        return type.Assembly == typeof(LevelJson).Assembly ? Shared : CreateOptions();
    }

    private static JsonSerializerOptions CreateOptions()
    {
        return new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            RespectNullableAnnotations = true,
            AllowTrailingCommas = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            // Names in any language stay readable. The output goes to files and tools, never into a web page.
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            Converters =
            {
                new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, false),
                new Vector2Converter(), new Vector3Converter(), new QuaternionConverter(), new StableIdConverter(),
                new SolidEdgeConverter(), new SolidConverter()
            }
        };
    }

    internal static float[] ReadNumbers(ref Utf8JsonReader reader, int count, string example)
    {
        var numbers = new float[count];
        var found = 0;
        if (reader.TokenType == JsonTokenType.StartArray)
        {
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                if (reader.TokenType != JsonTokenType.Number || !reader.TryGetSingle(out var number)
                                                             || !float.IsFinite(number))
                {
                    throw new JsonException($"Expected {count} numbers like {example}.");
                }

                if (found < count)
                {
                    numbers[found] = number;
                }

                found++;
            }
        }

        return found == count
            ? numbers
            : throw new JsonException($"Expected {count} numbers like {example}, found {found}.");
    }

    internal static void WriteNumbers(Utf8JsonWriter writer, params ReadOnlySpan<float> numbers)
    {
        writer.WriteStartArray();
        foreach (var number in numbers)
        {
            writer.WriteNumberValue(number);
        }

        writer.WriteEndArray();
    }

    private sealed class Vector2Converter : JsonConverter<Vector2>
    {
        public override Vector2 Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var n = ReadNumbers(ref reader, 2, "[1, 0.5]");
            return new Vector2(n[0], n[1]);
        }

        public override void Write(Utf8JsonWriter writer, Vector2 value, JsonSerializerOptions options)
        {
            WriteNumbers(writer, value.X, value.Y);
        }
    }

    private sealed class Vector3Converter : JsonConverter<Vector3>
    {
        public override Vector3 Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var n = ReadNumbers(ref reader, 3, "[1, 0.5, -2]");
            return new Vector3(n[0], n[1], n[2]);
        }

        public override void Write(Utf8JsonWriter writer, Vector3 value, JsonSerializerOptions options)
        {
            WriteNumbers(writer, value.X, value.Y, value.Z);
        }
    }

    private sealed class QuaternionConverter : JsonConverter<Quaternion>
    {
        public override Quaternion Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var n = ReadNumbers(ref reader, 4, "[0, 0, 0, 1]");
            return new Quaternion(n[0], n[1], n[2], n[3]);
        }

        public override void Write(Utf8JsonWriter writer, Quaternion value, JsonSerializerOptions options)
        {
            WriteNumbers(writer, value.X, value.Y, value.Z, value.W);
        }
    }

    private sealed class StableIdConverter : JsonConverter<StableId>
    {
        public override StableId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var text = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
            if (text == StableId.None.ToString())
            {
                return StableId.None; // What names no object is written like this too.
            }

            return StableId.TryParse(text, out var id) ? id : throw new JsonException("Expected an object id like \"9f3a61c2d4e5b701-2a\".");
        }

        public override void Write(Utf8JsonWriter writer, StableId value, JsonSerializerOptions options)
        {
            writer.WriteStringValue(value.ToString());
        }
    }

    private sealed class SolidEdgeConverter : JsonConverter<SolidEdge>
    {
        public override SolidEdge Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var pair = JsonSerializer.Deserialize<int[]>(ref reader, options);
            return pair is { Length: 2 }
                ? new SolidEdge(pair[0], pair[1])
                : throw new JsonException("Expected an edge as its two vertex ids, like [0, 1].");
        }

        public override void Write(Utf8JsonWriter writer, SolidEdge value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            writer.WriteNumberValue(value.A);
            writer.WriteNumberValue(value.B);
            writer.WriteEndArray();
        }
    }

    /// <summary>
    ///     A solid as data: vertices as <c>[id, x, y, z]</c>, because there are many of them, and faces as objects.
    /// </summary>
    private sealed class SolidConverter : JsonConverter<Solid>
    {
        public override Solid Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var data = JsonSerializer.Deserialize<SolidData>(ref reader, options)
                       ?? throw new JsonException("Expected a solid.");
            var vertices = new List<SolidVertex>(data.Vertices.Length);
            foreach (var row in data.Vertices)
            {
                if (row.Length != 4)
                {
                    throw new JsonException("Expected a vertex as [id, x, y, z].");
                }

                vertices.Add(new SolidVertex(row[0].GetInt32(),
                    new Vector3(row[1].GetSingle(), row[2].GetSingle(), row[3].GetSingle())));
            }

            try
            {
                return new Solid(vertices, data.Faces, data.Orientation, data.NextVertex, data.NextFace);
            }
            catch (ArgumentException exception)
            {
                throw new JsonException($"The solid is damaged: {exception.Message}", exception);
            }
        }

        public override void Write(Utf8JsonWriter writer, Solid value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteString("orientation", value.Orientation == SolidOrientation.Outward ? "outward" : "inward");
            writer.WriteNumber("next_vertex", value.NextVertexId);
            writer.WriteNumber("next_face", value.NextFaceId);
            writer.WriteStartArray("vertices");
            foreach (var vertex in value.Vertices)
            {
                writer.WriteStartArray();
                writer.WriteNumberValue(vertex.Id);
                writer.WriteNumberValue(vertex.Position.X);
                writer.WriteNumberValue(vertex.Position.Y);
                writer.WriteNumberValue(vertex.Position.Z);
                writer.WriteEndArray();
            }

            writer.WriteEndArray();
            writer.WritePropertyName("faces");
            JsonSerializer.Serialize(writer, value.Faces, options);
            writer.WriteEndObject();
        }

        private sealed record SolidData(SolidOrientation Orientation, int NextVertex, int NextFace,
            JsonElement[][] Vertices, ImmutableArray<SolidFace> Faces);
    }
}
