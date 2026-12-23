//
// ListCommand.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Miscellaneous;

namespace Fluint.SDK.Base;

[Command("list", "Lists every command with how to type it, its access level and what it does.",
    Access = CommandAccess.Read)]
[CommandThread(CommandThread.Caller)]
public class ListCommand : Command<NoArguments>
{
    private readonly ModulePacket _packet;

    public ListCommand(ModulePacket packet)
    {
        _packet = packet;
    }

    public override CommandResult Run(NoArguments arguments)
    {
        // Asked for here, not in the constructor: see HelpCommand.
        var commands = _packet.CreateTransient<ICommandRunner>().Commands;

        var table = new ConsoleTable("Command", "Access", "Description");

        foreach (var command in commands)
        {
            table.AddRow(command.Usage, HelpCommand.AccessName(command), command.Description);
        }

        return CommandResult.Ok(commands.Select(HelpCommand.Describe).ToList(), $"\n{table.ToMarkDownString()}");
    }
}
