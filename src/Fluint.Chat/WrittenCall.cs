//
// WrittenCall.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text;
using System.Threading;
using Fluint.Layer.Chat;
using Fluint.Layer.Commands;
using Fluint.Layer.Ecs;

namespace Fluint.Chat;

/// <summary>A call that the module is writing. It arrives on any thread; <see cref="Take" /> brings it to the main thread, where the rest is used.</summary>
internal sealed class WrittenCall(RunningAnswer answer, Lock gate, CommandDraft draft) : ICallDraft
{
    private readonly StringBuilder _new = new();
    private bool _isGivenUp;

    public CommandDraft Draft => draft;

    /// <summary>What stands for it in the chat, once it does.</summary>
    public StableId Id
    {
        get;
        set;
    }

    /// <summary>The name of the parameter that is a list, or null when the command has none.</summary>
    public string? List
    {
        get;
        set;
    }

    /// <summary>Whether the call has come. What was shown of it stays until it has run.</summary>
    public bool HasCome
    {
        get;
        set;
    }

    /// <summary>Whether somebody may show what it would do.</summary>
    public bool IsShown
    {
        get;
        set;
    }

    /// <summary>Whether the last preview had more to show.</summary>
    public bool HasMore
    {
        get;
        set;
    }

    public void Write(string more)
    {
        lock (gate)
        {
            if (_isGivenUp || string.IsNullOrEmpty(more))
            {
                return;
            }

            _new.Append(more);
        }

        answer.Post();
    }

    public void Dispose()
    {
        lock (gate)
        {
            _isGivenUp = true;
        }

        answer.Post();
    }

    /// <summary>Adds to <see cref="Draft" /> what has arrived.</summary>
    /// <returns>Whether that was anything, and whether the call will not come.</returns>
    public (bool IsNew, bool IsGivenUp) Take()
    {
        string more;
        bool isGivenUp;
        lock (gate)
        {
            (more, isGivenUp) = (_new.ToString(), _isGivenUp);
            _new.Clear();
        }

        draft.Input.Write(more);
        return (more.Length > 0, isGivenUp);
    }
}
