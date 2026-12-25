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

    public CommandResult Run(string name, IReadOnlyList<string> tokens, CommandContext context = null)
    {
        // Called without a context from inside a running command: a command running another one. That call
        // belongs to the outer command's caller, so it goes back through that caller's context, where the
        // access policy is applied again. A wrapper can therefore never run more than its caller may.
        if (context is null && CommandContext.Current is { } outer)
        {
            return outer.Run(name, tokens);
        }

        return Run(name, context ?? ConsoleContext(), descriptor => CommandBinder.FromTokens(descriptor, tokens));
    }

    public CommandResult Run(string name, JsonElement arguments, CommandContext context = null)
    {
        if (context is null && CommandContext.Current is { } outer)
        {
            return outer.Run(name, arguments);
        }

        return Run(name, context ?? ConsoleContext(), descriptor => CommandBinder.FromJson(descriptor, arguments));
    }

    // Nobody said who is calling and no command is running: this is the trusted, direct use of the runner
    // (the console in a host without a gateway, a test). Commands it runs may run others the same way.
    private CommandContext ConsoleContext()
    {
        CommandContext context = null;
        context = new CommandContext(CommandCaller.Console,
            (name, tokens) => Run(name, tokens, context),
            (name, arguments) => Run(name, arguments, context));
        return context;
    }

    // Every way of running a command (the console, 'load', 'repeat', 'async', 'write', the gateway) comes
    // through here, so this is the one place that binds arguments and decides which thread it runs on.
    private CommandResult Run(string name, CommandContext context, Func<CommandDescriptor, CommandArguments> bind)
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
            context = context.For(descriptor.Name);
            arguments = bind(descriptor).WithContext(context);
        }
        catch (CommandBindingException e)
        {
            return CommandResult.Error($"{e.Message}\nusage: {descriptor.Usage}");
        }

        try
        {
            // The context is made current on the thread that really runs the command: for a main-thread
            // command that is the editor's thread, not the caller's, so it is set inside the queued work.
            CommandResult Execute()
            {
                // It may have waited in the queue behind others.
                context.Cancellation.ThrowIfCancellationRequested();
                using (CommandContext.Enter(context))
                {
                    return command.Run(arguments);
                }
            }

            CommandResult result;

            // Also here, so that the queue knows whose work it is given.
            using (CommandContext.Enter(context))
            {
                result = _dispatcher is null || descriptor.Thread == CommandThread.Caller
                    ? Execute()
                    : _dispatcher.Invoke(Execute);
            }

            return PlainData.Detach(command, result) ?? CommandResult.Unknown;
        }
        catch (OperationCanceledException)
        {
            return CommandResult.Error(context.Cancellation.IsCancellationRequested
                ? "The command was cancelled."
                : "The window closed before the command could run.");
        }
        catch (Exception e)
        {
            return CommandResult.Error(e.Message);
        }
    }
}
