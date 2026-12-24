//
// ClaudeConfiguration.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using Fluint.Layer.Configuration;

namespace Fluint.Layer.Chat;

/// <summary>Settings of the module that asks Claude, in <c>configs/ClaudeConfiguration.json</c>. The key is not here: see <see cref="Secrets.ISecrets" />.</summary>
[Configuration("Claude", "How the chat reaches Claude.", "Chat")]
public class ClaudeConfiguration : IConfiguration
{
    public const string DefaultAddress = "https://api.anthropic.com";

    /// <summary>
    ///     Where the questions go, together with the person's key. Only <c>https</c>, or a server on this computer. No command
    ///     changes it, so that an agent cannot send the key somewhere else.
    /// </summary>
    public string Address
    {
        get;
        set;
    } = DefaultAddress;
}
