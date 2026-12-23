//
// InputScript.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.API.Common.Input;

public sealed class InputScript : IInputScript
{
    private readonly Queue<(InputScriptFrame Frame, TaskCompletionSource Done)> _frames = [];
    private readonly object _gate = new();
    private TaskCompletionSource _done;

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

        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            for (var i = 0; i < frames.Count; i++)
            {
                _frames.Enqueue((frames[i], i == frames.Count - 1 ? done : null));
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
                (Current, _done) = next;
            }
            else if (Current is { } last && (last.Scroll != Vector2.Zero || last.Text.Length > 0 || !last.Gestures.IsEmpty))
            {
                // Buttons stay down, but the wheel does not go on turning.
                Current = last with { Scroll = Vector2.Zero, Text = "", Gestures = default };
            }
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
