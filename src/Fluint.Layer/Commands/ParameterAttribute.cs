//
// ParameterAttribute.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Runtime.CompilerServices;

namespace Fluint.Layer.Commands;

/// <summary>
///     Marks a property of an arguments class as a parameter of the command. The rest is read from the
///     property itself, so each fact is written once:
///     <list type="bullet">
///         <item>its <b>type</b> is the parameter's type (see <see cref="CommandParameterKind" />);</item>
///         <item>the C# keyword <c>required</c> makes the parameter required;</item>
///         <item>without <c>required</c> it is optional, and the property's initial value is the default;</item>
///         <item>the order the properties are written in is the order of the positional arguments.</item>
///     </list>
/// </summary>
/// <example>
///     <code>
///     public sealed class Arguments
///     {
///         [Parameter("Folder to scan for module DLLs.", FilePath = true)]
///         public string Directory { get; init; } = "base";
///
///         [Parameter("How many times.", Minimum = 1)]
///         public required int Count { get; init; }
///     }
///     </code>
/// </example>
[AttributeUsage(AttributeTargets.Property)]
public sealed class ParameterAttribute : Attribute
{
    /// <param name="description">What the value means, for <c>help</c> and for an agent's tool schema.</param>
    /// <param name="line">
    ///     Leave it out. The compiler fills in the source line the attribute is written on
    ///     (<see cref="CallerLineNumberAttribute" />), which gives the parameters a guaranteed order: reflection
    ///     does not promise to list properties in the order they were declared.
    /// </param>
    public ParameterAttribute(string description, [CallerLineNumber] int line = 0)
    {
        Description = description;
        Line = line;
    }

    public string Description
    {
        get;
    }

    public int Line
    {
        get;
    }

    /// <summary>
    ///     The parameter's name. Left out, it is the property name in snake_case (<c>FilePath</c> becomes
    ///     <c>file_path</c>). On the console <c>--file-path</c> and <c>--file_path</c> both work.
    /// </summary>
    public string Name
    {
        get;
        set;
    }

    /// <summary>
    ///     True when a string parameter is a path to a file or folder.
    /// </summary>
    public bool FilePath
    {
        get;
        set;
    }

    /// <summary>
    ///     True when a string parameter holds JSON. Callers may then give the object or list itself instead of
    ///     text with JSON in it.
    /// </summary>
    public bool Json
    {
        get;
        set;
    }

    /// <summary>
    ///     True for a last parameter that takes the rest of the console line exactly as typed, including words
    ///     that start with <c>--</c>. On a <c>string</c> the words are joined with spaces (a sentence, an SQL
    ///     statement); on a <c>string[]</c> they are kept apart (the arguments of another command).
    /// </summary>
    public bool Rest
    {
        get;
        set;
    }

    /// <summary>
    ///     The smallest number allowed. Not a number (the default) means no lower limit: an attribute argument
    ///     cannot be a nullable type, so NaN stands in for "not set".
    /// </summary>
    public double Minimum
    {
        get;
        set;
    } = double.NaN;

    /// <summary>
    ///     The largest number allowed. See <see cref="Minimum" />.
    /// </summary>
    public double Maximum
    {
        get;
        set;
    } = double.NaN;
}
