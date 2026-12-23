//
// CommandAccessPolicy.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Configuration;

namespace Fluint.SDK.Base;

/// <summary>
///     The default rule:
///     <list type="bullet">
///         <item>the console may run everything: it is the person who owns the computer;</item>
///         <item>an agent may run Read and Write commands that are not marked Restricted;</item>
///         <item>
///             an agent may run a Dangerous or Restricted command only if
///             <see cref="CommandGatewayConfiguration.AllowedForAgents" /> names it.
///         </item>
///     </list>
/// </summary>
public class CommandAccessPolicy : ICommandAccessPolicy
{
    private readonly IConfigurationManager _configuration;

    /// <param name="configuration">
    ///     Where the allowlist is read from. Optional: in a host without a configuration manager nobody can
    ///     have allowed anything, so the allowlist is empty.
    /// </param>
    public CommandAccessPolicy(IConfigurationManager configuration = null)
    {
        _configuration = configuration;
    }

    public bool IsAllowed(CommandCaller caller, CommandDescriptor command)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(command);

        if (caller.Kind == CommandCallerKind.Console)
        {
            return true;
        }

        if (command.Access != CommandAccess.Dangerous && !command.Restricted)
        {
            return true;
        }

        return IsOnAllowlist(command.Name);
    }

    // Read on every call, so an edit to the configuration takes effect without a restart.
    private bool IsOnAllowlist(string name)
    {
        var allowed = _configuration?.Get<CommandGatewayConfiguration>()?.AllowedForAgents;
        var wanted = CommandNaming.Normalize(name);

        return allowed is not null && allowed.Any(entry => CommandNaming.Normalize(entry) == wanted);
    }
}
