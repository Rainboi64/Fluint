//
// CommandAttribute.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;

namespace Fluint.Layer.Commands;

/// <summary>
///     Declares a console command: the word that runs it, what it does, and how much it may do. Put it on a
///     class that derives from <see cref="Command{TArguments}" />. Help, the command list, tab completion and
///     the tool list an AI agent sees are all generated from this one declaration.
/// </summary>
/// <example>
///     <code>
///     [Command("mesh-color", "Sets the base colour of every mesh.", Access = CommandAccess.Write)]
///     public class MeshColor : Command&lt;MeshColor.Arguments&gt; { ... }
///     </code>
/// </example>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class CommandAttribute : Attribute
{
    public CommandAttribute(string name, string description)
    {
        Name = name;
        Description = description;
    }

    /// <summary>
    ///     The word typed to run the command: lower case letters, digits, '-' and '_'.
    /// </summary>
    public string Name
    {
        get;
    }

    /// <summary>
    ///     One or two sentences that say what the command does. People read it in <c>help</c>; an agent reads
    ///     it to decide whether this is the tool it needs, so describe the effect, not the implementation.
    /// </summary>
    public string Description
    {
        get;
    }

    /// <summary>
    ///     How much the command can do. Left out, it is <see cref="CommandAccess.Dangerous" />: the most
    ///     restrictive level is the safe default for a command nobody classified.
    /// </summary>
    public CommandAccess Access
    {
        get;
        set;
    } = CommandAccess.Dangerous;

    /// <summary>
    ///     True for a command that does no harm by itself but shows things an agent has no business with by
    ///     default, such as raw database tables or what the user typed. A restricted command is offered to
    ///     agents only when the allowlist names it, whatever its <see cref="Access" /> is. The console always
    ///     has it.
    /// </summary>
    /// <remarks>
    ///     <see cref="Access" /> says what a command <i>does</i>; this says what it <i>reveals</i>. They are
    ///     separate questions, which is why <c>sql</c> can be honestly marked Read and still be kept back.
    /// </remarks>
    public bool Restricted
    {
        get;
        set;
    }
}
