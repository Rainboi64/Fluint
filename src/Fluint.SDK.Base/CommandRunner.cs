//
// CommandRunner.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.Threading;

namespace Fluint.SDK.Base;

public class CommandRunner : ICommandRunner
{
    private readonly IMainThreadDispatcher _dispatcher;
    private readonly ICommandRegistry _registry;

    /// <param name="registry">Where commands are looked up, at the moment of each call.</param>
    /// <param name="dispatcher">
    ///     Optional: a module manifest written before the dispatcher existed does not list it. Without one
    ///     there is no main loop to marshal to, so commands run on the calling thread.
    /// </param>
    public CommandRunner(ICommandRegistry registry, IMainThreadDispatcher dispatcher = null)
    {
        _registry = registry;
        _dispatcher = dispatcher;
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

        var command = _registry.Find(name);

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
}
