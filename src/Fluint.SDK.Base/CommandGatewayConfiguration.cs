//
// CommandGatewayConfiguration.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using Fluint.Layer.Configuration;

namespace Fluint.SDK.Base;

/// <summary>
///     What agents may do beyond the default. Stored as <c>configs/CommandGatewayConfiguration.json</c> and
///     edited by hand: widening an agent's rights is a decision for the person who owns the computer.
/// </summary>
public class CommandGatewayConfiguration : IConfiguration
{
    /// <summary>
    ///     The allowlist: names of commands an agent may use although they are Dangerous or Restricted, for
    ///     example <c>["import-geometry"]</c>. Empty by default. An allowlist names what is permitted and
    ///     refuses the rest, so a command added later is not open by accident.
    /// </summary>
    public List<string> AllowedForAgents
    {
        get;
        set;
    } = [];

    /// <summary>
    ///     Where the audit log is written. Null means <c>logs/command-audit.jsonl</c> next to the executable.
    /// </summary>
    public string AuditLogPath
    {
        get;
        set;
    }
}
