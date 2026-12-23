//
// CommandRunner.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Fluint.Layer;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Miscellaneous;
using Fluint.Layer.Commands;
using Fluint.Layer.Threading;

namespace Fluint.SDK.Base;

public class CommandRunner : ICommandRunner
{
    private readonly IList<ICommand> _commands;
    private readonly IMainThreadDispatcher _dispatcher;

    public CommandRunner(ModulePacket packet)
    {
        _commands = packet.GetInstances()
            .OfType<ICommand>()
            .ToList();

        // A module manifest written before the dispatcher existed does not list it. Without one there is
        // no main loop to marshal to, so commands run on the calling thread.
        if (packet.SingletonMappings.TryGetValue(typeof(IMainThreadDispatcher), out var dispatcher))
        {
            _dispatcher = (IMainThreadDispatcher)dispatcher;
        }
    }

    public CommandResult Parse(string command, string[] args)
    {
        if (string.IsNullOrWhiteSpace(command) || command.StartsWith('#'))
        {
            return CommandResult.Unknown;
        }

        args ??= [];

        var commandObject = GetCommandByString(command);

        if (commandObject is not null)
        {
            return Run(commandObject, args);
        }

        switch (command.ToLower())
        {
            case "help":
                Help(args.Length > 0 ? GetCommandByString(args[0]) : null);
                break;
            case "list":
                List();
                break;
            default:
                return CommandResult.Error("Command not found");
        }

        return CommandResult.Unknown;
    }

    public void Add(ICommand command)
    {
        _commands.Add(command);
    }

    // Every way of running a command (the console, 'load', 'repeat', 'async', 'write') comes through here,
    // so this is the one place that decides which thread it runs on.
    private CommandResult Run(ICommand command, string[] args)
    {
        try
        {
            var result = _dispatcher is null || RunsOnCallerThread(command)
                ? command.Run(args)
                : _dispatcher.Invoke(() => command.Run(args));

            return result ?? CommandResult.Unknown;
        }
        catch (OperationCanceledException)
        {
            return CommandResult.Error("The window closed before the command could run.");
        }
        catch (Exception e)
        {
            return CommandResult.Error(e.Message);
        }
    }

    private static bool RunsOnCallerThread(ICommand command)
    {
        return command.GetType().GetCustomAttribute<CommandThreadAttribute>()?.Thread == CommandThread.Caller;
    }

    private ICommand GetCommandByString(string command)
    {
        if (string.IsNullOrEmpty(command))
        {
            return null;
        }

        var name = command.ToLower();

        foreach (var item in _commands)
        {
            if (item.Command == name)
            {
                return item;
            }
        }

        return null;
    }

    private void List()
    {
        var table = new ConsoleTable();

        table.AddColumn(new[] { "Command", "Name", "Description" });
        foreach (var consoleCommand in _commands)
        {
            var commandAttribute = consoleCommand.GetType()
                .GetCustomAttributes(false)
                .OfType<ModuleAttribute>()
                .FirstOrDefault();

            table.AddRow($"'{consoleCommand.Command}'", commandAttribute?.ModuleName,
                commandAttribute?.Description);
        }

        Console.WriteLine($"\n{table.ToMarkDownString()}");
    }

    private static void Help(ICommand command)
    {
        if (command is null)
        {
            Console.WriteLine("The help command requires a second argument as command.");
            return;
        }


        if (command
            .GetType()
            .GetCustomAttributes(typeof(ModuleAttribute), false)
            .FirstOrDefault() is not ModuleAttribute attribute)
        {
            Console.WriteLine("This command does not offer help");
            return;
        }

        if (attribute.Help is null)
        {
            Console.WriteLine("This command does not offer help");
            return;
        }

        Console.WriteLine(attribute.Help);
    }
}