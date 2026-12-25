//
// UnfinishedJson.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Fluint.Layer.Commands;

/// <summary>JSON that somebody is still writing: gives out what is complete in it so far, and nothing that could still change.</summary>
/// <remarks>
///     <para>
///         It reads the arguments of a command: an object whose properties are single values or lists. A property counts when its value
///         is complete, and an item of a list as soon as that item is, long before the list is. A list can also be JSON inside of a text,
///         which is how some callers hand it in; its items are found the same way.
///     </para>
///     <para>Text that is no JSON is not a mistake of the reader's owner, so it throws nothing: from there on nothing new is found.</para>
///     <para>Use it from one thread. The elements it gives out are independent of it.</para>
/// </remarks>
public sealed class UnfinishedJson
{
    private static readonly JsonReaderOptions Reading = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };
    private static readonly JsonDocumentOptions Parsing = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    private readonly Encoder _encoder = new UTF8Encoding(false).GetEncoder(); // Remembers half a character between two pieces.
    private readonly List<JsonElement> _items = [];
    private readonly Dictionary<string, List<JsonElement>> _lists = new(StringComparer.Ordinal);
    private readonly int[] _starts = new int[3]; // Where the lists and objects began that are open now, by how deep they are.
    private readonly StringBuilder _text = new();
    private readonly Dictionary<string, JsonElement> _values = new(StringComparer.Ordinal);
    private byte[] _bytes = new byte[256];
    private int _length, _read;
    private JsonReaderState _state = new(Reading);
    private JsonTokenType _whole;
    private string? _property;
    private bool _isValueNext, _isList;

    // JSON inside of the text that is being written: its reader, and how many bytes of the text it has.
    private UnfinishedJson? _inner;
    private int _innerRead;

    /// <summary>Everything written so far.</summary>
    public string Text => _text.ToString();

    /// <summary>Whether something in it is no JSON. What was complete before that stays.</summary>
    public bool IsBroken
    {
        get;
        private set;
    }

    /// <summary>The properties whose value is complete.</summary>
    public IReadOnlyDictionary<string, JsonElement> Values => _values;

    /// <summary>The complete items when the whole is a list. A single object counts as a list with one item.</summary>
    public IReadOnlyList<JsonElement> Items => _items;

    /// <summary>The complete items of a property that is a list, also while the list goes on. A single object counts as a list with one item.</summary>
    public IReadOnlyList<JsonElement> ItemsOf(string property)
    {
        ArgumentNullException.ThrowIfNull(property);
        return _lists.TryGetValue(property, out var items) ? items : [];
    }

    /// <summary>Adds what comes next, wherever it was cut.</summary>
    public void Write(string more)
    {
        ArgumentNullException.ThrowIfNull(more);
        _text.Append(more);
        if (IsBroken || more.Length == 0)
        {
            return;
        }

        var needed = _length + Encoding.UTF8.GetMaxByteCount(more.Length);
        if (needed > _bytes.Length)
        {
            Array.Resize(ref _bytes, Math.Max(needed, _bytes.Length * 2));
        }

        _length += _encoder.GetBytes(more, _bytes.AsSpan(_length), false);
        try
        {
            Read();
            LookInside();
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            IsBroken = true; // The second one is for half of a character, written as \u….
        }
    }

    private void Read()
    {
        // It stops before a value that is not complete and begins there again the next time.
        var reader = new Utf8JsonReader(_bytes.AsSpan(_read, _length - _read), false, _state);
        while (reader.Read())
        {
            var (from, to, depth) = (_read + (int)reader.TokenStartIndex, _read + (int)reader.BytesConsumed, reader.CurrentDepth);
            _whole = _whole == JsonTokenType.None ? reader.TokenType : _whole;
            _isValueNext = false;
            switch (reader.TokenType)
            {
                case JsonTokenType.PropertyName:
                    if (depth == 1)
                    {
                        (_property, _isValueNext, _isList) = (reader.GetString()!, true, false);
                        (_inner, _innerRead) = (null, 0);
                    }

                    break;
                case JsonTokenType.StartObject or JsonTokenType.StartArray:
                    if (depth < _starts.Length)
                    {
                        _starts[depth] = from;
                    }

                    if (depth == 1 && _property != null)
                    {
                        _isList = reader.TokenType == JsonTokenType.StartArray;
                        _lists[_property] = [];
                    }

                    break;
                case JsonTokenType.EndObject or JsonTokenType.EndArray:
                    if (depth < _starts.Length)
                    {
                        Complete(depth, _starts[depth], to);
                    }

                    break;
                default:
                    Complete(depth, from, to);
                    break;
            }
        }

        _read += (int)reader.BytesConsumed;
        _state = reader.CurrentState;
    }

    private void Complete(int depth, int from, int to)
    {
        if ((depth == 0 && _whole == JsonTokenType.StartObject) || (depth == 1 && _whole == JsonTokenType.StartArray))
        {
            _items.Add(Parse());
        }
        else if (depth == 1)
        {
            var value = _values[_property!] = Parse();
            if (value.ValueKind == JsonValueKind.Object)
            {
                _lists[_property!].Add(value);
            }
            else if (value.ValueKind == JsonValueKind.String)
            {
                var text = value.GetString()!;
                Inside(text[(_inner?._text.Length ?? 0)..]);
            }
        }
        else if (depth == 2 && _isList)
        {
            _lists[_property!].Add(Parse());
        }

        return;

        JsonElement Parse()
        {
            using var json = JsonDocument.Parse(_bytes.AsMemory(from, to - from), Parsing);
            return json.RootElement.Clone();
        }
    }

    private void Inside(string more)
    {
        if (_inner == null)
        {
            _inner = new UnfinishedJson();
            _lists[_property!] = _inner._items;
        }

        _inner.Write(more);
    }

    // The reader says nothing about a text before its end, so the part that is there is taken out here.
    private void LookInside()
    {
        if (!_isValueNext)
        {
            return;
        }

        var text = _bytes.AsSpan(_read, _length - _read).TrimStart(" \t\r\n:"u8);
        if (text.Length == 0 || text[0] != '"')
        {
            return;
        }

        text = text[1..];
        var found = new StringBuilder();
        while (_innerRead < text.Length)
        {
            var rest = text[_innerRead..];
            var plain = rest.IndexOf((byte)'\\');
            if (plain != 0)
            {
                plain = plain < 0 ? rest.Length : plain;
                found.Append(Encoding.UTF8.GetString(rest[..plain]));
                _innerRead += plain;
                continue;
            }

            var length = rest.Length < 2 ? int.MaxValue : rest[1] == 'u' ? 6 : 2;
            if (rest.Length < length)
            {
                break;
            }

            found.Append(rest[1] switch
            {
                (byte)'n' => '\n',
                (byte)'t' => '\t',
                (byte)'r' => '\r',
                (byte)'b' => '\b',
                (byte)'f' => '\f',
                (byte)'u' => ushort.TryParse(rest[2..6], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code) ? (char)code : throw new JsonException(),
                var same => (char)same
            });
            _innerRead += length;
        }

        if (found.Length > 0)
        {
            Inside(found.ToString());
        }
    }
}
