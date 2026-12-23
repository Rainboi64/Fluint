//
// HelpCommand.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections;
using System.Globalization;
using System.Linq;
using System.Text;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Miscellaneous;

namespace Fluint.SDK.Base;

// Nobody writes help text any more: it is printed from what each command declared about itself.
// Caller thread: it only reads descriptors, so there is no reason to wait for a frame.
[Command("help", "Explains a command: what it does, its parameters and how to type them.",
    Access = CommandAccess.Read)]
[CommandThread(CommandThread.Caller)]
public class HelpCommand : Command<HelpCommand.Arguments>
{
    private readonly ModulePacket _packet;

    public HelpCommand(ModulePacket packet)
    {
        _packet = packet;
    }

    public override CommandResult Run(Arguments arguments)
    {
        if (string.IsNullOrWhiteSpace(arguments.Command))
        {
            return CommandResult.Text(
                "Type a command, then its arguments:      mesh-color 1 0.5 0\n" +
                "Arguments can also be given by name:     mesh-color --r 1 --g 0.5 --b 0\n" +
                "Put quotes around text with spaces:      echo \"two words\"\n" +
                "'list' shows every command; 'help <command>' explains one. Tab completes a command name.");
        }

        // The runner is asked for here and not in the constructor: it collects every command, this one
        // included, so asking while this one is still being built would go round in a circle.
        var runner = _packet.CreateTransient<ICommandRunner>();

        if (!runner.TryGetCommand(arguments.Command, out var command))
        {
            return CommandResult.Error($"Unknown command '{arguments.Command}'. Type 'list' to see the commands.");
        }

        var text = new StringBuilder();
        text.AppendLine(command.Description);
        text.AppendLine();
        text.AppendLine($"usage:  {command.Usage}");
        text.Append($"access: {AccessName(command)}");

        if (command.Parameters.Count > 0)
        {
            var table = new ConsoleTable("Parameter", "Type", "Required", "Default", "Description");

            foreach (var parameter in command.Parameters)
            {
                table.AddRow(parameter.Name, parameter.TypeName, parameter.Required ? "yes" : "no",
                    FormatDefault(parameter), parameter.Description);
            }

            text.AppendLine();
            text.AppendLine();
            text.Append(table.ToMarkDownString().TrimEnd());
        }

        return CommandResult.Ok(Describe(command), text.ToString());
    }

    /// <summary>A command's description as plain values: what <c>help</c> and <c>list</c> return as data.</summary>
    internal static object Describe(CommandDescriptor command)
    {
        return new
        {
            name = command.Name,
            description = command.Description,
            access = AccessName(command),
            usage = command.Usage,
            parameters = command.Parameters.Select(parameter => new
            {
                name = parameter.Name,
                type = parameter.TypeName,
                required = parameter.Required,
                @default = parameter.Required ? null : FormatDefault(parameter),
                description = parameter.Description
            }).ToList()
        };
    }

    internal static string AccessName(CommandDescriptor command)
    {
        var access = command.Access.ToString().ToLowerInvariant();
        return command.Restricted ? access + " (restricted)" : access;
    }

    private static string FormatDefault(CommandParameter parameter)
    {
        return parameter.Default switch
        {
            null => "",
            string text => text,
            bool flag => flag ? "true" : "false",
            System.Enum word => CommandNaming.ToSnakeCase(word.ToString()),
            IEnumerable items => string.Join(' ', items.Cast<object>()),
            System.IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
            var other => other.ToString()
        };
    }

    public sealed class Arguments
    {
        [Parameter("The command to explain. Left out: how the console works.")]
        public string Command
        {
            get;
            init;
        }
    }
}
