//
// CommandDescriptor.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;

namespace Fluint.Layer.Commands;

/// <summary>
///     Everything that is known about a command without running it: its name, what it does, how much it may
///     do, and its parameters. It is plain data, so every part of the program can read the same description:
///     the binder checks arguments against it, <c>help</c> prints it, and the gateway turns it into the JSON
///     Schema an AI agent is given. This is the "single source of truth" for a command.
/// </summary>
/// <remarks>
///     There are two ways to get one. The usual way is declarative: attributes on the command class and on an
///     arguments class, read by <see cref="FromAttributes" />. A command whose parameters are only known while
///     the program runs can instead build a descriptor by hand and implement <see cref="ICommand" /> itself.
/// </remarks>
public sealed record CommandDescriptor
{
    public required string Name
    {
        get;
        init;
    }

    public string Description
    {
        get;
        init;
    } = "";

    /// <summary>
    ///     Dangerous unless stated otherwise, for the same reason as <see cref="CommandAttribute.Access" />.
    /// </summary>
    public CommandAccess Access
    {
        get;
        init;
    } = CommandAccess.Dangerous;

    /// <inheritdoc cref="CommandAttribute.Restricted" />
    public bool Restricted
    {
        get;
        init;
    }

    public CommandThread Thread
    {
        get;
        init;
    } = CommandThread.Main;

    /// <summary>The parameters, in the order positional arguments fill them.</summary>
    public IReadOnlyList<CommandParameter> Parameters
    {
        get;
        init;
    } = [];

    /// <summary>
    ///     The one-line summary shown in <c>help</c>: <c>connect [ip] [name]</c>. Angle brackets mark a
    ///     required parameter, square brackets an optional one, and <c>...</c> one that takes several values.
    /// </summary>
    public string Usage
    {
        get
        {
            var builder = new StringBuilder(Name);

            foreach (var parameter in Parameters)
            {
                var many = parameter.IsArray || parameter.Rest ? "..." : "";
                builder.Append(parameter.Required ? $" <{parameter.Name}{many}>" : $" [{parameter.Name}{many}]");
            }

            return builder.ToString();
        }
    }

    /// <summary>Finds a parameter by name. '-' and '_' are the same character here, and case is ignored.</summary>
    public CommandParameter FindParameter(string name)
    {
        var wanted = CommandNaming.Normalize(name);
        return Parameters.FirstOrDefault(parameter => CommandNaming.Normalize(parameter.Name) == wanted);
    }

    /// <summary>
    ///     Builds the descriptor of a command class from its attributes: <see cref="CommandAttribute" /> and
    ///     <see cref="CommandThreadAttribute" /> on the class, and one <see cref="ParameterAttribute" /> per
    ///     property of <paramref name="argumentsType" />. Works for a class in any assembly, because it only
    ///     uses reflection on types the caller hands in.
    /// </summary>
    /// <exception cref="CommandDeclarationException">
    ///     The declaration is wrong in a way that would otherwise only show up when someone runs the command.
    /// </exception>
    public static CommandDescriptor FromAttributes(Type commandType, Type argumentsType)
    {
        ArgumentNullException.ThrowIfNull(commandType);

        var command = commandType.GetCustomAttribute<CommandAttribute>(false)
                      ?? throw new CommandDeclarationException(
                          $"{commandType.FullName} has no [Command(\"name\", \"description\")] attribute, so it " +
                          "has no name to be run by.");

        if (!CommandNaming.IsValidName(command.Name))
        {
            throw new CommandDeclarationException(
                $"{commandType.FullName} is named '{command.Name}'. A command name is 1 to 64 lower case " +
                "letters, digits, '-' or '_', and starts with a letter.");
        }

        var parameters = argumentsType is null || argumentsType == typeof(NoArguments)
            ? []
            : ReadParameters(commandType, argumentsType);

        return new CommandDescriptor
        {
            Name = command.Name,
            Description = command.Description ?? "",
            Access = command.Access,
            Restricted = command.Restricted,
            Thread = commandType.GetCustomAttribute<CommandThreadAttribute>()?.Thread ?? CommandThread.Main,
            Parameters = parameters
        };
    }

    private static List<CommandParameter> ReadParameters(Type commandType, Type argumentsType)
    {
        if (argumentsType.GetConstructor(Type.EmptyTypes) is null)
        {
            throw new CommandDeclarationException(
                $"{argumentsType.FullName} (the arguments of {commandType.FullName}) needs a public constructor " +
                "without parameters, so an empty one can be created and filled in.");
        }

        // An empty instance shows the defaults: whatever the property initialisers set.
        var defaults = Activator.CreateInstance(argumentsType);
        var parameters = new List<CommandParameter>();

        var properties = argumentsType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(property => (Property: property, Attribute: property.GetCustomAttribute<ParameterAttribute>()))
            .Where(pair => pair.Attribute is not null)
            .OrderBy(pair => pair.Attribute.Line)
            .ThenBy(pair => pair.Property.MetadataToken);

        foreach (var (property, attribute) in properties)
        {
            var where = $"{argumentsType.FullName}.{property.Name}";

            if (property.SetMethod is null)
            {
                throw new CommandDeclarationException(
                    $"{where} is marked [Parameter] but cannot be set. Give it 'set' or 'init'.");
            }

            if (!TryClassify(property.PropertyType, out var kind, out var isArray, out var elementType))
            {
                throw new CommandDeclarationException(
                    $"{where} is a {property.PropertyType.Name}, which is not a parameter type. Use string, " +
                    "int, long, float, double, bool, an enum, or an array of one of those.");
            }

            if (attribute.FilePath)
            {
                if (kind != CommandParameterKind.String)
                {
                    throw new CommandDeclarationException($"{where} is marked FilePath, so it must be a string.");
                }

                kind = CommandParameterKind.FilePath;
            }

            if (attribute.Json)
            {
                if (kind != CommandParameterKind.String || isArray || attribute.FilePath)
                {
                    throw new CommandDeclarationException($"{where} is marked Json, so it must be a string and nothing else.");
                }

                kind = CommandParameterKind.Json;
            }

            if (attribute.Rest && elementType != typeof(string))
            {
                throw new CommandDeclarationException(
                    $"{where} is marked Rest, so it must be a string or a string[].");
            }

            var name = string.IsNullOrWhiteSpace(attribute.Name)
                ? CommandNaming.ToSnakeCase(property.Name)
                : attribute.Name;

            if (parameters.Any(existing => CommandNaming.Normalize(existing.Name) == CommandNaming.Normalize(name)))
            {
                throw new CommandDeclarationException($"{where}: there are two parameters called '{name}'.");
            }

            // The compiler marks a property declared with the 'required' keyword with this attribute.
            var required = property.GetCustomAttribute<RequiredMemberAttribute>() is not null;

            parameters.Add(new CommandParameter
            {
                Name = name,
                Kind = kind,
                Description = attribute.Description ?? "",
                IsArray = isArray,
                Required = required,
                Default = required ? null : property.GetValue(defaults),
                EnumValues = kind == CommandParameterKind.Enum
                    ? Enum.GetNames(elementType).Select(CommandNaming.ToSnakeCase).ToArray()
                    : [],
                Minimum = double.IsNaN(attribute.Minimum) ? null : attribute.Minimum,
                Maximum = double.IsNaN(attribute.Maximum) ? null : attribute.Maximum,
                Rest = attribute.Rest,
                ValueType = elementType,
                Property = property
            });
        }

        for (var index = 0; index < parameters.Count; index++)
        {
            var parameter = parameters[index];

            if (parameter.Rest && parameters.Skip(index + 1).Any(later => later.Required || later.Rest))
            {
                throw new CommandDeclarationException(
                    $"{argumentsType.FullName}: '{parameter.Name}' is marked Rest, so it must be the last parameter except for optional ones.");
            }

            // 'cmd [a] <b>' cannot be typed positionally: is one word 'a' or 'b'?
            if (parameter.Required && index > 0 && !parameters[index - 1].Required)
            {
                throw new CommandDeclarationException(
                    $"{argumentsType.FullName}: required parameter '{parameter.Name}' comes after optional " +
                    $"parameter '{parameters[index - 1].Name}'. Declare the required ones first.");
            }
        }

        return parameters;
    }

    private static bool TryClassify(Type type, out CommandParameterKind kind, out bool isArray, out Type elementType)
    {
        isArray = false;
        elementType = type;

        if (type.IsArray && type.GetArrayRank() == 1)
        {
            isArray = true;
            elementType = type.GetElementType();
        }
        else if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IReadOnlyList<>))
        {
            // An array is an IReadOnlyList<T>, so the binder can hand one over.
            isArray = true;
            elementType = type.GetGenericArguments()[0];
        }
        else
        {
            // int? and friends: optional, with "nothing" as the default.
            elementType = Nullable.GetUnderlyingType(type) ?? type;
        }

        if (elementType == typeof(string))
        {
            kind = CommandParameterKind.String;
        }
        else if (elementType == typeof(int) || elementType == typeof(long))
        {
            kind = CommandParameterKind.Integer;
        }
        else if (elementType == typeof(float) || elementType == typeof(double))
        {
            kind = CommandParameterKind.Number;
        }
        else if (elementType == typeof(bool))
        {
            kind = CommandParameterKind.Boolean;
        }
        else if (elementType!.IsEnum)
        {
            kind = CommandParameterKind.Enum;
        }
        else
        {
            kind = default;
            return false;
        }

        return true;
    }
}

/// <summary>
///     The arguments class of a command that takes no parameters: <c>class Exit : Command&lt;NoArguments&gt;</c>.
/// </summary>
public sealed class NoArguments
{
    public static readonly NoArguments Instance = new();
}

/// <summary>
///     A command was declared wrongly: a programming error in the command, found when its descriptor is built.
/// </summary>
public sealed class CommandDeclarationException : Exception
{
    public CommandDeclarationException(string message) : base(message)
    {
    }
}

/// <summary>
///     How names are spelled. Parameters and enum values are snake_case (<c>file_path</c>), which is what JSON
///     tool schemas use; the console accepts a '-' wherever there is a '_', because <c>--file-path</c> is what
///     people type.
/// </summary>
public static class CommandNaming
{
    /// <summary><c>FilePath</c> becomes <c>file_path</c>, <c>FOV</c> becomes <c>fov</c>, <c>HTTPPort</c> becomes <c>http_port</c>.</summary>
    public static string ToSnakeCase(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        var builder = new StringBuilder(name.Length + 4);

        for (var index = 0; index < name.Length; index++)
        {
            var current = name[index];

            if (char.IsUpper(current) && index > 0)
            {
                var afterLower = !char.IsUpper(name[index - 1]) && name[index - 1] != '_';
                var endOfAcronym = char.IsUpper(name[index - 1]) && index + 1 < name.Length &&
                                   char.IsLower(name[index + 1]);

                if (afterLower || endOfAcronym)
                {
                    builder.Append('_');
                }
            }

            builder.Append(char.ToLowerInvariant(current));
        }

        return builder.ToString();
    }

    /// <summary>The form names are compared in: lower case, with '-' turned into '_'.</summary>
    public static string Normalize(string name)
    {
        return (name ?? "").Trim().ToLowerInvariant().Replace('-', '_');
    }

    public static bool IsValidName(string name)
    {
        return !string.IsNullOrEmpty(name)
               && name.Length <= 64
               && name[0] is >= 'a' and <= 'z'
               && name.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_');
    }
}
