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

    private readonly Queue<(InputScriptFrame Frame, TaskCompletionSource Done, bool IsFromAgent)> _frames = [];
    private readonly object _gate = new();
    private TaskCompletionSource _done;
    private bool _isFromAgent;
    private int _framesSinceAgent = Echo;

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

    public void NextFrame()
    {
        _done?.TrySetResult();
        _done = null;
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

    public bool TryRelease()
    {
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
