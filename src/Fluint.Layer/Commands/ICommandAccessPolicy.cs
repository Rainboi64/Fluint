//
// ICommandAccessPolicy.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

namespace Fluint.Layer.Commands;

/// <summary>
///     Decides whether a caller may use a command. Kept apart from the gateway so the rule can be replaced
///     (a stricter one, one that asks the user) without touching how commands are listed and run.
/// </summary>
[Initialization(InitializationMethod.Singleton)]
public interface ICommandAccessPolicy : IModule
{
    /// <summary>
    ///     True when <paramref name="caller" /> may see and run <paramref name="command" />. Listing and
    ///     running ask the same question, so a command is never shown and then refused.
    /// </summary>
    bool IsAllowed(CommandCaller caller, CommandDescriptor command);
}
