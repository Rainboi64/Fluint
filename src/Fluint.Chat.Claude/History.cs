//
// History.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Anthropic.Models.Messages;
using Fluint.Layer.Chat;
using Fluint.Layer.Ecs;

namespace Fluint.Chat.Claude;

/// <summary>Turns a chat into the messages that the API takes.</summary>
internal static class History
{
    public static List<MessageParam> Of(IAnswer answer)
    {
        var messages = new List<MessageParam>();
        var number = 0;
        foreach (var turn in answer.Before)
        {
            if (!turn.Author.IsAgent)
            {
                messages.Add(Person(turn.Text, turn.Attached, turn.LookingAt));
                continue;
            }

            // The thoughts are not saved, which the API allows for earlier messages.
            var calls = turn.Calls.Select(call => (Call: call, Id: $"before_{number++}")).ToList();
            if (calls.Count > 0)
            {
                messages.Add(new AssistantMessageParam
                {
                    Content = calls.Select(entry => (ContentBlockParam)new ToolUseBlockParam { ID = entry.Id, Name = entry.Call.Command, Input = Input(entry.Call.Input) }).ToList()
                });
                messages.Add(new UserMessageParam
                {
                    Content = calls.Select(entry => (ContentBlockParam)new ToolResultBlockParam
                    {
                        ToolUseID = entry.Id,
                        Content = entry.Call.State == ToolCallState.Running ? "It is not known how this ended." : entry.Call.Answer,
                        IsError = entry.Call.State != ToolCallState.Done
                    }).ToList()
                });
            }

            if (!string.IsNullOrWhiteSpace(turn.Text))
            {
                messages.Add(new AssistantMessageParam { Content = turn.Text.TrimEnd() });
            }
        }

        messages.Add(Person(answer.Question, answer.Attached, answer.LookingAt));
        return messages;
    }

    private static UserMessageParam Person(string text, IReadOnlyList<StableId> attached, LookingAt? looking)
    {
        var known = new List<string>();
        if (attached.Count > 0)
        {
            known.Add($"(Selected objects: {string.Join(", ", attached)})");
        }

        if (looking is { } seen)
        {
            known.Add($"({seen})");
        }

        return new UserMessageParam { Content = known.Count == 0 ? text : $"{text}\n\n{string.Join('\n', known)}" };
    }

    private static Dictionary<string, JsonElement> Input(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
