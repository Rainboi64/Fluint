//
// InputScript.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Fluint.Layer.Commands;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.API.Common.Input;

public sealed class InputScript : IInputScript
{
    // The UI hears about a click a few frames after it was played. Counted in frames, so that it also holds when they are slow.
    private const int Echo = 30;

    // Somebody who takes over presses a key or a button for about so many frames. It has done what it was for, so nobody else hears of it.
    private const int LettingGo = 15;

    private readonly Queue<(InputScriptFrame Frame, TaskCompletionSource Done, bool IsFromAgent)> _frames = [];
    private readonly object _gate = new();
    private TaskCompletionSource _done;
    private bool _isFromAgent;
    private int _framesSinceAgent = Echo;
    private Leader _leader;
    private int _lettingGo;

    public bool IsEnabled
    {
        get;
        set;
    }

    public InputScriptFrame Current
    {
        get;
        private set;
    }

    public InputScriptFrame Previous
    {
        get;
        private set;
    }

    public bool IsAgentPlaying
    {
        get
        {
            lock (_gate)
            {
                return _framesSinceAgent < Echo;
            }
        }
    }

    public Task PlayAsync(IReadOnlyList<InputScriptFrame> frames)
    {
        if (!IsEnabled)
        {
            throw new InvalidOperationException("Scripted input is off. Start the editor with --scripted-input.");
        }

        if (frames.Count == 0)
        {
            return Task.CompletedTask;
        }

        // Decided here and not by the caller, so that no command can forget it or claim something else.
        var isFromAgent = CommandContext.Current is not { Caller.Kind: CommandCallerKind.Console };
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            for (var i = 0; i < frames.Count; i++)
            {
                _frames.Enqueue((frames[i], i == frames.Count - 1 ? done : null, isFromAgent));
            }
        }

        return done.Task;
    }

    public IDisposable Lead(Func<InputScriptFrame> next, Action taken)
    {
        ArgumentNullException.ThrowIfNull(next);
        _lettingGo = 0;
        return _leader = new Leader(this, next, taken);
    }

    public void NextFrame()
    {
        _done?.TrySetResult();
        _done = null;
        if (_leader != null || _lettingGo > 0)
        {
            Follow();
            return;
        }

        lock (_gate)
        {
            Previous = Current;
            if (_frames.TryDequeue(out var next))
            {
                // Before the first script nothing was held, so a key in its first frame is a new press.
                Previous ??= next.Frame with { Keys = new HashSet<Key>(), Buttons = new HashSet<MouseButton>() };
                (Current, _done, _isFromAgent) = next;
            }
            else if (Current is { } last && (last.Scroll != Vector2.Zero || last.Text.Length > 0 || !last.Gestures.IsEmpty))
            {
                // Buttons stay down, but the wheel does not go on turning.
                Current = last with { Scroll = Vector2.Zero, Text = "", Gestures = default };
            }

            _framesSinceAgent = Current != null && _isFromAgent ? 0 : Math.Min(_framesSinceAgent + 1, Echo);
        }
    }

    // What is still waiting to be played comes after whoever leads.
    private void Follow()
    {
        var last = Current;
        var next = _leader?.Next();
        if (_leader != null && next == null)
        {
            _leader = null;
        }
        else if (_leader == null && --_lettingGo > 0)
        {
            next = last;
        }

        Current = next;
        Previous = next == null ? null : last ?? next with { Keys = new HashSet<Key>(), Buttons = new HashSet<MouseButton>() };
        lock (_gate)
        {
            _framesSinceAgent = _leader != null ? 0 : Math.Min(_framesSinceAgent + 1, Echo);
        }
    }

    // Nothing is held any more.
    private void LetGo(int frames)
    {
        _leader = null;
        _lettingGo = Current == null ? 0 : frames;
        Current = Current == null ? null : Current with { Keys = new HashSet<Key>(), Buttons = new HashSet<MouseButton>(), Scroll = Vector2.Zero, Text = "", Gestures = default };
    }

    private sealed class Leader(InputScript script, Func<InputScriptFrame> next, Action taken) : IDisposable
    {
        public InputScriptFrame Next()
        {
            return next();
        }

        public void Taken()
        {
            script.LetGo(LettingGo);
            taken?.Invoke();
        }

        public void Dispose()
        {
            if (script._leader == this)
            {
                script.LetGo(1);
            }
        }
    }

    public bool TryRelease()
    {
        if (_leader is { } leader)
        {
            leader.Taken();
            return false;
        }

        if (_lettingGo > 0)
        {
            return false;
        }

        lock (_gate)
        {
            if (_frames.Count > 0 || _done != null || Current is { Keys.Count: > 0 } or { Buttons.Count: > 0 })
            {
                return false;
            }

            Current = Previous = null;
            return true;
        }
    }
}
