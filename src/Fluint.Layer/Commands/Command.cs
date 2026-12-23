//
// Command.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

namespace Fluint.Layer.Commands;

/// <summary>
///     The base class of a command whose parameters are the properties of <typeparamref name="TArguments" />.
///     The command says what it needs by declaring a class; the binder fills one in and hands it over.
/// </summary>
/// <typeparam name="TArguments">
///     A class with a public parameterless constructor and one property per parameter, each marked with
///     <see cref="ParameterAttribute" />. Use <see cref="NoArguments" /> for a command without parameters.
/// </typeparam>
/// <example>
///     <code>
///     [Command("sleep", "Waits.", Access = CommandAccess.Dangerous)]
///     [CommandThread(CommandThread.Caller)]
///     public class Sleep : Command&lt;Sleep.Arguments&gt;
///     {
///         public sealed class Arguments
///         {
///             [Parameter("How long to wait, in milliseconds.", Minimum = 0)]
///             public required int Milliseconds { get; init; }
///         }
///
///         public override CommandResult Run(Arguments arguments)
///         {
///             Thread.Sleep(arguments.Milliseconds);
///             return CommandResult.Success;
///         }
///     }
///     </code>
/// </example>
/// <remarks>
///     Why a class with attributes and not a list the command returns: the compiler checks
///     <c>arguments.Milliseconds</c>, while a name in a string (<c>args.Get("milisecnds")</c>) is only found
///     wrong when someone runs the command. Both forms end up as the same <see cref="CommandDescriptor" />,
///     and it works for a command in any module DLL, because the attributes and this class live in
///     Fluint.Layer, which every module references.
/// </remarks>
public abstract class Command<TArguments> : ICommand where TArguments : class
{
    private CommandDescriptor _descriptor;

    // Built on first use and kept. If two threads get here at once they build equal descriptors and one of
    // them is dropped, which is harmless.
    public CommandDescriptor Descriptor => _descriptor ??= CommandDescriptor.FromAttributes(GetType(), typeof(TArguments));

    /// <summary>
    ///     The call this command is running in: <see cref="CommandContext.Caller" /> says who asked for it, and
    ///     <see cref="CommandContext.Run(string, System.Collections.Generic.IReadOnlyList{string})" /> runs
    ///     another command for that same caller. Read it inside <see cref="Run" />. Before starting a thread
    ///     of your own, copy it into a local variable and use that copy on the thread.
    /// </summary>
    protected CommandContext Context => CommandContext.Current ?? CommandContext.Detached;

    CommandResult ICommand.Run(CommandArguments arguments)
    {
        // The command object is shared by every caller, so the context cannot be stored in a field: two
        // calls at once would overwrite each other. It is made the current one for this call only.
        using (CommandContext.Enter(arguments.Context))
        {
            return Run(arguments.To<TArguments>());
        }
    }

    public abstract CommandResult Run(TArguments arguments);
}
