//
// ICommandGateway.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Text.Json;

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
    /// <returns>
    ///     The command's result. A refusal comes back as a failure, worded the same for a command that does
    ///     not exist and for one the caller may not use, so the answer does not reveal which hidden commands
    ///     exist. This method does not throw.
    /// </returns>
    CommandResult Invoke(CommandCaller caller, string name, JsonElement arguments);

    /// <summary>Runs a command with the words a person typed after its name.</summary>
    /// <inheritdoc cref="Invoke(CommandCaller, string, JsonElement)" path="/returns" />
    CommandResult Invoke(CommandCaller caller, string name, IReadOnlyList<string> tokens);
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
