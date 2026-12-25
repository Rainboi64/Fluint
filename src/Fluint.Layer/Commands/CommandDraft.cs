//
// CommandDraft.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;

namespace Fluint.Layer.Commands;

/// <summary>A call that a caller is still writing: which command, and the arguments so far.</summary>
/// <remarks>It has not happened, and maybe never will. Whoever knows the command can show what would come of it, see <see cref="ICommandPreview" />.</remarks>
public sealed class CommandDraft(CommandCaller caller, string command)
{
    /// <summary>In whose name the call will run.</summary>
    public CommandCaller Caller
    {
        get;
    } = caller ?? throw new ArgumentNullException(nameof(caller));

    /// <summary>For example <c>level-edit</c>.</summary>
    public string Command
    {
        get;
    } = command ?? throw new ArgumentNullException(nameof(command));

    /// <summary>The arguments as JSON, as far as they are written.</summary>
    public UnfinishedJson Input
    {
        get;
    } = new();

    /// <summary>The call has come, or never will. Nobody shows it any more.</summary>
    public bool IsOver
    {
        get;
        set;
    }
}
