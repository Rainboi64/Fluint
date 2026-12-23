//
// CommandCaller.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

namespace Fluint.Layer.Commands;

public enum CommandCallerKind
{
    /// <summary>The person at the keyboard, typing into Fluint's own console. Trusted.</summary>
    Console,

    /// <summary>A program acting for someone: an AI agent connected through the MCP server, for example.</summary>
    Agent
}

/// <summary>
///     Who is asking for a command to run. Every call through <see cref="ICommandGateway" /> carries one, so
///     the access policy can decide by caller and the audit log can say who did what.
/// </summary>
/// <remarks>
///     It is a value, not a service: plain data that travels with one call. That is why it is a record and
///     has no <see cref="InitializationAttribute" /> lifetime, unlike the gateway, the policy and the log.
/// </remarks>
/// <param name="Kind">What sort of caller this is. The access policy starts from this.</param>
/// <param name="Name">
///     What the caller calls itself ("claude-code"). For an agent this is self-reported, so it is a label for
///     the log and never a reason to trust the caller more.
/// </param>
/// <param name="Session">
///     One connection or conversation of that caller, so its calls can be told apart from another one's.
///     Null when there is no such thing (the console).
/// </param>
public sealed record CommandCaller(CommandCallerKind Kind, string Name, string Session)
{
    public static CommandCaller Console
    {
        get;
    } = new(CommandCallerKind.Console, "console", null);

    public static CommandCaller Agent(string name, string session)
    {
        return new CommandCaller(CommandCallerKind.Agent, string.IsNullOrWhiteSpace(name) ? "unknown" : name, session);
    }

    public override string ToString()
    {
        return Session is null ? Name : $"{Name} ({Session})";
    }
}
