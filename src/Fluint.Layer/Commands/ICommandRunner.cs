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
///     <para>
///         The runner keeps no state: it asks <see cref="ICommandRegistry" /> which commands exist at the
///         moment of each call. That is why it does not matter that everyone who needs a runner gets a new
///         one; they all look at the same registry.
///     </para>
///     <para>
///         The runner does not decide who is allowed to run what. It serves callers that are already trusted;
///         <see cref="ICommandGateway" /> is the door for callers that are not.
///     </para>
/// </remarks>
[Initialization(InitializationMethod.Transient)]
public interface ICommandRunner : IModule
{
    /// <summary>
    ///     Runs a command with the words typed after its name. See <see cref="CommandBinder.FromTokens" /> for
    ///     how words become arguments.
    /// </summary>
    /// <param name="name">The command's name.</param>
    /// <param name="tokens">The words after the name.</param>
    /// <param name="context">
    ///     Who is calling. Leave it out inside a command: the call is then made for the caller of the command
    ///     that is running (see <see cref="CommandContext.Run(string, IReadOnlyList{string})" />), which
    ///     includes the access check. Outside any command, leaving it out means the console.
    /// </param>
    /// <returns>
    ///     The command's result. A failure (unknown command, bad arguments, an exception inside the command)
    ///     comes back as a result with <see cref="CommandStatus.Failure" />; this method does not throw.
    /// </returns>
    CommandResult Run(string name, IReadOnlyList<string> tokens, CommandContext context = null);

    /// <summary>
    ///     Runs a command with arguments given as a JSON object, one property per parameter.
    /// </summary>
    /// <inheritdoc cref="Run(string, IReadOnlyList{string})" path="/returns" />
    CommandResult Run(string name, JsonElement arguments, CommandContext context = null);
}
