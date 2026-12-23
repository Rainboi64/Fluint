//
// WorkOrigin.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;

namespace Fluint.Layer.Work;

/// <summary>
///     What kind of party asked for a job.
/// </summary>
public enum WorkOriginKind
{
    /// <summary>Fluint itself, for example a repeating job a module set up.</summary>
    System,

    /// <summary>A person using the editor's windows.</summary>
    Person,

    /// <summary>A command typed at the console or run from a script.</summary>
    Console,

    /// <summary>An AI agent.</summary>
    Agent
}

/// <summary>
///     Who asked for a job. Every job has one, so a panel can show "yours", "the assistant's" and, in a shared
///     session, "somebody else's", and one party's jobs can be listed or cancelled together.
/// </summary>
/// <param name="Kind">What kind of party it was.</param>
/// <param name="Name">Which one: a user name, the name of an agent, the name of a module. May be null.</param>
/// <param name="SessionId">
///     Groups the jobs of one session: a chat with the assistant, one run of the console, one multiplayer
///     participant. May be null.
/// </param>
/// <remarks>
///     This is a label, not a permission. It is whatever the caller wrote, so never decide what a job may do
///     from it.
/// </remarks>
public sealed record WorkOrigin(WorkOriginKind Kind, string Name = null, string SessionId = null)
{
    // One per process: the console has no session of its own to name.
    private static readonly string ProcessSession = $"console-{Environment.ProcessId}";

    /// <summary>Fluint itself; <paramref name="module" /> says which part of it.</summary>
    public static WorkOrigin System(string module)
    {
        return new WorkOrigin(WorkOriginKind.System, module);
    }

    /// <summary>The console of this process.</summary>
    public static WorkOrigin Console { get; } = new(WorkOriginKind.Console, Environment.UserName, ProcessSession);
}
