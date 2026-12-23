//
// ICommandRunner.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System.Collections.Generic;
using System.Text.Json;

namespace Fluint.Layer.Commands;

/// <summary>
///     Finds a command by name, binds the caller's arguments to its parameters and runs it on the thread the
///     command asked for. Everything that runs a command goes through here: the console, scripts, and the
///     command gateway that serves agents.
/// </summary>
/// <remarks>
///     The runner does not decide who is allowed to run what. It serves callers that are already trusted;
///     a gateway with an access policy belongs in front of it for callers that are not.
/// </remarks>
[Initialization(InitializationMethod.Scoped)]
public interface ICommandRunner : IModule
{
    /// <summary>Every command this runner knows, sorted by name.</summary>
    IReadOnlyList<CommandDescriptor> Commands
    {
        get;
    }

    /// <summary>Looks a command up by name; case does not matter.</summary>
    bool TryGetCommand(string name, out CommandDescriptor descriptor);

    void Add(ICommand command);

    /// <summary>
    ///     Runs a command with the words typed after its name. See <see cref="CommandBinder.FromTokens" /> for
    ///     how words become arguments.
    /// </summary>
    /// <returns>
    ///     The command's result. A failure (unknown command, bad arguments, an exception inside the command)
    ///     comes back as a result with <see cref="CommandStatus.Failure" />; this method does not throw.
    /// </returns>
    CommandResult Run(string name, IReadOnlyList<string> tokens);

    /// <summary>
    ///     Runs a command with arguments given as a JSON object, one property per parameter.
    /// </summary>
    /// <inheritdoc cref="Run(string, IReadOnlyList{string})" path="/returns" />
    CommandResult Run(string name, JsonElement arguments);
}
