//
// ApprovalRequests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Fluint.Layer.Approvals;
using Fluint.Layer.Commands;
using Fluint.Layer.Input;

namespace Fluint.SDK.Base;

/// <summary>Keeps the questions and decides whose answers count. The window only draws them.</summary>
/// <param name="script">Optional: without scripted input every click is the person's.</param>
public sealed class ApprovalRequests(IInputScript? script = null) : IApprovalRequests
{
    // Enough to look up how the last ones went; a program that asks all day must not fill the memory.
    private const int Kept = 50;

    private readonly List<Entry> _entries = [];
    private readonly Lock _gate = new();
    private int _lastId;
    private int _windows;

    public bool CanAsk
    {
        get
        {
            lock (_gate)
            {
                return _windows > 0;
            }
        }
    }

    // A command has a context, also one that the person typed: an answer is a click in the window and nothing else.
    public bool CanAnswer => CommandContext.Current is null && script is not { IsAgentPlaying: true };

    public IReadOnlyList<ApprovalRequest> Requests
    {
        get
        {
            lock (_gate)
            {
                return [.. _entries.Select(entry => entry.Request)];
            }
        }
    }

    public ApprovalRequest Ask(ApprovalQuestion question, Func<ApprovalOutcome> run)
    {
        ArgumentNullException.ThrowIfNull(question);
        ArgumentNullException.ThrowIfNull(run);

        lock (_gate)
        {
            foreach (var older in _entries.Where(entry => entry.Request.State == ApprovalState.Waiting
                                                          && entry.Request.Question.Kind == question.Kind
                                                          && entry.Request.Question.Subject == question.Subject))
            {
                older.End(ApprovalState.Withdrawn, "A newer request took its place.");
            }

            var added = new Entry(new ApprovalRequest(++_lastId, question, ApprovalState.Waiting), run);
            if (_windows == 0)
            {
                added.End(ApprovalState.Refused, "Nobody can be asked: this needs the window of the map editor, where a person answers.");
            }

            _entries.Add(added);
            while (_entries.Count > Kept && _entries.FindIndex(entry => entry.IsOver) is >= 0 and var oldest)
            {
                _entries.RemoveAt(oldest);
            }

            return added.Request;
        }
    }

    public ApprovalRequest? Find(int id)
    {
        lock (_gate)
        {
            return Get(id)?.Request;
        }
    }

    public IDisposable ShowQuestions()
    {
        lock (_gate)
        {
            _windows++;
        }

        return new Window(this);
    }

    public bool Allow(int id)
    {
        Func<ApprovalOutcome> run;
        lock (_gate)
        {
            if (!CanAnswer || Get(id) is not { Request.State: ApprovalState.Waiting, Action: { } action } entry)
            {
                return false;
            }

            // Taken out here, so that a second yes finds nothing to run.
            run = action;
            entry.End(ApprovalState.Running, "");
        }

        _ = Task.Run(() => Finish(id, Try(run), ApprovalState.Done));
        return true;
    }

    public bool Refuse(int id, string? reason = null)
    {
        lock (_gate)
        {
            if (!CanAnswer || Get(id) is not { Request.State: ApprovalState.Waiting } entry)
            {
                return false;
            }

            entry.End(ApprovalState.Refused, string.IsNullOrWhiteSpace(reason)
                ? "The person said no."
                : $"The person said no: {reason.Trim()}");
            return true;
        }
    }

    public bool Undo(int id)
    {
        Func<ApprovalOutcome> undo;
        lock (_gate)
        {
            if (!CanAnswer || Get(id) is not { Request: { State: ApprovalState.Done, CanUndo: true }, Action: { } action } entry)
            {
                return false;
            }

            undo = action;
            entry.End(ApprovalState.Running, "");
        }

        _ = Task.Run(() => Finish(id, Try(undo), ApprovalState.Undone));
        return true;
    }

    private static ApprovalOutcome Try(Func<ApprovalOutcome> action)
    {
        try
        {
            return action();
        }
        catch (Exception exception)
        {
            return new ApprovalOutcome(false, exception.Message);
        }
    }

    private void Finish(int id, ApprovalOutcome outcome, ApprovalState success)
    {
        lock (_gate)
        {
            var entry = Get(id)!; // Only those that are over are dropped, and this one was running.
            entry.End(outcome.Ok ? success : ApprovalState.Failed, outcome.Text);
            if (outcome is { Ok: true, Undo: { } undo })
            {
                entry.Action = undo;
                entry.Request = entry.Request with { CanUndo = true };
            }
        }
    }

    private Entry? Get(int id)
    {
        return _entries.Find(entry => entry.Request.Id == id);
    }

    private void Close()
    {
        lock (_gate)
        {
            if (--_windows > 0)
            {
                return;
            }

            foreach (var entry in _entries.Where(entry => entry.Request.State == ApprovalState.Waiting))
            {
                entry.End(ApprovalState.Refused, "The window was closed before the person answered.");
            }
        }
    }

    private sealed class Entry(ApprovalRequest request, Func<ApprovalOutcome> action)
    {
        public ApprovalRequest Request
        {
            get;
            set;
        } = request;

        /// <summary>What the next yes runs: first the action, then its undo. Null when there is nothing left to run.</summary>
        public Func<ApprovalOutcome>? Action
        {
            get;
            set;
        } = action;

        public bool IsOver => Request.State is not (ApprovalState.Waiting or ApprovalState.Running);

        public void End(ApprovalState state, string text)
        {
            Request = Request with { State = state, Text = text, CanUndo = false };
            Action = null;
        }
    }

    private sealed class Window(ApprovalRequests owner) : IDisposable
    {
        private ApprovalRequests? _owner = owner;

        public void Dispose()
        {
            Interlocked.Exchange(ref _owner, null)?.Close();
        }
    }
}
