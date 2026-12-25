//
// ICommandGateway.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;

namespace Fluint.Layer.Commands;

/// <summary>
///     The one door through which anything outside the console reaches Fluint's commands. It answers two
///     questions for a caller: "what may I run?" and "run this". Every call is checked against the
///     <see cref="ICommandAccessPolicy" />, executed by the <see cref="ICommandRunner" /> (so the threading
///     rules are the same as for the console) and written to the <see cref="ICommandAuditLog" />.
/// </summary>
/// <remarks>
///     A server that exposes Fluint to the outside (see <see cref="ICommandServer" />) talks to this interface
///     and to nothing else. It never sees the runner or a command object, so it cannot go around the policy.
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface ICommandGateway : IModule
{
    /// <summary>
    ///     Raised when the set of commands changed (see <see cref="ICommandRegistry.Changed" />), so what
    ///     <see cref="List" /> returns may be different now. A server passes this on to its clients.
    /// </summary>
    event Action CommandsChanged;

    /// <summary>
    ///     The commands <paramref name="caller" /> may run, sorted by name, each with the JSON Schema of its
    ///     arguments. A command the caller may not run is not in the list at all: it is hidden, not greyed out.
    /// </summary>
    IReadOnlyList<GatewayCommand> List(CommandCaller caller);

    /// <summary>
    ///     Runs a command with arguments given as a JSON object (one property per parameter).
    /// </summary>
    /// <param name="caller">Who asks.</param>
    /// <param name="name">The command.</param>
    /// <param name="arguments">Its arguments.</param>
    /// <param name="cancellation">Cancelled when nobody waits for the answer any more, see <see cref="CommandContext.Cancellation" />.</param>
    /// <returns>
    ///     The command's result. A refusal comes back as a failure, worded the same for a command that does
    ///     not exist and for one the caller may not use, so the answer does not reveal which hidden commands
    ///     exist. This method does not throw.
    /// </returns>
    CommandResult Invoke(CommandCaller caller, string name, JsonElement arguments, CancellationToken cancellation = default);

    /// <summary>Runs a command with the words a person typed after its name.</summary>
    /// <inheritdoc cref="Invoke(CommandCaller, string, JsonElement, CancellationToken)" path="/returns" />
    CommandResult Invoke(CommandCaller caller, string name, IReadOnlyList<string> tokens, CancellationToken cancellation = default);

    /// <summary>
    ///     Lets somebody stand around every command that <paramref name="caller" /> runs from now on, for example to note what a
    ///     connected agent does for a chat. It changes no rights: only what the policy allows gets there. Who followed this caller
    ///     before does not any more.
    /// </summary>
    /// <returns>Dispose it to stop following.</returns>
    IDisposable Follow(CommandCaller caller, ICommandFollower follower);

    /// <summary>For a server: this caller has disconnected. Whoever follows them hears it.</summary>
    void Leave(CommandCaller caller);
}

/// <summary>Stands around the commands of one caller. See <see cref="ICommandGateway.Follow" />.</summary>
public interface ICommandFollower
{
    /// <summary>Called instead of the command, on the thread that asked for it. Not for commands which a command runs itself.</summary>
    /// <param name="command">What was asked for.</param>
    /// <param name="arguments">The arguments as JSON, or null.</param>
    /// <param name="run">Runs the command and returns its result.</param>
    /// <returns>What the caller gets.</returns>
    CommandResult Run(CommandDescriptor command, string arguments, Func<CommandResult> run);

    /// <summary>The caller has disconnected and will not come back.</summary>
    void Left();
}

/// <summary>
///     One command as the gateway offers it: its description, and the JSON Schema an agent needs to call it.
/// </summary>
/// <param name="Descriptor">Name, description, access level and parameters.</param>
/// <param name="InputSchema">
///     A JSON Schema (an object schema) for the arguments, generated from the parameters by
///     <see cref="CommandSchema.ForArguments" />.
/// </param>
public sealed record GatewayCommand(CommandDescriptor Descriptor, JsonElement InputSchema);
