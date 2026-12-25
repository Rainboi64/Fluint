//
// ChatCommands.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using Fluint.Layer.Chat;
using Fluint.Layer.Commands;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;

namespace Fluint.Chat.Commands;

/// <summary>What the commands for chats have in common.</summary>
/// <remarks>
///     Agents may list and read. Everything else is marked Restricted, which hides it from them, and <see cref="IChats" /> refuses
///     them once more.
/// </remarks>
/// <param name="workspace">Optional like all modules a command needs: one that cannot be built would take all others down.</param>
/// <param name="chats">Runs the chats.</param>
public abstract class ChatCommand<TArguments>(LevelWorkspace? workspace, IChats? chats) : Command<TArguments> where TArguments : class
{
    protected LevelWorkspace Workspace => workspace ?? throw NotLoaded("levels");

    protected ChatWorld World => Workspace.Chats;

    protected IChats Chats => chats ?? throw NotLoaded("chat");

    public sealed override CommandResult Run(TArguments arguments)
    {
        try
        {
            Chats.Refresh();
            lock (World.Gate)
            {
                return Execute(arguments);
            }
        }
        catch (LevelEditException exception)
        {
            var error = LevelError.From(exception);
            return new CommandResult(CommandStatus.Failure, ToData(new { error }), error.Hint == null ? error.Message : $"{error.Message} {error.Hint}");
        }
    }

    protected abstract CommandResult Execute(TArguments arguments);

    protected static CommandResult Answer(object data, string message)
    {
        return new CommandResult(CommandStatus.Success, ToData(data), message);
    }

    /// <summary>The chat somebody means: by its id or its title, or their newest one.</summary>
    protected StableId Find(string? word)
    {
        return FindOrNone(word) is { IsNone: false } chat ? chat : throw new LevelEditException("no_chat", "There is no chat yet.", "Begin one with chat-send.");
    }

    protected StableId FindOrNone(string? word)
    {
        var all = World.Agents();
        if (string.IsNullOrWhiteSpace(word))
        {
            return all.Where(chat => World.PlayerOf(chat) == Workspace.Map.User).OrderByDescending(LastUsed).FirstOrDefault();
        }

        var found = all.Where(chat => chat.ToString() == word).ToList();
        if (found.Count == 0)
        {
            found = all.Where(chat => World.Get<Agent>(chat)!.Value.Title.Contains(word, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        return found.Count switch
        {
            1 => found[0],
            0 => throw new LevelEditException("unknown_chat", $"There is no chat \"{word}\".", "chat-list shows all."),
            _ => throw new LevelEditException("ambiguous_chat", $"Several chats are called something like \"{word}\".", $"Use one of these ids: {string.Join(", ", found.Take(5))}.")
        };
    }

    private DateTime LastUsed(StableId chat)
    {
        // One that has no file yet was begun just now.
        return World.Get<ChatFile>(chat) is { Changed.Ticks: > 0 } file ? file.Changed : DateTime.MaxValue;
    }

    private static JsonElement ToData(object data)
    {
        return JsonDocument.Parse(LevelJson.Serialize(data)).RootElement;
    }

    private static LevelEditException NotLoaded(string what)
    {
        return new LevelEditException("not_loaded", $"This program has no {what}.");
    }
}

[Command("chat-list", "Lists the chats with AI agents in this project, and which agents and models can be chosen.", Access = CommandAccess.Read)]
public sealed class ChatList(LevelWorkspace? workspace = null, IChats? chats = null) : ChatCommand<NoArguments>(workspace, chats)
{
    protected override CommandResult Execute(NoArguments arguments)
    {
        var all = World.Agents().Select(id => new
        {
            Id = id,
            World.Get<Agent>(id)!.Value.Title,
            Player = World.PlayerOf(id),
            Agent = World.Get<Agent>(id)!.Value.Name,
            Model = World.Get<Model>(id)?.Name,
            Messages = World.ChildrenOf(id).Count,
            Answering = !World.AnswerOf(id).IsNone,
            Cost = World.CostOf(id),
            Problem = World.Get<Failed>(id)?.Reason
        }).ToList();
        var agents = Chats.Agents.Select(name => new { Name = name, Models = Chats.ModelsOf(name) }).ToList();
        var text = new StringBuilder(all.Count == 0 ? "No chats yet." : "");
        foreach (var chat in all)
        {
            text.Append(chat.Problem ?? $"{chat.Id}  {(chat.Title.Length == 0 ? "(empty)" : chat.Title)}  [{chat.Player}, {chat.Agent} {chat.Model}, ${chat.Cost:0.00##}]{(chat.Answering ? " answering" : "")}").Append('\n');
        }

        text.Append(agents.Count == 0 ? "\nNo agent is loaded." : $"\nAgents: {string.Join("; ", agents.Select(agent => agent.Models.Count == 0 ? agent.Name : $"{agent.Name} ({string.Join(", ", agent.Models)})"))}");
        return Answer(new { Chats = all, Agents = agents, World.NotSaved }, text.ToString().TrimStart('\n'));
    }
}

[Command("chat-read", "Shows a chat: the messages, what the agent did for them, and what it cost.", Access = CommandAccess.Read)]
public sealed class ChatRead(LevelWorkspace? workspace = null, IChats? chats = null) : ChatCommand<ChatRead.Arguments>(workspace, chats)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var chat = Find(arguments.Chat);
        if (World.Get<Failed>(chat) is { } damaged)
        {
            throw new LevelEditException("damaged_file", damaged.Reason);
        }

        var ids = World.ChildrenOf(chat);
        var messages = ids.Skip(ids.Count - Math.Min(arguments.Last, ids.Count)).Select(id => new
        {
            Id = id,
            Author = World.Get<Author>(id)?.Name,
            World.Get<Message>(id)?.Text,
            Attached = World.Get<Attached>(id)?.Objects,
            LookingAt = World.Get<LookingAt>(id)?.ToString(),
            Commands = World.ChildrenOf(id).Where(child => World.Has<ToolCall>(child))
                .Select(child => (Call: World.Get<ToolCall>(child)!.Value, IsWritten: World.Has<Writing>(child)))
                .Select(entry => $"{entry.Call.Command}: {(entry.IsWritten ? "being written" : entry.Call.State.ToString().ToLowerInvariant())}").ToList(),
            Changes = World.ChildrenOf(id).Where(child => World.Has<LevelChange>(child))
                .Select(child => (Id: child, Change: World.Get<LevelChange>(child)!.Value))
                .Select(entry => new { entry.Id, entry.Change.Label, entry.Change.Level, entry.Change.Objects, Undone = entry.Change.IsUndone }).ToList(),
            Cost = World.Get<Cost>(id)?.Dollars,
            Answering = World.Has<Answering>(id),
            Failed = World.Get<Failed>(id)?.Reason
        }).ToList();
        var text = new StringBuilder();
        foreach (var message in messages)
        {
            text.Append($"{message.Author}: {message.Text}");
            text.Append(message.Commands.Count > 0 ? $"\n  ran {string.Join(", ", message.Commands)}" : "");
            foreach (var change in message.Changes)
            {
                text.Append($"\n  changed the level: {change.Label}{(change.Undone ? " (taken back)" : "")}");
            }

            text.Append(message.Failed != null ? $"\n  {message.Failed}" : message.Answering ? "\n  (still answering)" : "").Append("\n\n");
        }

        return Answer(new { Chat = chat, World.Get<Agent>(chat)!.Value.Title, Total = ids.Count, Cost = World.CostOf(chat), Messages = messages },
            messages.Count == 0 ? "This chat is empty." : text.ToString().TrimEnd());
    }

    public sealed class Arguments
    {
        [Parameter("The id, or a part of the title. Left out: your newest chat.")]
        public string? Chat
        {
            get;
            init;
        }

        [Parameter("How many messages, counted from the end.", Minimum = 1, Maximum = 1000)]
        public int Last
        {
            get;
            init;
        } = 20;
    }
}

[Command("chat-send", "Sends a message to an AI agent, which answers in the background; chat-read shows the answer. For the person only.",
    Access = CommandAccess.Write, Restricted = true)]
public sealed class ChatSend(LevelWorkspace? workspace = null, IChats? chats = null) : ChatCommand<ChatSend.Arguments>(workspace, chats)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var existing = arguments.New ? StableId.None : FindOrNone(arguments.Chat);
        var chat = existing.IsNone ? Chats.Start() : existing;
        var attached = arguments.WithoutSelection ? [] : Selection();
        var answer = Chats.Send(chat, arguments.Text, attached);
        return Answer(new { chat, answer, attached },
            $"Sent{(attached.Count == 0 ? "" : $" with {attached.Count} selected {(attached.Count == 1 ? "object" : "objects")}")}. chat-read shows the answer, chat-stop ends it.");
    }

    // The person at the screen before a console, as everywhere.
    private IReadOnlyList<StableId> Selection()
    {
        var sessions = Workspace.Current?.Sessions ?? [];
        var session = sessions.FirstOrDefault(user => user.Kind == LevelUserKind.Person) ?? sessions.FirstOrDefault(user => user.Kind == LevelUserKind.Console);
        return session?.SelectedObjects().Select(session.Document.IdOf).ToList() ?? [];
    }

    public sealed class Arguments
    {
        [Parameter("What to say.", Rest = true)]
        public required string Text
        {
            get;
            init;
        }

        [Parameter("The id, or a part of the title. Left out: your newest chat.")]
        public string? Chat
        {
            get;
            init;
        }

        [Parameter("Begin a new chat.")]
        public bool New
        {
            get;
            init;
        }

        [Parameter("Do not send along what is selected.")]
        public bool WithoutSelection
        {
            get;
            init;
        }
    }
}

[Command("chat-stop", "Stops the answer an agent is writing. What it did so far stays. For the person only.", Access = CommandAccess.Write, Restricted = true)]
public sealed class ChatStop(LevelWorkspace? workspace = null, IChats? chats = null) : ChatCommand<ChatStop.Arguments>(workspace, chats)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var chat = Find(arguments.Chat);
        var isAnswering = !World.AnswerOf(chat).IsNone;
        Chats.Stop(chat);
        return Answer(new { chat, stopped = isAnswering }, isAnswering ? "Stopping." : "It is not answering.");
    }

    public sealed class Arguments
    {
        [Parameter("The id, or a part of the title. Left out: your newest chat.")]
        public string? Chat
        {
            get;
            init;
        }
    }
}

[Command("chat-use", "Chooses the agent and the model that answer from the next message on. chat-list shows what there is. For the person only.",
    Access = CommandAccess.Write, Restricted = true)]
public sealed class ChatUse(LevelWorkspace? workspace = null, IChats? chats = null) : ChatCommand<ChatUse.Arguments>(workspace, chats)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var chat = FindOrNone(arguments.Chat);
        if (chat.IsNone)
        {
            chat = Chats.Start(arguments.Agent, arguments.Model);
        }
        else
        {
            Chats.Choose(chat, arguments.Agent, arguments.Model);
        }

        var (agent, model) = (World.Get<Agent>(chat)!.Value.Name, World.Get<Model>(chat)?.Name);
        return Answer(new { chat, agent, model }, $"{agent}{(string.IsNullOrEmpty(model) ? "" : $" with {model}")} answers from now on.");
    }

    public sealed class Arguments
    {
        [Parameter("The name of the agent.")]
        public required string Agent
        {
            get;
            init;
        }

        [Parameter("The model. Left out: the usual one of the agent.")]
        public string? Model
        {
            get;
            init;
        }

        [Parameter("The id, or a part of the title. Left out: your newest chat.")]
        public string? Chat
        {
            get;
            init;
        }
    }
}

[Command("chat-undo", "Takes back what an answer changed in levels. What somebody has changed since stays as it is. For the person only.",
    Access = CommandAccess.Write, Restricted = true)]
public sealed class ChatUndo(LevelWorkspace? workspace = null, IChats? chats = null) : ChatCommand<ChatUndo.Arguments>(workspace, chats)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        StableId id;
        if (arguments.Id == null)
        {
            var chat = Find(null);
            id = World.ChildrenOf(chat).LastOrDefault(message => World.ChildrenOf(message).Any(child => World.Get<LevelChange>(child) is { IsUndone: false }));
            if (id.IsNone)
            {
                throw new LevelEditException("nothing_to_undo", "This chat has changed nothing that could be taken back.");
            }
        }
        else if (!StableId.TryParse(arguments.Id, out id) || !World.Has<Message>(id) && !World.Has<LevelChange>(id))
        {
            throw new LevelEditException("unknown_message", $"There is no message or change \"{arguments.Id}\".", "chat-read shows the ids.");
        }

        var notes = Chats.Undo(id);
        return Answer(new { id, notes }, notes.Count == 0 ? "Taken back." : $"Taken back, except: {string.Join(" ", notes)}");
    }

    public sealed class Arguments
    {
        [Parameter("The id of an answer or of one of its changes, from chat-read. Left out: the last answer of your newest chat that changed something.")]
        public string? Id
        {
            get;
            init;
        }
    }
}
