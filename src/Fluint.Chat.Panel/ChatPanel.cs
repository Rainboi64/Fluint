//
// ChatPanel.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Chat;
using Fluint.Layer.Commands;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.Secrets;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Chat.Panel;

/// <summary>The chat with an AI agent: the messages, what it changed, and a field to write in.</summary>
/// <remarks>
///     Agents can read it like every panel. All controls are for the person only, because an agent must not write to another agent
///     or to itself; <see cref="IChats" /> refuses that too.
/// </remarks>
public sealed class ChatPanel(LevelWorkspace workspace, IChats? chats = null, ISecrets? secrets = null, ICommandRunner? commands = null,
    ILocalizationManager? texts = null) : IEditorPanel
{
    /// <summary>Between two looks for chats that came from outside, for example with Git.</summary>
    private const long LookEvery = 5000;

    private bool _isNew;

    // The person chose who answers, so nobody else is suggested.
    private bool _isPicked;
    private bool _changesKey;
    private bool _leavesOut;
    private string? _notice;
    private bool _isNoticeGood;
    private long _lookedAt = long.MinValue;

    private ShownChat? _shown;
    private (long Version, StableId Chat, string User, LevelDocument? Level, long Revision) _shownFor = (-1, default, "", null, 0);
    private (string Name, long LookedAt, bool Has) _key = ("", 0, false);

    // Who answers a new chat: whoever answered the one before it.
    private (string Agent, string Model)? _last;

    private ChatWorld World => workspace.Chats;

    public string Id => "chat";

    public string Title => Text("title", "Chat");

    public bool IsTallWhileTyping => true;

    public void Draw(IPanelUi ui)
    {
        if (chats == null || chats.Agents.Count == 0)
        {
            ui.Text(Text("no_agent", "No AI agent is loaded."), ThemeColor.Muted);
            return;
        }

        Look();
        var chat = Current();
        var shown = Shown(chat);
        using (ui.PersonOnly())
        {
            ChooseChat(ui, chat);
            ChooseModel(ui, chat, shown);
        }

        ui.Scroll("messages", () => Messages(ui, shown), () =>
        {
            if (_notice != null)
            {
                ui.Text(_notice, _isNoticeGood ? ThemeColor.Muted : ThemeColor.Problem);
            }

            using (ui.PersonOnly())
            {
                Write(ui, chat, shown);
            }
        }, $"{chat} {shown?.Total}");
    }

    // ---------------------------------------------------------------------------------------------------------
    // Above
    // ---------------------------------------------------------------------------------------------------------

    private void ChooseChat(IPanelUi ui, StableId chat)
    {
        var names = Names();
        var name = names.FirstOrDefault(entry => entry.Value == chat).Key ?? "";
        using (ui.Columns(3, 1))
        {
            if (ui.Choice("chat", ref name, [.. names.Keys], "", placeholder: Text("new_chat", "New chat")) && names.TryGetValue(name, out var chosen))
            {
                (World.Chosen, _isNew, _notice) = (chosen, false, null);
            }

            if (ui.Button("new", Text("new", "New"), hint: Text("new.hint", "Begins an empty chat. The others stay.")))
            {
                (World.Chosen, _isNew, _notice) = (StableId.None, true, null);
            }
        }
    }

    private void ChooseModel(IPanelUi ui, StableId chat, ShownChat? shown)
    {
        if (shown is { IsMine: false })
        {
            return;
        }

        var choices = chats!.Agents.SelectMany(agent => chats.ModelsOf(agent) is { Count: > 0 } models
            ? models.Select(model => (Label: $"{agent}: {model}", Agent: agent, Model: (string?)model))
            : [(agent, agent, null)]).ToList();
        var (current, currentModel) = AgentOf(shown);
        var label = currentModel.Length == 0 ? current : $"{current}: {currentModel}";
        using (ui.Disabled(shown is { IsAnswering: true }))
        {
            if (ui.Choice("model", ref label, [.. choices.Select(choice => choice.Label)], Text("model", "Answers")))
            {
                var wanted = choices.First(choice => choice.Label == label);
                _isPicked = true;
                Try(() => chats.Choose(Need(chat), wanted.Agent, wanted.Model));
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // The messages
    // ---------------------------------------------------------------------------------------------------------

    private void Messages(IPanelUi ui, ShownChat? shown)
    {
        if (shown?.Problem != null)
        {
            ui.Text(shown.Problem, ThemeColor.Problem);
            return;
        }

        if (shown == null || shown.Total == 0)
        {
            ui.Text(Text("empty", "Write what should be built or changed. Everything an answer does can be taken back."), ThemeColor.Muted);
            return;
        }

        if (shown.Total > shown.Messages.Count)
        {
            ui.Text(Text("older", "{0} older messages are only in the file of this chat.", shown.Total - shown.Messages.Count), ThemeColor.Muted);
        }

        foreach (var message in shown.Messages)
        {
            Message(ui, message, shown);
        }
    }

    private void Message(IPanelUi ui, ShownMessage message, ShownChat chat)
    {
        if (!message.IsAgent)
        {
            Question(ui, message, chat);
            return;
        }

        if (message.Text.Length > 0)
        {
            ui.Text(message.Text);
        }

        var isFree = chat.IsMine && !message.IsAnswering;
        foreach (var change in message.Changes)
        {
            Change(ui, change, isFree);
        }

        if (message.Changes.Count(change => change is { HasStep: true, IsUndone: false }) > 1)
        {
            using (ui.PersonOnly())
            using (ui.Disabled(!isFree))
            using (ui.Line())
            {
                if (ui.Button($"undo.{message.Id}", Text("undo_all", "Undo all of this answer")))
                {
                    Undo(message.Id);
                }
            }
        }

        if (message.Failure != null)
        {
            ui.Text(message.Failure, ThemeColor.Problem);
        }
        else if (message.IsAnswering)
        {
            foreach (var writing in message.Writing)
            {
                ui.Text(writing.Count > 0 ? Text("writing_count", "{0}, {1} so far", writing.What, writing.Count) : Text("writing", "{0}…", writing.What), ThemeColor.Muted);
            }

            ui.Text(chat.IsStopping ? Text("stopping", "Stopping…") : Text("answering", "Answering…"), ThemeColor.Muted);
        }

        // Last and quiet: what it took, for whoever wants to know.
        string[] took = [message.Ran.Length > 0 ? Text("ran", "Ran {0}", message.Ran) : "", message.Cost > 0 ? Money(message.Cost) : ""];
        if (took.Any(part => part.Length > 0))
        {
            ui.Text(string.Join("  ", took.Where(part => part.Length > 0)), ThemeColor.Muted);
        }
    }

    // On a plate, so that it is clear who said what without a name on everything. In somebody else's chat the name is there.
    private void Question(IPanelUi ui, ShownMessage message, ShownChat chat)
    {
        using (ui.Card(true))
        {
            if (!chat.IsMine)
            {
                ui.Text(message.Author, ThemeColor.Muted);
            }

            if (message.With != null)
            {
                ui.Text(message.With.Length == 0 ? Text("gone", "objects that are not in this level") : message.With, ThemeColor.Accent);
            }

            if (message.Text.Length > 0)
            {
                ui.Text(message.Text);
            }

            if (message.Failure != null)
            {
                ui.Text(message.Failure, ThemeColor.Problem);
            }
        }
    }

    private void Change(IPanelUi ui, ShownChange change, bool isFree)
    {
        using (ui.Card())
        using (ui.Columns(4, 1, 1))
        {
            ui.Text(change.Names.Length == 0 ? change.What : $"{change.Names}  {change.What.ToLowerInvariant()}", change.IsUndone ? ThemeColor.Muted : ThemeColor.Text);
            using (ui.PersonOnly())
            {
                using (ui.Disabled(change.Objects.Count == 0 || commands == null))
                {
                    if (ui.Link($"show.{change.Id}", Text("show", "Show"), hint: Text("show.hint", "Selects it and moves the views there")))
                    {
                        Show(change);
                    }
                }

                if (change.IsUndone)
                {
                    ui.Text(Text("undone", "Undone"), ThemeColor.Muted);
                    return;
                }

                using (ui.Disabled(!isFree || !change.HasStep))
                {
                    if (ui.Link($"undo.{change.Id}", Text("undo", "Undo"),
                            hint: change.HasStep ? Text("undo.hint", "Takes back only this") : Text("undo.late", "Not possible any more: Fluint was closed since")))
                    {
                        Undo(change.Id);
                    }
                }
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Below, always in sight
    // ---------------------------------------------------------------------------------------------------------

    private void Write(IPanelUi ui, StableId chat, ShownChat? shown)
    {
        if (shown is { IsMine: false })
        {
            ui.Text(Text("not_yours", "This is somebody else's chat. You can read it, and begin your own with New."), ThemeColor.Muted);
            return;
        }

        var (agent, _) = AgentOf(shown);
        var needsKey = chats!.KeyOf(agent) is { } key && AskForKey(ui, agent, key);
        var state = chats.StateOf(agent);
        if (state != null)
        {
            ui.Text(state.Text, ThemeColor.Muted);
            if (state.Start is { } line)
            {
                // A field, so that it can be marked and copied. What is typed into it is forgotten.
                using (ui.Columns(1))
                {
                    ui.TextField("start", ref line, "", hint: Text("start.hint", "Copy this line into a terminal"));
                }
            }
        }

        var selected = workspace.Current is { } level ? ShownChat.NamesOf(level, workspace.Map.SessionIn(level).Selection.Objects) : [];
        if (selected.Count > 0)
        {
            // Left out only for the next message: forgotten, it would be a riddle why the agent does not know what is meant.
            var goesAlong = !_leavesOut;
            using (ui.Columns(1))
            {
                if (ui.Checkbox("selection", ref goesAlong, Text("selection", "With: {0}", ShownChat.Few(selected)),
                        Text("selection.hint", "The selected objects go along with the message")))
                {
                    _leavesOut = !goesAlong;
                }
            }
        }

        var isAnswering = shown is { IsAnswering: true };
        var draft = World.Draft;
        var isSent = ui.Compose("message", ref draft, isAnswering ? Text("write_next", "The next message") : Text("write", "Write to {0}, Enter sends", agent));
        World.Draft = draft;
        if (isSent && !isAnswering && !needsKey && state is not { IsReady: false } && draft.Trim().Length > 0)
        {
            Send(chat);
        }

        using (ui.Line())
        {
            using (ui.Disabled(!isAnswering || shown!.IsStopping))
            {
                if (ui.Button("stop", Text("stop", "Stop")))
                {
                    Try(() => chats.Stop(chat));
                }
            }

            // What an agent costs that the person runs themselves is not known here.
            if (state == null || shown?.Cost > 0)
            {
                ui.Text(Text("cost", "{0} in this chat", Money(shown?.Cost ?? 0)), ThemeColor.Muted);
            }

            if (World.NotSaved is { } problem)
            {
                ui.Text(problem, ThemeColor.Problem);
            }

            if (chats.KeyOf(agent) != null && !needsKey && secrets != null && ui.Button("change_key", Text("change_key", "Change key")))
            {
                _changesKey = true;
            }
        }
    }

    /// <summary>Asks for the key when there is none, or when the person wants to change it. True when nothing can be sent without it.</summary>
    private bool AskForKey(IPanelUi ui, string agent, ChatKey key)
    {
        if (secrets == null || secrets.Unavailable != null)
        {
            ui.Text(secrets?.Unavailable ?? Text("key.nowhere", "This program has no place to keep a key."), ThemeColor.Problem);
            return true;
        }

        var hasKey = HasKey(key);
        if (hasKey && !_changesKey)
        {
            return false;
        }

        ui.Text(Text("key.needed", "{0} needs a key. {1} Fluint keeps it in the keychain of this computer, not in the project.", agent, key.Help), ThemeColor.Muted);
        if (ui.Secret("key", out var value, key.Label, Text("key.placeholder", "Paste it, then Enter")))
        {
            Try(() =>
            {
                secrets.Set(key.Name, value);
                _changesKey = false;
                _key = ("", 0, false);
                Tell(Text("key.kept", "The key is kept."));
            });
        }

        if (hasKey)
        {
            using (ui.Line())
            {
                if (ui.Button("keep_key", Text("key.keep", "Keep the old key")))
                {
                    _changesKey = false;
                }

                if (ui.Button("remove_key", Text("key.remove", "Remove key")))
                {
                    Try(() =>
                    {
                        secrets.Remove(key.Name);
                        _changesKey = false;
                        _key = ("", 0, false);
                    });
                }
            }
        }

        return !hasKey;
    }

    // ---------------------------------------------------------------------------------------------------------
    // What the controls do
    // ---------------------------------------------------------------------------------------------------------

    private void Send(StableId chat)
    {
        var attached = _leavesOut || workspace.Current is not { } level ? [] : workspace.Map.SessionIn(level).Selection.Objects;
        Try(() =>
        {
            chats!.Send(Need(chat), World.Draft, attached);
            (World.Draft, _leavesOut) = ("", false);
        });
    }

    private void Undo(StableId id)
    {
        Try(() =>
        {
            if (chats!.Undo(id) is { Count: > 0 } notes)
            {
                Tell(string.Join(' ', notes));
            }
        });
    }

    private void Show(ShownChange change)
    {
        Try(() =>
        {
            if (workspace.Current is not { } level)
            {
                return;
            }

            var there = change.Objects.Where(id => level.Registry.TryGetEntity(id, out _)).ToList();
            workspace.Map.SessionIn(level).Selection = LevelSelection.Of(there);
            var result = commands!.Run("map-frame", JsonSerializer.SerializeToElement(new { objects = there.Select(id => id.ToString()) }));
            if (result.Status == CommandStatus.Failure)
            {
                throw new LevelEditException("not_shown", result.Message ?? "");
            }
        });
    }

    /// <summary>Does something the person asked for. A problem is shown above the field until the next try.</summary>
    private void Try(Action action)
    {
        _notice = null;
        try
        {
            action();
        }
        catch (LevelEditException exception)
        {
            (_notice, _isNoticeGood) = (exception.Hint == null ? exception.Message : $"{exception.Message} {exception.Hint}", false);
        }
    }

    private void Tell(string text)
    {
        (_notice, _isNoticeGood) = (text, true);
    }

    // ---------------------------------------------------------------------------------------------------------
    // What there is
    // ---------------------------------------------------------------------------------------------------------

    private void Look()
    {
        if (World.Project == workspace.ProjectFolder && Environment.TickCount64 - LookEvery < _lookedAt)
        {
            return;
        }

        _lookedAt = Environment.TickCount64;
        chats!.Refresh();
    }

    /// <summary>The chosen chat, or the person's newest one. None for a chat that begins with the next message.</summary>
    private StableId Current()
    {
        lock (World.Gate)
        {
            if (World.Has<Agent>(World.Chosen))
            {
                return World.Chosen;
            }

            return _isNew
                ? StableId.None
                : World.Agents().Where(chat => World.PlayerOf(chat) == workspace.Map.User && !World.Has<Failed>(chat))
                    .OrderByDescending(chat => World.Get<ChatFile>(chat) is { Changed.Ticks: > 0 } file ? file.Changed : DateTime.MaxValue).FirstOrDefault();
        }
    }

    private StableId Need(StableId chat)
    {
        if (chat.IsNone)
        {
            var (agent, model) = AgentOf(null);
            chat = chats!.Start(agent, model.Length == 0 ? null : model);
        }

        (World.Chosen, _isNew) = (chat, false);
        return chat;
    }

    private ShownChat? Shown(StableId chat)
    {
        lock (World.Gate)
        {
            var now = (World.Version, chat, workspace.Map.User, workspace.Current, workspace.Current?.Revision ?? 0);
            if (now != _shownFor)
            {
                (_shown, _shownFor) = (ShownChat.Of(World, chat, workspace.Map.User, workspace.Current), now);
            }

            return _shown;
        }
    }

    /// <summary>All chats by a name that is different for each.</summary>
    private Dictionary<string, StableId> Names()
    {
        var names = new Dictionary<string, StableId>(StringComparer.Ordinal);
        lock (World.Gate)
        {
            foreach (var chat in World.Agents())
            {
                var title = World.Get<Agent>(chat)!.Value.Title;
                title = title.Length > 0 ? title : Text("new_chat", "New chat");
                var name = World.PlayerOf(chat) is { } player && player != workspace.Map.User ? $"{player}: {title}" : title;
                var unique = name;
                for (var i = 2; !names.TryAdd(unique, chat); i++)
                {
                    unique = $"{name} ({i})";
                }
            }
        }

        return names;
    }

    private (string Agent, string Model) AgentOf(ShownChat? shown)
    {
        if (shown is { IsMine: true })
        {
            _last = (shown.Agent, shown.Model);
        }

        if (shown != null)
        {
            return shown is { IsMine: true, IsAnswering: false } ? Suggested(shown.Agent, shown.Model) : (shown.Agent, shown.Model);
        }

        if (_last is { } last && chats!.Agents.Contains(last.Agent))
        {
            return Suggested(last.Agent, last.Model);
        }

        return Suggested(chats!.Agents[0], null);
    }

    /// <summary>The agent itself, or one that waits for a message while this one has no key.</summary>
    private (string Agent, string Model) Suggested(string agent, string? model)
    {
        var name = _isPicked ? agent : chats!.AgentFor(agent);
        return (name, name == agent && model != null ? model : chats!.ModelsOf(name).FirstOrDefault() ?? "");
    }

    /// <summary>Not asked on every frame, because that is a question to the system.</summary>
    private bool HasKey(ChatKey key)
    {
        if (_key.Name != key.Name || Environment.TickCount64 - LookEvery > _key.LookedAt)
        {
            try
            {
                _key = (key.Name, Environment.TickCount64, secrets!.Has(key.Name));
            }
            catch (LevelEditException)
            {
                // The next message says what is wrong.
                _key = (key.Name, Environment.TickCount64, true);
            }
        }

        return _key.Has;
    }

    private static string Money(decimal dollars)
    {
        return string.Create(CultureInfo.InvariantCulture, $"${dollars:0.00##}");
    }

    private string Text(string name, string english, params ReadOnlySpan<object> values)
    {
        // Not string.Format: a mistake in a translation must not end the panel.
        var text = texts?.Fetch($"chat.{name}", english) ?? english;
        for (var i = 0; i < values.Length; i++)
        {
            text = text.Replace($"{{{i}}}", values[i].ToString());
        }

        return text;
    }
}
