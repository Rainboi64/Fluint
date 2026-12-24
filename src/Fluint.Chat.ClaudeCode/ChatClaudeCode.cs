//
// ChatClaudeCode.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Chat;
using Fluint.Layer.Commands;
using Fluint.Layer.Configuration;

namespace Fluint.Chat.ClaudeCode;

[Command("chat-claude-code", "Lets the chat run the Claude Code that is installed on this computer, with your own account and only the tools of Fluint. For the person only.",
    Access = CommandAccess.Dangerous, Restricted = true)]
public sealed class ChatClaudeCode(IConfigurationManager? configurations = null) : Command<ChatClaudeCode.Arguments>
{
    public enum Switch
    {
        On,
        Off
    }

    public override CommandResult Run(Arguments arguments)
    {
        // Also when somebody put it on the list of allowed commands: an agent must not start another one.
        if (Context.Caller.Kind == CommandCallerKind.Agent)
        {
            return CommandResult.Error("Only the person at this computer can switch this.");
        }

        if (configurations == null)
        {
            return CommandResult.Error("This program keeps no settings.");
        }

        var settings = configurations.Get<ClaudeCodeConfiguration>();
        settings.Enabled = arguments.State == Switch.On;
        configurations.Add(settings);
        return CommandResult.Text(settings.Enabled
            ? "On. Choose \"Installed Claude Code\" in the chat, under Answers."
            : "Off. The chat does not run Claude Code any more.");
    }

    public sealed class Arguments
    {
        [Parameter("on or off.")]
        public required Switch State
        {
            get;
            init;
        }
    }
}
