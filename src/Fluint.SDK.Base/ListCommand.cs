//
// ListCommand.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Miscellaneous;

namespace Fluint.SDK.Base;

[Command("list", "Lists every command with how to type it, its access level and what it does.",
    Access = CommandAccess.Read)]
[CommandThread(CommandThread.Caller)]
public class ListCommand : Command<NoArguments>
{
    private readonly ICommandRegistry _registry;

    public ListCommand(ICommandRegistry registry)
    {
        _registry = registry;
    }

    public override CommandResult Run(NoArguments arguments)
    {
        var commands = _registry.Commands;

        var table = new ConsoleTable("Command", "Access", "Description");

        foreach (var command in commands)
        {
            table.AddRow(command.Usage, HelpCommand.AccessName(command), command.Description);
        }

        return CommandResult.Ok(commands.Select(HelpCommand.Describe).ToList(), $"\n{table.ToMarkDownString()}");
    }
}
