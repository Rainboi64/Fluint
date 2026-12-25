//
// RunningAnswer.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Fluint.Layer.Chat;
using Fluint.Layer.Commands;
using Fluint.Layer.Ecs;

namespace Fluint.Chat;

/// <summary>What the module gets. It only passes on: <see cref="Chats" /> changes the components.</summary>
internal sealed class RunningAnswer(Chats chats, StableId chat, StableId id, CommandCaller caller, string question,
    IReadOnlyList<StableId> attached, LookingAt? looking, IReadOnlyList<ChatTurn> before, string model) : IAnswer
{
    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private readonly StringBuilder _text = new();
    private readonly List<WrittenCall> _written = [];
    private bool _isOver;
    private int _isPosted;
    private decimal _spent;

    public StableId Chat => chat;

    public StableId Id => id;

    public CommandCaller Caller => caller;

    public CancellationToken Stopping => _stop.Token;

    /// <summary>The module's own work. The text is why it failed, or null.</summary>
    public Task<string?> Work
    {
        get;
        set;
    } = Task.FromResult<string?>(null);

    /// <summary>Why it was stopped, once it was.</summary>
    public string? StopReason
    {
        get;
        private set;
    }

    /// <summary>Waits for a module that does not stop by itself.</summary>
    public Timer? Patience
    {
        get;
        set;
    }

    public bool IsOver
    {
        get
        {
            lock (_gate)
            {
                return _isOver;
            }
        }
    }

    public string Question => question;

    public IReadOnlyList<StableId> Attached => attached;

    public LookingAt? LookingAt => looking;

    public IReadOnlyList<ChatTurn> Before => before;

    public string Model => model;

    public IReadOnlyList<GatewayCommand> Commands => chats.CommandsFor(this);

    public void Write(string text)
    {
        lock (_gate)
        {
            if (_isOver || string.IsNullOrEmpty(text))
            {
                return;
            }

            _text.Append(text);
        }

        Post();
    }

    public void Spent(decimal dollars)
    {
        lock (_gate)
        {
            if (_isOver || dollars <= 0)
            {
                return;
            }

            _spent += dollars;
        }

        Post();
    }

    public ICallDraft Draft(string command)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        var call = new WrittenCall(this, _gate, new CommandDraft(caller, command));
        lock (_gate)
        {
            if (_isOver)
            {
                return call;
            }

            _written.Add(call);
        }

        Post();
        return call;
    }

    /// <summary>The calls that are being written, oldest first.</summary>
    public IReadOnlyList<WrittenCall> Written
    {
        get
        {
            lock (_gate)
            {
                return [.. _written];
            }
        }
    }

    /// <summary>The call has come or never will.</summary>
    public void Forget(WrittenCall call)
    {
        lock (_gate)
        {
            _written.Remove(call);
        }
    }

    public async Task<string> Run(string command, string input)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        await _oneAtATime.WaitAsync(Stopping).ConfigureAwait(false);
        try
        {
            return await chats.RunAsync(this, command, input ?? "").ConfigureAwait(false);
        }
        finally
        {
            _oneAtATime.Release();
        }
    }

    public CommandResult Include(CommandCaller by, CommandDescriptor command, string input, Func<CommandResult> run)
    {
        ArgumentNullException.ThrowIfNull(by);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(run);
        _oneAtATime.Wait(Stopping);
        try
        {
            return chats.NoteAsync(this, by, command.Name, input ?? "", command.Thread, run).GetAwaiter().GetResult();
        }
        finally
        {
            _oneAtATime.Release();
        }
    }

    /// <summary>What there is so far.</summary>
    public (string Text, decimal Spent) Take()
    {
        lock (_gate)
        {
            return (_text.ToString(), _spent);
        }
    }

    public void Stop(string reason)
    {
        StopReason ??= reason;

        // Not Cancel: that would run code of the module right here.
        _ = _stop.CancelAsync();
    }

    public void End()
    {
        lock (_gate)
        {
            _isOver = true;
        }

        Patience?.Dispose();
        _ = _stop.CancelAsync();
    }

    // However many pieces arrive in a frame, the text is changed once.
    internal void Post()
    {
        if (Interlocked.Exchange(ref _isPosted, 1) == 0)
        {
            chats.Post(() =>
            {
                Volatile.Write(ref _isPosted, 0);
                chats.Update(this);
            });
        }
    }
}
