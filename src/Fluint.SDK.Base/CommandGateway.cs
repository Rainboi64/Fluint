//
// CommandGateway.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Fluint.Layer.Commands;

namespace Fluint.SDK.Base;

public class CommandGateway : ICommandGateway
{
    private readonly ICommandAuditLog _audit;
    private readonly Dictionary<CommandCaller, ICommandFollower> _followers = [];
    private readonly Lock _gate = new();
    private readonly ICommandAccessPolicy _policy;
    private readonly ICommandRegistry _registry;
    private readonly ICommandRunner _runner;

    // Everything the gateway needs is named here, so the container (and a reader) can see what it depends
    // on, and a test can hand in a different policy or log.
    public CommandGateway(ICommandRegistry registry, ICommandRunner runner, ICommandAccessPolicy policy,
        ICommandAuditLog audit)
    {
        _registry = registry;
        _runner = runner;
        _policy = policy;
        _audit = audit;
    }

    // Passed straight on: the registry's subscribers become this event's subscribers.
    public event Action CommandsChanged
    {
        add => _registry.Changed += value;
        remove => _registry.Changed -= value;
    }

    public IReadOnlyList<GatewayCommand> List(CommandCaller caller)
    {
        ArgumentNullException.ThrowIfNull(caller);

        return _registry.Commands
            .Where(command => _policy.IsAllowed(caller, command))
            .Select(command => new GatewayCommand(command, CommandSchema.ForArguments(command)))
            .ToList();
    }

    public IDisposable Follow(CommandCaller caller, ICommandFollower follower)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(follower);
        lock (_gate)
        {
            _followers[caller] = follower;
        }

        return new Following(this, caller, follower);
    }

    public void Leave(CommandCaller caller)
    {
        ArgumentNullException.ThrowIfNull(caller);
        FollowerOf(caller)?.Left();
    }

    private ICommandFollower FollowerOf(CommandCaller caller)
    {
        lock (_gate)
        {
            return _followers.GetValueOrDefault(caller);
        }
    }

    private sealed class Following(CommandGateway gateway, CommandCaller caller, ICommandFollower follower) : IDisposable
    {
        public void Dispose()
        {
            lock (gateway._gate)
            {
                if (ReferenceEquals(gateway._followers.GetValueOrDefault(caller), follower))
                {
                    gateway._followers.Remove(caller);
                }
            }
        }
    }

    public CommandResult Invoke(CommandCaller caller, string name, JsonElement arguments, CancellationToken cancellation = default)
    {
        return Invoke(caller, name, arguments, false, cancellation);
    }

    public CommandResult Invoke(CommandCaller caller, string name, IReadOnlyList<string> tokens, CancellationToken cancellation = default)
    {
        return Invoke(caller, name, tokens, false, cancellation);
    }

    private CommandResult Invoke(CommandCaller caller, string name, JsonElement arguments, bool isInner, CancellationToken cancellation)
    {
        var text = arguments.ValueKind == JsonValueKind.Undefined ? null : arguments.GetRawText();
        return Invoke(caller, name, text, (runner, context) => runner.Run(name, arguments, context), isInner, cancellation);
    }

    private CommandResult Invoke(CommandCaller caller, string name, IReadOnlyList<string> tokens, bool isInner, CancellationToken cancellation)
    {
        var text = tokens is null || tokens.Count == 0 ? null : JsonSerializer.Serialize(tokens);
        return Invoke(caller, name, text, (runner, context) => runner.Run(name, tokens, context), isInner, cancellation);
    }

    private CommandResult Invoke(CommandCaller caller, string name, string arguments,
        Func<ICommandRunner, CommandContext, CommandResult> run, bool isInner, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(caller);

        var started = Stopwatch.GetTimestamp();
        var command = _registry.Find(name)?.Descriptor;
        var known = command is not null;

        // The order matters: decide first, run second. Nothing of the command executes before the policy
        // has said yes, not even the binding of its arguments.
        if (!known || !_policy.IsAllowed(caller, command))
        {
            Record(caller, name, command, arguments, known ? CommandAuditOutcome.Denied : CommandAuditOutcome.Unknown,
                null, started);

            // One answer for "does not exist" and "not for you": a caller that is refused learns nothing
            // about which hidden commands there are. The audit log keeps the real reason.
            return CommandResult.Error(caller.Kind == CommandCallerKind.Console
                ? $"Unknown command '{name}'. Type 'list' to see the commands."
                : $"The command '{name}' is not available.");
        }

        CommandResult result;

        try
        {
            // Through the runner, so the command runs on the thread it declared, exactly as from the console.
            // The command is told who called it. If it runs other commands, those come back here as calls
            // of the same caller: checked by the policy and written to the log like any other.
            var context = new CommandContext(caller,
                (inner, tokens) => Invoke(caller, inner, tokens, true, cancellation),
                (inner, json) => Invoke(caller, inner, json, true, cancellation), cancellation);

            // Whoever follows the caller sees what was asked for, not the commands that it consists of.
            result = (!isInner && FollowerOf(caller) is { } follower
                ? follower.Run(command, arguments, () => run(_runner, context) ?? CommandResult.Unknown)
                : run(_runner, context)) ?? CommandResult.Unknown;
        }
        catch (Exception e)
        {
            // The runner already turns a command's exception into a failure; this is for anything else.
            result = CommandResult.Error(e.Message);
        }

        Record(caller, name, command, arguments, CommandAuditOutcome.Ran, result, started);
        return result;
    }

    private void Record(CommandCaller caller, string name, CommandDescriptor command, string arguments,
        CommandAuditOutcome outcome, CommandResult result, long started)
    {
        _audit.Record(new CommandAuditEntry
        {
            Time = DateTimeOffset.UtcNow,
            Caller = caller,
            Command = command?.Name ?? name ?? "",
            Access = command?.Access,
            Arguments = arguments,
            Outcome = outcome,
            Status = result?.Status,
            Error = result?.Status == CommandStatus.Failure ? result.Message : null,
            DurationMilliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds
        });
    }
}
