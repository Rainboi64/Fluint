//
// ICommandAuditLog.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;

namespace Fluint.Layer.Commands;

/// <summary>
///     The record of every call that came through the gateway: who asked for what, with which arguments,
///     whether it was allowed and how it ended. An audit log is append-only: entries are added and never
///     changed, so it can be trusted afterwards to say what happened.
/// </summary>
[Initialization(InitializationMethod.Singleton)]
public interface ICommandAuditLog : IModule
{
    /// <summary>Adds one entry. Safe to call from several threads.</summary>
    void Record(CommandAuditEntry entry);
}

public enum CommandAuditOutcome
{
    /// <summary>The policy allowed the call and the command ran (see <see cref="CommandAuditEntry.Status" /> for how it ended).</summary>
    Ran,

    /// <summary>The command exists but the policy refused this caller.</summary>
    Denied,

    /// <summary>No command has that name.</summary>
    Unknown
}

/// <summary>One line of the audit log.</summary>
public sealed record CommandAuditEntry
{
    public required DateTimeOffset Time
    {
        get;
        init;
    }

    public required CommandCaller Caller
    {
        get;
        init;
    }

    public required string Command
    {
        get;
        init;
    }

    /// <summary>The command's access level, or null when no such command exists.</summary>
    public CommandAccess? Access
    {
        get;
        init;
    }

    /// <summary>The arguments as JSON text, as the caller sent them (cut off when very long).</summary>
    public string Arguments
    {
        get;
        init;
    }

    public required CommandAuditOutcome Outcome
    {
        get;
        init;
    }

    /// <summary>How the command ended, when it ran.</summary>
    public CommandStatus? Status
    {
        get;
        init;
    }

    /// <summary>The failure message, when there was one.</summary>
    public string Error
    {
        get;
        init;
    }

    public double DurationMilliseconds
    {
        get;
        init;
    }
}
