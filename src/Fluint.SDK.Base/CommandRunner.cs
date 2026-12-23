//
// CommandRunner.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Miscellaneous;
using Fluint.Layer.Threading;

namespace Fluint.SDK.Base;

public class CommandRunner : ICommandRunner
{
    // Commands registered by hand with Add. All names are normalised ('-' and '_' are the same, case is ignored).
    private readonly Dictionary<string, ICommand> _added = new(StringComparer.Ordinal);

    // The commands of all modules. A view, so that a module swapped in while Fluint runs brings its commands along.
    private readonly InstancedView<Dictionary<string, ICommand>> _fromModules;
    private readonly IMainThreadDispatcher _dispatcher;

    public CommandRunner(ModulePacket packet)
    {
        _fromModules = packet.ViewInstances(modules =>
        {
            var commands = new Dictionary<string, ICommand>(StringComparer.Ordinal);

            foreach (var command in modules.OfType<ICommand>())
            {
                AddTo(commands, command);
            }

            return commands;
        });

        // Now, so that a wrongly declared command is reported at the start.
        _ = _fromModules.Value;

        // A module manifest written before the dispatcher existed does not list it. Without one there is
        // no main loop to marshal to, so commands run on the calling thread.
        if (packet.SingletonMappings.TryGetValue(typeof(IMainThreadDispatcher), out var dispatcher))
        {
            _dispatcher = (IMainThreadDispatcher)dispatcher;
        }
    }

    public IReadOnlyList<CommandDescriptor> Commands =>
        _fromModules.Value
            .Concat(_added.Where(added => !_fromModules.Value.ContainsKey(added.Key)))
            .Select(command => command.Value)
            .Select(command => command.Descriptor)
            .OrderBy(descriptor => descriptor.Name, StringComparer.Ordinal)
            .ToList();

    public bool TryGetCommand(string name, out CommandDescriptor descriptor)
    {
        descriptor = Find(name)?.Descriptor;
        return descriptor is not null;
    }

    public void Add(ICommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        AddTo(_added, command, _fromModules.Value);
    }

    private static void AddTo(Dictionary<string, ICommand> commands, ICommand command,
        IReadOnlyDictionary<string, ICommand> taken = null)
    {
        CommandDescriptor descriptor;

        try
        {
            descriptor = command.Descriptor;
        }
        catch (CommandDeclarationException e)
        {
            // One wrongly declared command (perhaps from somebody else's module) must not take the console
            // down. It is left out and the reason is shown.
            ConsoleHelper.WriteWarning($"A command was skipped. {e.Message}");
            return;
        }

        var key = CommandNaming.Normalize(descriptor.Name);

        if ((commands.TryGetValue(key, out var existing) || taken?.TryGetValue(key, out existing) == true)
            && !ReferenceEquals(existing, command))
        {
            ConsoleHelper.WriteWarning(
                $"Two commands are called '{descriptor.Name}': {existing.GetType().FullName} and " +
                $"{command.GetType().FullName}. The first one is used.");
            return;
        }

        commands[key] = command;
    }

    public CommandResult Run(string name, IReadOnlyList<string> tokens)
    {
        return Run(name, descriptor => CommandBinder.FromTokens(descriptor, tokens));
    }

    public CommandResult Run(string name, JsonElement arguments)
    {
        return Run(name, descriptor => CommandBinder.FromJson(descriptor, arguments));
    }

    // Every way of running a command (the console, 'load', 'repeat', 'async', 'write', the gateway) comes
    // through here, so this is the one place that binds arguments and decides which thread it runs on.
    private CommandResult Run(string name, Func<CommandDescriptor, CommandArguments> bind)
    {
        if (string.IsNullOrWhiteSpace(name) || name.StartsWith('#'))
        {
            return CommandResult.Unknown;
        }

        var command = Find(name);

        if (command is null)
        {
            return CommandResult.Error($"Unknown command '{name}'. Type 'list' to see the commands.");
        }

        var descriptor = command.Descriptor;
        CommandArguments arguments;

        try
        {
            // Bound here, on the caller's thread: a call with bad arguments is answered at once and never
            // takes a slot in the main thread's queue.
            arguments = bind(descriptor);
        }
        catch (CommandBindingException e)
        {
            return CommandResult.Error($"{e.Message}\nusage: {descriptor.Usage}");
        }

        try
        {
            var result = _dispatcher is null || descriptor.Thread == CommandThread.Caller
                ? command.Run(arguments)
                : _dispatcher.Invoke(() => command.Run(arguments));

            return PlainData.Detach(command, result) ?? CommandResult.Unknown;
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

    private ICommand Find(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var key = CommandNaming.Normalize(name);
        return _fromModules.Value.GetValueOrDefault(key) ?? _added.GetValueOrDefault(key);
    }
}
