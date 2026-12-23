//
// CommandContext.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;

namespace Fluint.Layer.Commands;

/// <summary>
///     What a running command knows about the call it is part of: who asked for it, and how to run another
///     command on that caller's behalf. One is created per call and handed to the command.
/// </summary>
/// <remarks>
///     <para>
///         <b>Why a command needs it.</b> Without it every command would act as "the console". With it a
///         command can record who queued a job, or pick the caller's own selection and undo history.
///     </para>
///     <para>
///         <b>Commands that run other commands</b> (<c>repeat</c>, <c>async</c>, <c>write</c>, <c>load</c>)
///         use <see cref="Run(string, IReadOnlyList{string})" />. The inner command then runs as the same
///         caller and is checked against the same access policy, so a wrapper is never a way around the
///         policy: an agent that may use <c>repeat</c> still cannot <c>repeat 1 exit</c>.
///     </para>
///     <para>
///         <b>How it travels.</b> Explicitly, as <see cref="CommandArguments.Context" /> and
///         <see cref="Command{TArguments}.Context" />. It is also kept as an "ambient" value
///         (<see cref="Current" />) for the duration of the call: an <see cref="AsyncLocal{T}" />, which
///         follows the flow of execution into threads and tasks the command starts. Code several calls away
///         from the command, such as a job queue, can read it there without every method in between having
///         to pass it along.
///     </para>
/// </remarks>
public sealed class CommandContext
{
    private static readonly AsyncLocal<CommandContext> Ambient = new();

    private readonly Func<string, JsonElement, CommandResult> _runJson;
    private readonly Func<string, IReadOnlyList<string>, CommandResult> _runTokens;

    /// <param name="caller">Who asked for the command.</param>
    /// <param name="runTokens">Runs another command for <paramref name="caller" /> with console words.</param>
    /// <param name="runJson">The same, with a JSON object.</param>
    public CommandContext(CommandCaller caller, Func<string, IReadOnlyList<string>, CommandResult> runTokens,
        Func<string, JsonElement, CommandResult> runJson)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(runTokens);
        ArgumentNullException.ThrowIfNull(runJson);

        Caller = caller;
        _runTokens = runTokens;
        _runJson = runJson;
    }

    /// <summary>
    ///     The context of the command that is running at this point of the program, or null when none is: on
    ///     the thread that runs it, and in threads and tasks it started.
    /// </summary>
    public static CommandContext Current => Ambient.Value;

    /// <summary>
    ///     For a command run by hand, outside any runner (a unit test calling <c>Run</c> directly): the
    ///     console is the caller and other commands cannot be run.
    /// </summary>
    public static CommandContext Detached
    {
        get;
    } = new(CommandCaller.Console,
        (name, _) => CommandResult.Error($"'{name}' cannot be run from here: this command was not started by a command runner."),
        (name, _) => CommandResult.Error($"'{name}' cannot be run from here: this command was not started by a command runner."));

    public CommandCaller Caller
    {
        get;
    }

    /// <summary>
    ///     Runs another command as the same caller, under the same access policy. A command the caller may
    ///     not use fails exactly as if the caller had asked for it directly.
    /// </summary>
    public CommandResult Run(string name, IReadOnlyList<string> tokens)
    {
        return _runTokens(name, tokens ?? []);
    }

    /// <inheritdoc cref="Run(string, IReadOnlyList{string})" />
    public CommandResult Run(string name, JsonElement arguments)
    {
        return _runJson(name, arguments);
    }

    /// <summary>
    ///     Makes <paramref name="context" /> the <see cref="Current" /> one until the returned object is
    ///     disposed, then puts back what was there before. For the code that runs a command; a command never
    ///     calls this. Null keeps the current context, so a call without one inherits its caller.
    /// </summary>
    public static IDisposable Enter(CommandContext context)
    {
        var previous = Ambient.Value;
        Ambient.Value = context ?? previous;
        return new Scope(previous);
    }

    private sealed class Scope : IDisposable
    {
        private readonly CommandContext _previous;

        public Scope(CommandContext previous)
        {
            _previous = previous;
        }

        public void Dispose()
        {
            Ambient.Value = _previous;
        }
    }
}
