//
// ICommand.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

namespace Fluint.Layer.Commands;

/// <summary>
///     A named action that can be run from the console, from a script, or by an AI agent through the command
///     gateway. Derive from <see cref="Command{TArguments}" /> to write one; implement this interface directly
///     only when the parameters are not known until the program runs.
/// </summary>
[Initialization(InitializationMethod.Instanced)]
public interface ICommand : IModule
{
    /// <summary>
    ///     What the command is called, what it does, how much it may do and which parameters it takes.
    ///     It must not change while the program runs.
    /// </summary>
    CommandDescriptor Descriptor
    {
        get;
    }

    /// <summary>
    ///     Runs the command. <paramref name="arguments" /> were already checked against
    ///     <see cref="Descriptor" />, so there is no text to parse here.
    /// </summary>
    CommandResult Run(CommandArguments arguments);
}
