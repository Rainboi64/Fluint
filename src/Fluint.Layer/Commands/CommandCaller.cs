//
// CommandCaller.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Miscellaneous;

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

    /// <summary>
    ///     Whether it is the person at the screen of the editor. What they change is then a step in the undo list of the editor, beside
    ///     what they do with the mouse, and not in one of its own as for the console.
    /// </summary>
    public bool IsAtScreen
    {
        get;
        private init;
    }

    /// <summary>The person at the screen, who uses a command from the editor itself. Trusted, like the console.</summary>
    /// <param name="name">What the audit log calls them.</param>
    public static CommandCaller Person(string name)
    {
        return new CommandCaller(CommandCallerKind.Console, name, null) { IsAtScreen = true };
    }

    /// <summary>The most characters of an agent's name.</summary>
    public const int LongestName = 40;

    /// <summary>An agent under the name it gave itself, on one line and not too long.</summary>
    public static CommandCaller Agent(string name, string session)
    {
        // The session stands in parentheses behind the name. A name that brings its own could pass for somebody else.
        var shown = OneLine.Of(name?.Replace('(', ' ').Replace(')', ' '), LongestName);
        return new CommandCaller(CommandCallerKind.Agent, shown.Length == 0 ? "unknown" : shown, session);
    }

    public override string ToString()
    {
        return Session is null ? Name : $"{Name} ({Session})";
    }
}
