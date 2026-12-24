//
// Messages.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Miscellaneous;

namespace Fluint.Multiplayer;

/// <summary>
///     What the two programs say to each other, as JSON. There is no message that names a file, a command or a module:
///     what cannot be said cannot be asked for.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "is")]
[JsonDerivedType(typeof(Hello), "hello")]
[JsonDerivedType(typeof(EditRequest), "edit")]
[JsonDerivedType(typeof(BeginDrag), "begin")]
[JsonDerivedType(typeof(EndDrag), "end")]
[JsonDerivedType(typeof(Look), "look")]
[JsonDerivedType(typeof(Ping), "ping")]
[JsonDerivedType(typeof(Bye), "bye")]
[JsonDerivedType(typeof(Welcome), "welcome")]
[JsonDerivedType(typeof(SnapshotPart), "snapshot")]
[JsonDerivedType(typeof(Edited), "edited")]
[JsonDerivedType(typeof(Accepted), "accepted")]
[JsonDerivedType(typeof(Refused), "refused")]
[JsonDerivedType(typeof(Released), "released")]
[JsonDerivedType(typeof(Everybody), "people")]
[JsonDerivedType(typeof(Holding), "holds")]
internal abstract record Message
{
    public const int Protocol = 2;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,

        // Deeper than a value may be, so that a value that is too deep is refused and does not end the connection.
        MaxDepth = 128,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, false), new IdConverter(), new RawConverter(), new CameraConverter() }
    };

    // The same message often goes to everybody.
    private byte[]? _bytes;

    public byte[] ToBytes()
    {
        return _bytes ??= JsonSerializer.SerializeToUtf8Bytes(this, Options);
    }

    /// <exception cref="InvalidDataException">This is no message.</exception>
    public static Message Read(byte[] bytes)
    {
        try
        {
            return JsonSerializer.Deserialize<Message>(bytes, Options) ?? throw new InvalidDataException("An empty message.");
        }
        catch (Exception exception) when (exception is not (OutOfMemoryException or InvalidDataException))
        {
            throw new InvalidDataException("A message that makes no sense.", exception);
        }
    }

    private sealed class IdConverter : JsonConverter<StableId>
    {
        public override StableId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            return StableId.TryParse(reader.GetString(), out var id) ? id : throw new JsonException("Expected an object id.");
        }

        public override void Write(Utf8JsonWriter writer, StableId value, JsonSerializerOptions options)
        {
            writer.WriteStringValue(value.ToString());
        }
    }

    // Component values pass through as the text they are, so that both sides calculate the same fingerprint.
    private sealed class RawConverter : JsonConverter<RawText>
    {
        public override RawText Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            using var document = JsonDocument.ParseValue(ref reader);
            return new RawText(document.RootElement.GetRawText());
        }

        public override void Write(Utf8JsonWriter writer, RawText value, JsonSerializerOptions options)
        {
            writer.WriteRawValue(value.Text, true);
        }
    }

    private sealed class CameraConverter : JsonConverter<LevelCamera>
    {
        public override LevelCamera Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var n = JsonSerializer.Deserialize<float[]>(ref reader, options);
            if (n is not { Length: 7 } || !Array.TrueForAll(n, number => Math.Abs(number) <= Limits.Farthest))
            {
                throw new JsonException("Expected a camera as seven numbers.");
            }

            return new LevelCamera(new Vector3(n[0], n[1], n[2]), new Vector3(n[3], n[4], n[5]), n[6]);
        }

        public override void Write(Utf8JsonWriter writer, LevelCamera value, JsonSerializerOptions options)
        {
            var (p, t) = (value.Position, value.Target);
            writer.WriteStartArray();
            foreach (var number in (ReadOnlySpan<float>)[p.X, p.Y, p.Z, t.X, t.Y, t.Z, value.Zoom])
            {
                writer.WriteNumberValue(Math.Clamp(float.IsFinite(number) ? number : 0, -Limits.Farthest, Limits.Farthest));
            }

            writer.WriteEndArray();
        }
    }
}

/// <summary>A component value as JSON text.</summary>
internal readonly record struct RawText(string Text);

/// <summary>What happens to one component of an object.</summary>
/// <param name="Was">In a request: the fingerprint of the value the author saw, or null when there was none.</param>
/// <param name="Value">The new value, or null when it is removed.</param>
internal sealed record WirePart(string? Was = null, RawText? Value = null);

/// <summary>What happens to one object.</summary>
internal sealed record WireObject(
    StableId Id,
    Dictionary<string, WirePart> Parts,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Created = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Deleted = false);

// ---------------------------------------------------------------------------------------------------------
// From a guest
// ---------------------------------------------------------------------------------------------------------

internal sealed record Hello(int Version, string Code, string Name) : Message;

/// <param name="Number">Requests are numbered 1, 2, 3 … by the guest.</param>
/// <param name="Agent">Whether an agent did it. A guest can lie here and gains nothing: agents never may do more.</param>
/// <param name="Drag">The drag it belongs to, or 0.</param>
/// <param name="Objects">What changes, completely or not at all.</param>
internal sealed record EditRequest(long Number, bool Agent, long Drag, WireObject[] Objects) : Message
{
    /// <summary>The same with values in place of text, filled in by the thread that reads.</summary>
    [JsonIgnore]
    public IReadOnlyList<ObjectEdit> Edits
    {
        get;
        set;
    } = [];

    /// <summary>What is wrong with the values, or null.</summary>
    [JsonIgnore]
    public string? Problem
    {
        get;
        set;
    }
}

internal sealed record BeginDrag(long Number, bool Agent, long Drag, StableId[] Objects) : Message;

internal sealed record EndDrag(long Drag) : Message;

/// <summary>What the guest and their agent look at.</summary>
internal sealed record Look(WirePresence Person, WirePresence Agent) : Message;

// ---------------------------------------------------------------------------------------------------------
// From both
// ---------------------------------------------------------------------------------------------------------

internal sealed record Ping : Message;

internal sealed record Bye(string Reason) : Message;

// ---------------------------------------------------------------------------------------------------------
// From the host
// ---------------------------------------------------------------------------------------------------------

/// <param name="You">The guest's number.</param>
/// <param name="Peer">The first half of the ids of all objects they create, in hexadecimal.</param>
internal sealed record Welcome(int You, string Peer) : Message;

/// <summary>A part of the whole level.</summary>
/// <param name="Objects">Some of the objects.</param>
/// <param name="Last">Whether it is complete with this.</param>
/// <param name="Sequence">In the last part: the number of the newest change that is in it.</param>
/// <param name="Answered">In the last part: the newest request of this guest that is in it.</param>
internal sealed record SnapshotPart(WireObject[] Objects, bool Last, long Sequence, long Answered) : Message
{
    [JsonIgnore]
    public IReadOnlyList<ObjectEdit> Edits
    {
        get;
        set;
    } = [];
}

/// <summary>Somebody else changed the level.</summary>
internal sealed record Edited(long Sequence, int Person, bool Agent, WireObject[] Objects) : Message
{
    [JsonIgnore]
    public IReadOnlyList<ObjectEdit> Edits
    {
        get;
        set;
    } = [];
}

/// <param name="Number">Which request.</param>
/// <param name="Sequence">Its place in the order of all changes, or 0 for a request that changed nothing.</param>
internal sealed record Accepted(long Number, long Sequence) : Message;

/// <summary>A request was refused, and with it everything else of the same drag.</summary>
internal sealed record Refused(long Number, string Reason) : Message;

/// <summary>The guest no longer holds what they dragged.</summary>
internal sealed record Released(long Drag, string Reason) : Message;

internal sealed record Everybody(WirePerson[] People, bool Copies) : Message;

/// <summary>All holds of everybody. Apart from <see cref="Everybody" />, because cameras move all the time.</summary>
internal sealed record Holding(WireHold[] Holds) : Message;

internal sealed record WirePerson(int Number, string Name, string Color, LevelAccess Access, LevelAccess AgentAccess, WirePresence Presence, WirePresence AgentPresence);

internal sealed record WireHold(StableId Object, int Person, bool Agent);

/// <summary>Where somebody points.</summary>
/// <param name="Number">See <see cref="LevelPointer.Number" />.</param>
/// <param name="Age">How many milliseconds ago. No clock of another computer is believed, and none is told.</param>
/// <param name="Object">What is there, or null.</param>
/// <param name="Note">A few words, or null.</param>
internal sealed record WirePointer(float X, float Y, float Z, long Number, long Age, LevelView? View = null, StableId? Object = null, string? Note = null)
{
    public static WirePointer? Of(LevelPointer? pointer)
    {
        return pointer == null ? null : new WirePointer(pointer.Position.X, pointer.Position.Y, pointer.Position.Z, pointer.Number,
            Math.Clamp(LevelWork.Now - pointer.Time, 0, Limits.OldestPointer), pointer.View, pointer.Object.IsNone ? null : pointer.Object,
            pointer.Note.Length > 0 ? pointer.Note : null);
    }

    /// <param name="before">What was known of them. The same movement stays the same one, however long the message was on its way.</param>
    public LevelPointer ToPointer(LevelPointer? before)
    {
        var place = new Vector3(X, Y, Z);
        if (!LevelWork.IsPlace(place) || Age is < 0 or > Limits.OldestPointer || Note is { Length: > LevelWork.LongestNote }
            || (View is { } view && !Enum.IsDefined(view)))
        {
            throw new InvalidDataException("A pointer that makes no sense.");
        }

        var pointer = new LevelPointer(place, LevelWork.Now - Age)
        {
            View = View, Object = Object ?? default, Number = Number, Note = OneLine.Of(Note, LevelWork.LongestNote)
        };
        return before != null && pointer with { Time = before.Time } == before ? before : pointer;
    }
}

internal sealed record WirePresence(StableId[] Selected, LevelCamera Camera, string? View = null, WirePointer? Pointer = null)
{
    public static WirePresence Of(LevelPresence presence)
    {
        return new WirePresence([.. presence.Selected], presence.Camera, presence.View, WirePointer.Of(presence.Pointer));
    }

    /// <param name="before">What was known of the same user.</param>
    public LevelPresence ToPresence(LevelPresence? before)
    {
        if (Selected.Length > LevelPresence.MostSelected || View is { Length: > 20 } || (View != null && !View.AsSpan().ContainsOnlyLetters()))
        {
            throw new InvalidDataException("A selection or view that makes no sense.");
        }

        return new LevelPresence([.. Selected], View, Camera with { View = LevelViews.TryParse(View, out var view) ? view : null })
        {
            Pointer = Pointer?.ToPointer(before?.Pointer)
        };
    }
}

internal static class Texts
{
    public static bool ContainsOnlyLetters(this ReadOnlySpan<char> text)
    {
        foreach (var letter in text)
        {
            if (!char.IsAsciiLetterLower(letter) && letter != '-')
            {
                return false;
            }
        }

        return true;
    }
}
