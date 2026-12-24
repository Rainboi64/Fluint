//
// PieceName.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Fluint.Layer.Levels;

/// <summary>Which piece of a living object is meant, as the way to it: <c>branch 3/branch 1</c>.</summary>
/// <remarks>
///     It is what a change by hand is remembered by, so it has to stay the same when something else about the object changes. The
///     boxes of the flow give the names; see <c>Space.Named</c>.
/// </remarks>
[JsonConverter(typeof(PieceNameConverter))]
public readonly record struct PieceName(string Path)
{
    public const int Longest = 1000;

    public string Path
    {
        get => field ?? "";
        init;
    } = Path;

    [JsonIgnore]
    public bool IsEmpty => Path.Length == 0;

    /// <summary>A name one step further in: <c>Child("branch", 1)</c>.</summary>
    public PieceName Child(string step, int? number = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(step);
        step = step.Trim().Replace('/', '-') + (number is { } which ? FormattableString.Invariant($" {which}") : "");
        return new PieceName(IsEmpty ? step : $"{Path}/{step}");
    }

    /// <summary>Whether it is on the other one, by whole steps: <c>branch 1/leaves 2</c> is on <c>branch 1</c>, and <c>branch 10</c> is not.</summary>
    public bool IsOn(PieceName other)
    {
        return !other.IsEmpty && Path.Length > other.Path.Length && Path[other.Path.Length] == '/' && Path.StartsWith(other.Path, StringComparison.Ordinal);
    }

    public override string ToString()
    {
        return Path;
    }
}

internal sealed class PieceNameConverter : JsonConverter<PieceName>
{
    public override PieceName Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType == JsonTokenType.String ? new PieceName(reader.GetString()!) : throw new JsonException("Expected the name of a piece, like \"branch 3/branch 1\".");
    }

    public override void Write(Utf8JsonWriter writer, PieceName value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.Path);
    }
}
