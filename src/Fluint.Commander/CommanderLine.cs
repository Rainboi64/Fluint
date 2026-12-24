//
// CommanderLine.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Fluint.Layer.Approvals;
using Fluint.Layer.Chat;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Ecs;
using Fluint.Layer.Finding;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Commander;

/// <summary>The small line at the bottom: what came of what was chosen in the Commander, and what the agent answers.</summary>
public sealed class CommanderLine : IPanelOverlay
{
    private const int Longest = 110;

    private static readonly TimeSpan Fades = TimeSpan.FromSeconds(8);

    // The part of an answer that is searched for its first sentence, on each change while it is written.
    private const int Beginning = 600;

    private readonly IApprovalRequests? _approvals;
    private readonly InstancedView<IReadOnlyList<CommanderBox>> _box;
    private readonly IChats? _chats;
    private readonly ILocalizationManager? _texts;
    private readonly LevelWorkspace _workspace;
    private StableId _answer;
    private StableId _chat;
    private string _doing = "";
    private int _number;
    private Task<FoundOutcome>? _running;
    private Shown? _shown;
    private (long Version, StableId Answer) _shownFor;
    private FoundOutcome? _told;

    public CommanderLine(ModulePacket packet, LevelWorkspace workspace, IChats? chats = null, IApprovalRequests? approvals = null, IPanelLayout? layout = null,
        ILocalizationManager? texts = null)
    {
        (_workspace, _chats, _approvals, Layout, _texts) = (workspace, chats, approvals, layout, texts);
        _box = packet.ViewInstances<IReadOnlyList<CommanderBox>>(modules => [.. modules.OfType<CommanderBox>()]);
    }

    internal IPanelLayout? Layout
    {
        get;
    }

    private ChatWorld World => _workspace.Chats;

    private bool IsWaitingForPerson => _approvals?.Requests.Any(request => request.State == ApprovalState.Waiting) == true;

    public string Id => "commander.line";

    public string Title => _texts.Text("line", "Last command and answer");

    public bool IsOpen
    {
        get
        {
            Look();
            return _told != null || _running != null || _shown != null;
        }
    }

    public OverlayPlace Place
    {
        get
        {
            Look();
            var stays = _told == null && (_running != null || _shown is { IsWorking: true } or { IsQuestion: true } || (_shown != null && IsWaitingForPerson));
            var mark = _told is { } told ? told.IsProblem ? ThemeColor.Problem : ThemeColor.Pending
                : _shown is { Failure: not null, IsStopped: false } ? ThemeColor.Problem
                : _running != null || _shown is { IsWorking: true } ? ThemeColor.Accent : ThemeColor.Pending;
            return new OverlayPlace(OverlayEdge.Bottom, 18, 0)
            {
                Fades = stays ? null : Fades, Mark = mark, News = $"{_number} {stays} {_shown}"
            };
        }
    }

    public void Open()
    {
        // It is there when there is something to say.
    }

    public void Close()
    {
        if (_told != null && (_running != null || _shown is { IsWorking: true }))
        {
            // The agent is still at work: what was told went away, and what it does comes back.
            _told = null;
            return;
        }

        (_told, _running, _answer, _shown) = (null, null, StableId.None, null);
    }

    /// <summary>Says something until it fades.</summary>
    internal void Tell(FoundOutcome outcome)
    {
        _told = outcome.Text.Length > 0 ? outcome : null;
        _number++;
    }

    /// <summary>Shows what was chosen until it is done, and then what came of it.</summary>
    internal void Follow(string what, Task<FoundOutcome> doing)
    {
        if (doing.IsCompleted)
        {
            Tell(doing.Result);
            return;
        }

        (_told, _doing, _running) = (null, what, doing);
        _number++;
    }

    /// <summary>Shows an answer of an agent while it is written, and what came of it.</summary>
    internal void Follow(StableId chat, StableId answer)
    {
        (_told, _chat, _answer) = (null, chat, answer);
        _number++;
    }

    public void Draw(IPanelUi ui)
    {
        ArgumentNullException.ThrowIfNull(ui);
        Look();
        using (ui.PersonOnly())
        using (ui.Line())
        {
            if (_told is { } told)
            {
                ui.Text(told.Text.Short(Longest * 2), told.IsProblem ? ThemeColor.Problem : ThemeColor.Text);
            }
            else if (_running != null)
            {
                ui.Text(_texts.Text("running", "Running {0}…", _doing));
            }
            else if (_shown is { } shown)
            {
                DrawAnswer(ui, shown);
            }
        }
    }

    private void DrawAnswer(IPanelUi ui, Shown shown)
    {
        var hint = _texts.Text("line.open", "Opens the whole chat");
        var isAsked = shown.IsWorking && IsWaitingForPerson;
        var text = isAsked ? _texts.Text("line.question", "The agent waits for your answer to a question")
            : shown.Failure ?? (shown.Text.Length > 0 ? shown.Text : _texts.Text("line.done", "Done"));
        if (ui.Link("open", text, shown is { Failure: not null, IsStopped: false } ? ThemeColor.Problem : ThemeColor.Text, hint))
        {
            new Conversation(_workspace, _chats, null, _texts).Show(_chat, Layout);
            if (!shown.IsWorking)
            {
                Close();
                return;
            }
        }

        if (shown.IsWorking)
        {
            using (ui.Disabled(shown.IsStopping))
            {
                if (ui.Link("stop", shown.IsStopping ? _texts.Text("line.stopping", "Stopping…") : _texts.Text("line.stop", "Stop")))
                {
                    Try(() => _chats?.Stop(_chat));
                }
            }

            return;
        }

        if (shown.Changes > 0)
        {
            ui.Text(shown.Changes == 1 ? _texts.Text("line.change", "1 change") : _texts.Text("line.changes", "{0} changes", shown.Changes), ThemeColor.Muted);
            if (shown.CanUndo && ui.Link("undo", _texts.Text("line.undo", "Undo"), hint: _texts.Text("line.undo.hint", "Takes back everything this answer changed")))
            {
                var answer = _answer;
                Try(() =>
                {
                    var notes = _chats!.Undo(answer);
                    Close();
                    Tell(new FoundOutcome(notes.Count > 0 ? string.Join(' ', notes) : _texts.Text("line.undone", "Taken back.")));
                });
                return;
            }
        }

        if (ui.Link("reply", _texts.Text("line.reply", "Reply")))
        {
            _box.Value.FirstOrDefault()?.OpenFor(_chat);
        }

        // One that fades by itself needs no such thing.
        if (shown.IsQuestion && ui.Link("close", _texts.Text("line.close", "Close"), ThemeColor.Muted))
        {
            Close();
        }
    }

    private void Try(Action action)
    {
        try
        {
            action();
        }
        catch (LevelEditException exception)
        {
            Tell(new FoundOutcome(exception.Hint == null ? exception.Message : $"{exception.Message} {exception.Hint}", true));
        }
    }

    // Takes in what happened since the last frame.
    private void Look()
    {
        if (_running is { IsCompleted: true } done)
        {
            _running = null;
            Tell(done.Result);
        }

        if (_answer.IsNone)
        {
            _shown = null;
            return;
        }

        lock (World.Gate)
        {
            var now = (World.Version, _answer);
            if (now != _shownFor || _shown == null)
            {
                (_shown, _shownFor) = (Read(), now);
            }
        }

        // The chat was deleted, or another project was opened.
        _answer = _shown == null ? StableId.None : _answer;
    }

    private Shown? Read()
    {
        if (World.Get<Message>(_answer) is not { } message)
        {
            return null;
        }

        var children = World.ChildrenOf(_answer);
        var changes = children.Select(child => World.Get<LevelChange>(child)).Where(change => change is { IsUndone: false }).ToList();
        var failure = World.Get<Failed>(_answer)?.Reason;
        if (!World.Has<Answering>(_answer))
        {
            var text = message.Text.TrimEnd();
            return new Shown(false, false, text[..Math.Min(text.Length, Beginning)].FirstSentence(Longest), failure?.Short(Longest), failure == ChatWorld.Stopped,
                changes.Count, changes.Any(change => change!.Value.Step != null), failure == null && (text.EndsWith('?') || text.EndsWith('؟')));
        }

        var call = children.Select(child => World.Get<ToolCall>(child)).LastOrDefault(call => call is { State: ToolCallState.Running });
        var doing = call is { } running ? _texts.Text("line.runs", "The agent runs {0}…", running.Command) : _texts.Text("line.thinks", "The agent is thinking…");
        return new Shown(true, World.Has<StopRequested>(_chat), doing, null, false, changes.Count, false, false);
    }

    private sealed record Shown(bool IsWorking, bool IsStopping, string Text, string? Failure, bool IsStopped, int Changes, bool CanUndo, bool IsQuestion);
}
