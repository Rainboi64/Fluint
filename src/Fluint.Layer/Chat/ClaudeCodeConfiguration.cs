//
// ClaudeCodeConfiguration.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using Fluint.Layer.Configuration;

namespace Fluint.Layer.Chat;

/// <summary>Settings of the module that runs the Claude Code of the person, in <c>configs/Chat/ClaudeCodeConfiguration.json</c>.</summary>
[Configuration("Claude Code", "Whether the chat may run the Claude Code that is installed on this computer.", "Chat")]
public class ClaudeCodeConfiguration : IConfiguration
{
    /// <summary>Off until the person switches it on: it uses their own account.</summary>
    public bool Enabled
    {
        get;
        set;
    }

    /// <summary>Where the program is. Empty to look for it. No command changes it, so that an agent cannot have something else started.</summary>
    public string Program
    {
        get;
        set;
    } = "";
}
