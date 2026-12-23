//
// CommandRegistry.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Miscellaneous;

namespace Fluint.SDK.Base;

public class CommandRegistry : ICommandRegistry
{
    // Each problem is reported once, although the commands are looked at again on every question.
    private static readonly ConcurrentDictionary<string, bool> Reported = new();

    // The container itself, and not a list of commands as a constructor parameter: a list handed over once
    // would be a copy that goes stale when modules change. Asking the container each time is the point.
    private readonly ModulePacket _packet;

    private string[] _last;

    public CommandRegistry(ModulePacket packet)
    {
        _packet = packet;

        packet.ModulesChanged += (_, change) =>
        {
            if (change.InstancedChanged)
            {
                Refresh();
            }
        };
    }

    public event Action Changed;

    public IReadOnlyList<CommandDescriptor> Commands =>
        Look()
            .Select(pair => pair.Descriptor)
            .OrderBy(descriptor => descriptor.Name, StringComparer.Ordinal)
            .ToList();

    public ICommand Find(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var wanted = CommandNaming.Normalize(name);

        foreach (var (command, descriptor) in Look())
        {
            if (CommandNaming.Normalize(descriptor.Name) == wanted)
            {
                return command;
            }
        }

        return null;
    }

    public void Refresh()
    {
        // Not only the names: a new version of a command can take other parameters under the same name. As text,
        // because a descriptor would keep a replaced module in memory.
        var commands = Commands.Select(command =>
                $"{command.Name}|{command.Access}|{command.Description}|{CommandSchema.ForArguments(command)}")
            .ToArray();
        var previous = _last;
        _last = commands;

        if (previous is null || !previous.SequenceEqual(commands, StringComparer.Ordinal))
        {
            Changed?.Invoke();
        }
    }

    /// <summary>
    ///     The commands that are loaded at this moment, each with its descriptor. A wrongly declared command
    ///     is left out, and so is the second of two with the same name; both are reported once.
    /// </summary>
    private IEnumerable<(ICommand Command, CommandDescriptor Descriptor)> Look()
    {
        var seen = new Dictionary<string, ICommand>(StringComparer.Ordinal);

        foreach (var command in _packet.GetInstances().OfType<ICommand>())
        {
            CommandDescriptor descriptor;

            try
            {
                descriptor = command.Descriptor;
            }
            catch (CommandDeclarationException e)
            {
                // One wrongly declared command (perhaps from somebody else's module) must not take the
                // console down.
                ReportOnce($"A command was skipped. {e.Message}");
                continue;
            }

            var key = CommandNaming.Normalize(descriptor.Name);

            if (seen.TryGetValue(key, out var first))
            {
                ReportOnce($"Two commands are called '{descriptor.Name}': {first.GetType().FullName} and " +
                           $"{command.GetType().FullName}. The first one is used.");
                continue;
            }

            seen[key] = command;
            yield return (command, descriptor);
        }
    }

    private static void ReportOnce(string message)
    {
        if (Reported.TryAdd(message, true))
        {
            ConsoleHelper.WriteWarning(message);
        }
    }
}
