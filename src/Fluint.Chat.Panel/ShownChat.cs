//
// ShownChat.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Chat;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;

namespace Fluint.Chat.Panel;

/// <summary>What the panel shows of a chat. Copied out of the world at once, so that nothing holds its gate while drawing.</summary>
internal sealed record ShownChat(string Agent, string Model, bool IsMine, bool IsAnswering, bool IsStopping, decimal Cost, string? Problem, int Total,
    IReadOnlyList<ShownMessage> Messages)
{
    // Texts are measured on every frame, so a very long chat would make the editor slow. chat-read and the file have all of it.
    private const int MostMessages = 100;

    public static ShownChat? Of(ChatWorld world, StableId chat, string user, LevelDocument? level)
    {
        if (world.Get<Agent>(chat) is not { } agent)
        {
            return null;
        }

        var messages = world.ChildrenOf(chat);
        return new ShownChat(agent.Name, world.Get<Model>(chat)?.Name ?? "", world.PlayerOf(chat) == user, !world.AnswerOf(chat).IsNone,
            world.Has<StopRequested>(chat), world.CostOf(chat), world.Get<Failed>(chat)?.Reason, messages.Count,
            [.. messages.Skip(Math.Max(messages.Count - MostMessages, 0)).Select(id => Message(world, id, level))]);
    }

    private static ShownMessage Message(ChatWorld world, StableId id, LevelDocument? level)
    {
        var calls = new List<ToolCall>();
        var written = new List<ShownWriting>();
        var changes = new List<ShownChange>();
        foreach (var child in world.ChildrenOf(id))
        {
            if (world.Get<ToolCall>(child) is { } call)
            {
                if (world.Get<Writing>(child) is { } writing)
                {
                    written.Add(new ShownWriting(writing.Label.Length > 0 ? writing.Label : call.Command, writing.Count));
                    continue;
                }

                calls.Add(call);
            }
            else if (world.Get<LevelChange>(child) is { } change)
            {
                // Objects that were deleted, or are in another level, have no name here.
                var isHere = level != null && change.Level == level.Path;
                var names = isHere ? NamesOf(level!, change.Objects) : [];
                changes.Add(new ShownChange(child, Words(change.Label), Few(names), names.Count == 0 ? [] : change.Objects, change.Step != null, change.IsUndone));
            }
        }

        var author = world.Get<Author>(id) ?? new Author("", false);
        return new ShownMessage(id, author.Name, author.IsAgent, world.Get<Message>(id)?.Text ?? "",
            world.Get<Attached>(id) is { } attached ? level == null ? "" : Few(NamesOf(level, attached.Objects)) : null, Ran(calls), changes,
            world.Has<Answering>(id), world.Get<Cost>(id)?.Dollars ?? 0, world.Get<Failed>(id)?.Reason) { Writing = written };
    }

    public static List<string> NamesOf(LevelDocument level, IEnumerable<StableId> objects)
    {
        return [.. objects.Select(id => level.Registry.TryGetEntity(id, out var entity) ? level.NameOf(entity) : null).OfType<string>()];
    }

    /// <summary>"wall, floor, roof and 5 more" without the words, which would have to be translated: "wall, floor, roof +5".</summary>
    public static string Few(IReadOnlyList<string> names)
    {
        return string.Join(", ", names.Take(3)) + (names.Count > 3 ? $" +{names.Count - 3}" : "");
    }

    /// <summary>"level, level-edit ×3".</summary>
    private static string Ran(List<ToolCall> calls)
    {
        return string.Join(", ", calls.GroupBy(call => call.Command).Select(same => same.Count() == 1 ? same.Key : $"{same.Key} ×{same.Count()}"));
    }

    private static string Words(string label)
    {
        // What ILevelEditor calls a step that got no name.
        var words = label == "batch" ? "changed" : label.Replace('_', ' ');
        return words.Length == 0 ? words : char.ToUpperInvariant(words[0]) + words[1..];
    }
}

/// <param name="With">The names of the objects that were sent along, or null when there were none.</param>
/// <param name="Ran">The commands that the agent ran.</param>
internal sealed record ShownMessage(StableId Id, string Author, bool IsAgent, string Text, string? With, string Ran, IReadOnlyList<ShownChange> Changes,
    bool IsAnswering, decimal Cost, string? Failure)
{
    /// <summary>What the agent is in the middle of writing down.</summary>
    public IReadOnlyList<ShownWriting> Writing
    {
        get;
        init;
    } = [];
}

/// <param name="What">What the agent calls it, or the command.</param>
/// <param name="Count">How much there is of it. 0 when it is nothing that can be counted.</param>
internal readonly record struct ShownWriting(string What, int Count);

/// <param name="Objects">What to show. Empty when it is not in the level that is open.</param>
/// <param name="HasStep">Whether it can still be taken back.</param>
internal sealed record ShownChange(StableId Id, string What, string Names, IReadOnlyList<StableId> Objects, bool HasStep, bool IsUndone);
