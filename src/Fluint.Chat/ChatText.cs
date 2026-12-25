//
// ChatText.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fluint.Layer.Chat;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Chat;

/// <summary>
///     The form of a <c>.chat</c> file. Lines of JSON say what follows, and what somebody wrote is below them as it is, every
///     line after a <c>|</c>:
///     <code>
///     {"fluint_chat":1,"id":"9f3a-1","player":"Ann","agent":"Claude","model":"…","title":"Make the tower taller"}
///     {"message":"9f3a-2","player":"Ann","attached":["51c0-7"]}
///     | Make the tower taller.
///     {"message":"9f3a-3","agent":"Claude"}
///     | It is 12 metres high now.
///     {"call":"9f3a-4","command":"level-edit","input":"{…}","answer":"…","state":"done"}
///     {"change":"9f3a-5","label":"resize","level":"levels/town.level","objects":["51c0-7"]}
///     {"done":"9f3a-3","cost":0.0123}
///     </code>
/// </summary>
/// <remarks>
///     Made for Git: a chat only grows at the end, and every line of a text is a line of the file. An answer without its
///     <c>done</c> line was never finished, because Fluint crashed or was closed.
/// </remarks>
internal static class ChatText
{
    private const int Version = 1;
    private const string Header = "fluint_chat";

    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly string[] ConflictMarkers = ["<<<<<<<", "|||||||", "=======", ">>>>>>>"];

    // Only what JSON needs is written as \u…, so that every language can be read in a diff.
    private static readonly JsonSerializerOptions Readable = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static byte[] Write(ChatWorld world, StableId chat)
    {
        var text = new StringBuilder();
        var agent = world.Get<Agent>(chat)!.Value;
        Line(new JsonObject
        {
            [Header] = Version, ["id"] = chat.ToString(), ["player"] = world.PlayerOf(chat), ["agent"] = agent.Name,
            ["model"] = world.Get<Model>(chat)?.Name, ["title"] = agent.Title
        });
        foreach (var id in world.ChildrenOf(chat))
        {
            var author = world.Get<Author>(id) ?? default;
            var message = new JsonObject { ["message"] = id.ToString(), [author.IsAgent ? "agent" : "player"] = author.Name };
            if (world.Get<Attached>(id) is { } attached)
            {
                message["attached"] = Ids(attached.Objects);
            }

            if (world.Get<LookingAt>(id) is { } looking)
            {
                message["looking_at"] = new JsonObject
                {
                    ["level"] = looking.Level, ["view"] = LevelViews.NameOf(looking.View), ["position"] = Point(looking.Position), ["target"] = Point(looking.Target)
                };
            }

            Line(message);
            if (world.Get<Message>(id)?.Text is { Length: > 0 } content)
            {
                foreach (var line in content.ReplaceLineEndings("\n").Split('\n'))
                {
                    text.Append(line.Length == 0 ? "|" : "| ").Append(line).Append('\n');
                }
            }

            foreach (var child in world.ChildrenOf(id))
            {
                if (world.Get<ToolCall>(child) is { } call)
                {
                    if (world.Has<Writing>(child))
                    {
                        continue; // Nobody has run it yet, and when it comes it has more to say.
                    }

                    Line(new JsonObject
                    {
                        ["call"] = child.ToString(), ["command"] = call.Command, ["input"] = call.Input, ["answer"] = call.Answer,
                        ["state"] = call.State.ToString().ToLowerInvariant()
                    });
                }
                else if (world.Get<LevelChange>(child) is { } change)
                {
                    Line(new JsonObject
                    {
                        ["change"] = child.ToString(), ["label"] = change.Label, ["level"] = change.Level, ["objects"] = Ids(change.Objects),
                        ["undone"] = change.IsUndone ? true : null
                    });
                }
            }

            if (author.IsAgent && !world.Has<Answering>(id))
            {
                Line(new JsonObject { ["done"] = id.ToString(), ["cost"] = world.Get<Cost>(id)?.Dollars, ["failed"] = world.Get<Failed>(id)?.Reason });
            }
        }

        // Not the strict one: an answer can end in the middle of a character that is written as two.
        return Encoding.UTF8.GetBytes(text.ToString().Replace("\0", ""));

        void Line(JsonObject line)
        {
            foreach (var name in line.Where(entry => entry.Value == null).Select(entry => entry.Key).ToList())
            {
                line.Remove(name);
            }

            text.Append(line.ToJsonString(Readable)).Append('\n');
        }

        static JsonArray Point(Vector3 point)
        {
            // Centimetres are enough to know what was meant.
            return [.. Enumerable.Range(0, 3).Select(axis => JsonValue.Create(Math.Round((double)point[axis], 2)))];
        }

        static JsonArray Ids(ImmutableArray<StableId> ids)
        {
            return [.. ids.Select(id => JsonValue.Create(id.ToString()))];
        }
    }

    /// <exception cref="LevelEditException">It is no chat, or is damaged.</exception>
    public static SavedChat Read(string path, byte[] bytes)
    {
        string[] lines;
        try
        {
            lines = Utf8.GetString(bytes).TrimStart('\uFEFF').Split('\n');
        }
        catch (DecoderFallbackException)
        {
            throw Damaged(1, "it is not text in UTF-8");
        }

        if (Array.FindIndex(lines, line => ConflictMarkers.Any(marker => line.StartsWith(marker, StringComparison.Ordinal))) is var conflict and >= 0)
        {
            throw Damaged(conflict + 1, "it has an unresolved Git merge conflict");
        }

        SavedChat? chat = null;
        SavedMessage? message = null;
        var ids = new HashSet<StableId>();
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd('\r');
            if (line.StartsWith('|'))
            {
                (message ?? throw Damaged(i + 1, "there is text before the first message")).Lines.Add(line.StartsWith("| ", StringComparison.Ordinal) ? line[2..] : line[1..]);
            }
            else if (!string.IsNullOrWhiteSpace(line))
            {
                try
                {
                    using var json = JsonDocument.Parse(line);
                    ReadLine(json.RootElement, i + 1);
                }
                catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException or KeyNotFoundException)
                {
                    throw Damaged(i + 1, "it is not a complete line of a chat");
                }
            }
        }

        return chat ?? throw Damaged(1, $"it should start with {{\"{Header}\":{Version}");

        void ReadLine(JsonElement line, int number)
        {
            if (chat == null)
            {
                if (!line.TryGetProperty(Header, out var version))
                {
                    throw Damaged(number, $"it should start with {{\"{Header}\":{Version}");
                }

                if (version.GetInt32() != Version)
                {
                    throw new LevelEditException("damaged_file", $"\"{path}\" has version {version} of the chat format. This Fluint knows version {Version}.", "Use a newer Fluint.");
                }

                chat = new SavedChat(Id(line, "id"), Text(line, "player") ?? "", Text(line, "agent") ?? "", Text(line, "model"), Text(line, "title") ?? "");
            }
            else if (line.TryGetProperty("message", out _))
            {
                var agent = Text(line, "agent");
                message = new SavedMessage(Id(line, "message"), new Author(agent ?? Text(line, "player") ?? "", agent != null),
                    line.TryGetProperty("attached", out _) ? Ids(line, "attached") : null,
                    line.TryGetProperty("looking_at", out var looking) ? Looking(looking) : null);
                chat.Messages.Add(message);
            }
            else if (message == null)
            {
                throw new FormatException();
            }
            else if (line.TryGetProperty("call", out _))
            {
                var state = Enum.TryParse<ToolCallState>(Text(line, "state"), true, out var parsed) ? parsed : ToolCallState.Failed;
                message.Calls.Add((Id(line, "call"), new ToolCall(Text(line, "command") ?? "", Text(line, "input") ?? "", Text(line, "answer") ?? "",
                    state == ToolCallState.Running ? ToolCallState.Failed : state)));
            }
            else if (line.TryGetProperty("change", out _))
            {
                message.Changes.Add((Id(line, "change"), new LevelChange(null, Text(line, "label") ?? "", Text(line, "level"), Ids(line, "objects"),
                    line.TryGetProperty("undone", out var undone) && undone.GetBoolean())));
            }
            else if (line.TryGetProperty("done", out _))
            {
                message.IsDone = true;
                message.Cost = line.TryGetProperty("cost", out var cost) ? cost.GetDecimal() : null;
                message.Failed = Text(line, "failed");
            }
        }

        StableId Id(JsonElement line, string name)
        {
            var id = StableId.Parse(line.GetProperty(name).GetString());
            return ids.Add(id) ? id : throw new FormatException();
        }

        static LookingAt? Looking(JsonElement looking)
        {
            // A view that this version does not know is no reason to refuse the whole chat.
            return LevelViews.TryParse(Text(looking, "view"), out var view)
                ? new LookingAt(Text(looking, "level") ?? "", view, Point(looking.GetProperty("position")), Point(looking.GetProperty("target"))) : null;
        }

        static Vector3 Point(JsonElement point)
        {
            return point.GetArrayLength() == 3 ? new Vector3(point[0].GetSingle(), point[1].GetSingle(), point[2].GetSingle()) : throw new FormatException();
        }

        static ImmutableArray<StableId> Ids(JsonElement line, string name)
        {
            return [.. line.GetProperty(name).EnumerateArray().Select(id => StableId.Parse(id.GetString()))];
        }

        static string? Text(JsonElement line, string name)
        {
            return line.TryGetProperty(name, out var value) ? value.GetString() : null;
        }

        LevelEditException Damaged(int line, string reason)
        {
            return new LevelEditException("damaged_file", $"\"{path}\" is damaged in line {line.ToString(CultureInfo.InvariantCulture)}: {reason}.",
                "Correct the line, or go back to an older version of the file.");
        }
    }
}

/// <summary>What is in a file.</summary>
internal sealed record SavedChat(StableId Id, string Player, string Agent, string? Model, string Title)
{
    public List<SavedMessage> Messages
    {
        get;
    } = [];
}

internal sealed record SavedMessage(StableId Id, Author Author, ImmutableArray<StableId>? Attached, LookingAt? LookingAt)
{
    public List<string> Lines
    {
        get;
    } = [];

    public List<(StableId Id, ToolCall Call)> Calls
    {
        get;
    } = [];

    public List<(StableId Id, LevelChange Change)> Changes
    {
        get;
    } = [];

    public bool IsDone
    {
        get;
        set;
    }

    public decimal? Cost
    {
        get;
        set;
    }

    public string? Failed
    {
        get;
        set;
    }
}
