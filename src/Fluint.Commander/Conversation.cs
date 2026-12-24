//
// Conversation.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Linq;
using Fluint.Layer.Chat;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.Secrets;
using Fluint.Layer.UI.Panels;

namespace Fluint.Commander;

/// <summary>Sends to the agent what a person wrote in the box, as a message of an ordinary chat.</summary>
internal sealed class Conversation(LevelWorkspace workspace, IChats? chats, ISecrets? secrets, ILocalizationManager? texts)
{
    private const string ChatPanel = "chat";

    private ChatWorld World => workspace.Chats;

    /// <summary>Why nobody can answer now, or null.</summary>
    public string? WhyNot(StableId chat)
    {
        if (chats == null || chats.Agents.Count == 0)
        {
            return texts.Text("no_agent", "No AI agent is loaded, so nothing was sent.");
        }

        var (agent, _) = AgentFor(chat);
        if (chats.StateOf(agent) is { IsReady: false } state)
        {
            return texts.Text("not_ready", "{0} Your text waits in the chat.", state.Text);
        }

        if (chats.KeyOf(agent) is not { } key)
        {
            return null;
        }

        return secrets == null ? texts.Text("no_keys", "This program has no place to keep the key that {0} needs.", agent)
            : secrets.Unavailable is { } unavailable ? unavailable
            : secrets.Has(key.Name) ? null
            : texts.Text("no_key", "{0} needs a key first. Enter it in the chat; your text waits there.", agent);
    }

    /// <summary>Puts the text where the person can send it once the agent is ready, and opens the chat.</summary>
    public void LeaveInChat(string text, StableId chat, IPanelLayout? layout)
    {
        World.Draft = text;
        Show(chat, layout);
    }

    public void Show(StableId chat, IPanelLayout? layout)
    {
        World.Chosen = chat.IsNone ? World.Chosen : chat;
        try
        {
            layout?.Open(ChatPanel, "You");
        }
        catch (PanelException)
        {
            // Without the panel there is nothing to open, and the line says what is wrong.
        }
    }

    /// <param name="text">What the person wrote.</param>
    /// <param name="chat">The chat to go on with. None begins a new one.</param>
    public (StableId Chat, StableId Answer) Send(string text, StableId chat)
    {
        var selected = workspace.Current is { } level ? workspace.Map.SessionIn(level).Selection.Objects : [];
        if (chat.IsNone)
        {
            var (agent, model) = AgentFor(chat);
            chat = chats!.Start(agent, model);
        }

        return (chat, chats!.Send(chat, text, selected));
    }

    public string TitleOf(StableId chat)
    {
        lock (World.Gate)
        {
            return World.Get<Agent>(chat)?.Title ?? "";
        }
    }

    // Whoever answers this chat; for a new one, whoever answered last.
    private (string Agent, string? Model) AgentFor(StableId chat)
    {
        lock (World.Gate)
        {
            var from = !chat.IsNone ? chat
                : World.Has<Agent>(World.Chosen) ? World.Chosen
                : World.Agents().Where(known => World.PlayerOf(known) == workspace.Map.User)
                    .OrderByDescending(known => World.Get<ChatFile>(known) is { Changed.Ticks: > 0 } file ? file.Changed : DateTime.MaxValue).FirstOrDefault();
            var last = World.Get<Agent>(from)?.Name;
            var name = chats!.AgentFor(last);
            return (name, name == last ? World.Get<Model>(from)?.Name : null);
        }
    }
}
