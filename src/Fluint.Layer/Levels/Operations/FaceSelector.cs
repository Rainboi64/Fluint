//
// FaceSelector.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Fluint.Layer.Levels.Operations;

/// <summary>
///     Says which faces of a solid are meant: face ids, directions, or all of them.
/// </summary>
/// <remarks>
///     <para>
///         A direction (<c>up</c>, <c>down</c>, <c>north</c>, <c>south</c>, <c>east</c>, <c>west</c>) means every
///         face that looks mostly that way in the world, so nobody has to look up the id of the top of a box.
///         <c>top</c> and <c>bottom</c> are accepted for <c>up</c> and <c>down</c>.
///     </para>
///     <para>In JSON: <c>4</c>, <c>"up"</c>, <c>"all"</c> or a list such as <c>[4, "north"]</c>.</para>
/// </remarks>
[JsonConverter(typeof(FaceSelectorConverter))]
public sealed record FaceSelector(ImmutableArray<string> Items)
{
    public static FaceSelector All
    {
        get;
    } = new(["all"]);

    public static FaceSelector Of(params ReadOnlySpan<int> ids)
    {
        return new FaceSelector([.. ids.ToArray().Select(id => id.ToString(System.Globalization.CultureInfo.InvariantCulture))]);
    }

    public static FaceSelector Of(LevelDirection direction)
    {
        return new FaceSelector([direction.ToString().ToLowerInvariant()]);
    }

    public bool Equals(FaceSelector? other)
    {
        return other is not null && Items.AsSpan().SequenceEqual(other.Items.AsSpan());
    }

    public override int GetHashCode()
    {
        return Items.Aggregate(0, HashCode.Combine);
    }

    public override string ToString()
    {
        return string.Join(", ", Items);
    }
}

internal sealed class FaceSelectorConverter : JsonConverter<FaceSelector>
{
    private const string Expected = "Expected faces as an id, a direction like \"up\", \"all\", or a list of those.";

    public override FaceSelector Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            return new FaceSelector([ReadItem(ref reader)]);
        }

        var items = ImmutableArray.CreateBuilder<string>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            items.Add(ReadItem(ref reader));
        }

        return new FaceSelector(items.ToImmutable());
    }

    public override void Write(Utf8JsonWriter writer, FaceSelector value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var item in value.Items)
        {
            if (int.TryParse(item, out var id))
            {
                writer.WriteNumberValue(id);
            }
            else
            {
                writer.WriteStringValue(item);
            }
        }

        writer.WriteEndArray();
    }

    private static string ReadItem(ref Utf8JsonReader reader)
    {
        return reader.TokenType switch
        {
            JsonTokenType.String => reader.GetString()!,
            JsonTokenType.Number when reader.TryGetInt32(out var id) =>
                id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            _ => throw new JsonException(Expected)
        };
    }
}
