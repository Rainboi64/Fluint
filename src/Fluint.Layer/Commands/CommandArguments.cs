//
// CommandArguments.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;

namespace Fluint.Layer.Commands;

/// <summary>
///     The arguments of one call, already checked and converted by <see cref="CommandBinder" />: every value
///     has the C# type its parameter declares, required ones are present, and nothing unknown is in here.
///     A command never sees raw text.
/// </summary>
public sealed class CommandArguments
{
    private readonly Dictionary<string, object> _values;

    internal CommandArguments(CommandDescriptor descriptor, Dictionary<string, object> values)
    {
        Descriptor = descriptor;
        _values = values;
    }

    public CommandDescriptor Descriptor
    {
        get;
    }

    /// <summary>
    ///     Who is calling and how to run other commands for them. Set by the runner; null for arguments that
    ///     were bound by hand and never given to one.
    /// </summary>
    public CommandContext Context
    {
        get;
        private init;
    }

    /// <summary>The values the caller gave, by parameter name. Parameters that were left out are not in here.</summary>
    public IReadOnlyDictionary<string, object> Given => _values;

    /// <summary>The same arguments, carrying <paramref name="context" />. For the code that runs a command.</summary>
    public CommandArguments WithContext(CommandContext context)
    {
        return new CommandArguments(Descriptor, _values) { Context = context };
    }

    /// <summary>Arguments for a call that gives none. Fails if the command has a required parameter.</summary>
    public static CommandArguments None(CommandDescriptor descriptor)
    {
        return CommandBinder.FromTokens(descriptor, []);
    }

    /// <summary>
    ///     The value of a parameter: what the caller gave, or else the parameter's default. For commands that
    ///     implement <see cref="ICommand" /> by hand; a <see cref="Command{TArguments}" /> gets a filled-in
    ///     object instead.
    /// </summary>
    public T Get<T>(string name)
    {
        var parameter = Descriptor.FindParameter(name)
                        ?? throw new ArgumentException($"'{Descriptor.Name}' has no parameter called '{name}'.", nameof(name));

        var value = _values.TryGetValue(parameter.Name, out var given) ? given : parameter.Default;

        return value is null ? default : (T)value;
    }

    /// <summary>
    ///     Creates a <typeparamref name="TArguments" /> and writes the given values into its properties.
    ///     Properties the caller left out keep the value their initialiser gave them, which is the default.
    /// </summary>
    public TArguments To<TArguments>() where TArguments : class
    {
        if (typeof(TArguments) == typeof(NoArguments))
        {
            return (TArguments)(object)NoArguments.Instance;
        }

        var instance = Activator.CreateInstance<TArguments>();

        foreach (var parameter in Descriptor.Parameters)
        {
            if (parameter.Property is not null && _values.TryGetValue(parameter.Name, out var value))
            {
                parameter.Property.SetValue(instance, value);
            }
        }

        return instance;
    }
}
