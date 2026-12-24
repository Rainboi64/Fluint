//
// CommandBinder.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace Fluint.Layer.Commands;

/// <summary>
///     Turns what a caller sent into typed arguments. This step is called "binding" (web frameworks call it
///     model binding): untyped input on one side, the parameters a command declared on the other.
/// </summary>
/// <remarks>
///     <para>
///         There are two kinds of input and one result. A person types words on the console; an agent sends a
///         JSON object. Both end up as the same <see cref="CommandArguments" />, checked by the same rules, so
///         a command behaves identically whoever calls it and no command parses text by itself.
///     </para>
///     <para><b>Console words</b> (<see cref="FromTokens" />):</para>
///     <list type="bullet">
///         <item>a plain word fills the next parameter, in declaration order (positional);</item>
///         <item><c>--name value</c> or <c>--name=value</c> fills a parameter by name, in any position;</item>
///         <item><c>--flag</c> alone sets a boolean parameter to true;</item>
///         <item>an array parameter takes every remaining plain word, and may be named several times;</item>
///         <item><c>--</c> alone ends the names: every word after it is plain, even if it starts with <c>--</c>;</item>
///         <item>
///             a parameter marked <see cref="ParameterAttribute.Rest" /> takes everything from its position to
///             the end of the line, untouched. Optional parameters declared after it are options: they are given by
///             name, before the text starts.
///         </item>
///     </list>
///     <para>
///         <b>JSON</b> (<see cref="FromJson" />): an object with one property per parameter. A number or a
///         boolean may also be sent as a string (<c>"3"</c>), which is read the way the console reads a word.
///     </para>
///     <para>
///         Numbers are always written with a '.' for the fraction, whatever the computer's language is set to.
///     </para>
/// </remarks>
public static class CommandBinder
{
    /// <exception cref="CommandBindingException">The words do not fit the command's parameters.</exception>
    public static CommandArguments FromTokens(CommandDescriptor descriptor, IReadOnlyList<string> tokens)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        tokens ??= [];

        var parameters = descriptor.Parameters;
        var raw = new Dictionary<CommandParameter, List<string>>();
        var position = 0;
        var namesAllowed = true;

        for (var index = 0; index < tokens.Count; index++)
        {
            var token = tokens[index] ?? "";

            // Parameters that were already given by name are not filled again by position.
            while (position < parameters.Count && !parameters[position].IsArray && raw.ContainsKey(parameters[position]))
            {
                position++;
            }

            // Options declared after a Rest parameter can be given by name as long as it has not started.
            if (position < parameters.Count && parameters[position].Rest
                                            && !(namesAllowed && IsOptionAfter(descriptor, position, token)))
            {
                raw[parameters[position]] = tokens.Skip(index).Select(rest => rest ?? "").ToList();
                break;
            }

            if (namesAllowed && token == "--")
            {
                namesAllowed = false;
                continue;
            }

            if (namesAllowed && LooksLikeName(token))
            {
                var equals = token.IndexOf('=');
                var name = equals < 0 ? token[2..] : token[2..equals];
                var parameter = descriptor.FindParameter(name) ?? throw UnknownParameter(descriptor, name);

                string value;

                if (equals >= 0)
                {
                    value = token[(equals + 1)..];
                }
                else if (parameter.Kind == CommandParameterKind.Boolean && !parameter.IsArray)
                {
                    // '--flag' alone means true; '--flag off' is also understood. A digit after the flag is
                    // left alone: in '--flag 1' the 1 is more likely the next positional argument.
                    var next = index + 1 < tokens.Count ? tokens[index + 1] : null;
                    var nextIsBoolean = !string.IsNullOrEmpty(next) && !char.IsDigit(next[0]) && TryParseBoolean(next, out _);
                    value = nextIsBoolean ? tokens[++index] : "true";
                }
                else if (index + 1 < tokens.Count)
                {
                    value = tokens[++index] ?? "";
                }
                else
                {
                    throw new CommandBindingException(parameter.Name,
                        $"parameter '{parameter.Name}': '--{name}' needs a value after it");
                }

                Add(raw, parameter, value);
                continue;
            }

            if (position >= parameters.Count)
            {
                throw new CommandBindingException(null, parameters.Count == 0
                    ? $"unexpected argument '{token}': '{descriptor.Name}' takes no parameters"
                    : $"unexpected argument '{token}': '{descriptor.Name}' takes {parameters.Count} parameter(s): " +
                      string.Join(", ", parameters.Select(parameter => parameter.Name)));
            }

            Add(raw, parameters[position], token);
        }

        var values = new Dictionary<string, object>(StringComparer.Ordinal);

        foreach (var (parameter, words) in raw)
        {
            if (parameter.IsArray)
            {
                values[parameter.Name] = ToArray(parameter, words.Select(word => ConvertWord(parameter, word)));
            }
            else if (parameter.Rest)
            {
                values[parameter.Name] = string.Join(' ', words);
            }
            else
            {
                values[parameter.Name] = ConvertWord(parameter, words[0]);
            }
        }

        return Finish(descriptor, values);
    }

    /// <param name="descriptor">The command being called.</param>
    /// <param name="arguments">
    ///     A JSON object with one property per parameter. An undefined or null element means "no arguments".
    /// </param>
    /// <exception cref="CommandBindingException">The object does not fit the command's parameters.</exception>
    public static CommandArguments FromJson(CommandDescriptor descriptor, JsonElement arguments)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        var values = new Dictionary<string, object>(StringComparer.Ordinal);

        if (arguments.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
        {
            return Finish(descriptor, values);
        }

        if (arguments.ValueKind != JsonValueKind.Object)
        {
            throw new CommandBindingException(null,
                $"the arguments of '{descriptor.Name}' must be a JSON object, not {Describe(arguments)}");
        }

        foreach (var property in arguments.EnumerateObject())
        {
            var parameter = descriptor.FindParameter(property.Name) ?? throw UnknownParameter(descriptor, property.Name);

            if (values.ContainsKey(parameter.Name))
            {
                throw new CommandBindingException(parameter.Name, $"parameter '{parameter.Name}' was given twice");
            }

            // An explicit null is the same as leaving the parameter out.
            if (property.Value.ValueKind == JsonValueKind.Null)
            {
                continue;
            }

            if (!parameter.IsArray)
            {
                values[parameter.Name] = ConvertJson(parameter, property.Value);
                continue;
            }

            if (property.Value.ValueKind != JsonValueKind.Array)
            {
                throw new CommandBindingException(parameter.Name,
                    $"parameter '{parameter.Name}' must be an array, not {Describe(property.Value)}");
            }

            values[parameter.Name] = ToArray(parameter,
                property.Value.EnumerateArray().Select(element => ConvertJson(parameter, element)));
        }

        return Finish(descriptor, values);
    }

    /// <summary>
    ///     What is wrong with one value before the command runs, or null when it fits. For whoever asks a person for the values one by one.
    /// </summary>
    /// <param name="parameter">What the value is for.</param>
    /// <param name="value">As it is written on the console; several words for an array.</param>
    public static string ProblemOf(CommandParameter parameter, string value)
    {
        ArgumentNullException.ThrowIfNull(parameter);
        value ??= "";
        try
        {
            foreach (var word in parameter.IsArray ? value.Split(' ', StringSplitOptions.RemoveEmptyEntries) : [value])
            {
                ConvertWord(parameter, word);
            }

            return parameter.Required && value.Length == 0 ? "something is needed here" : null;
        }
        catch (CommandBindingException exception)
        {
            // Whoever asked for this value knows which one it is.
            var start = $"parameter '{parameter.Name}': ";
            return exception.Message.StartsWith(start, StringComparison.Ordinal) ? exception.Message[start.Length..] : exception.Message;
        }
    }

    /// <summary>The check both inputs share: nothing required is missing.</summary>
    private static CommandArguments Finish(CommandDescriptor descriptor, Dictionary<string, object> values)
    {
        var missing = descriptor.Parameters
            .Where(parameter => parameter.Required && !values.ContainsKey(parameter.Name))
            .Select(parameter => $"'{parameter.Name}'")
            .ToList();

        if (missing.Count > 0)
        {
            throw new CommandBindingException(missing[0].Trim('\''), missing.Count == 1
                ? $"missing required parameter {missing[0]}"
                : $"missing required parameters {string.Join(", ", missing)}");
        }

        return new CommandArguments(descriptor, values);
    }

    private static bool IsOptionAfter(CommandDescriptor descriptor, int rest, string token)
    {
        return LooksLikeName(token) && descriptor.FindParameter(token[2..].Split('=')[0]) is { } parameter
                                    && descriptor.Parameters.Skip(rest + 1).Contains(parameter);
    }

    private static void Add(Dictionary<CommandParameter, List<string>> raw, CommandParameter parameter, string value)
    {
        if (!raw.TryGetValue(parameter, out var words))
        {
            raw[parameter] = [value];
            return;
        }

        if (!parameter.IsArray)
        {
            throw new CommandBindingException(parameter.Name, $"parameter '{parameter.Name}' was given twice");
        }

        words.Add(value);
    }

    /// <summary>
    ///     '--' followed by a letter. '-5' and '--5' are numbers or plain text, never names, so negative
    ///     numbers need no special treatment.
    /// </summary>
    private static bool LooksLikeName(string token)
    {
        return token.Length > 2 && token[0] == '-' && token[1] == '-' && char.IsLetter(token[2]);
    }

    /// <summary>One console word to one value of the parameter's type.</summary>
    private static object ConvertWord(CommandParameter parameter, string word)
    {
        switch (parameter.Kind)
        {
            case CommandParameterKind.Integer:
                if (!long.TryParse(word, NumberStyles.Integer, CultureInfo.InvariantCulture, out var whole))
                {
                    throw Invalid(parameter, $"'{word}' is not a whole number");
                }

                return Narrow(parameter, whole);

            case CommandParameterKind.Number:
                if (!double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
                    || !double.IsFinite(number))
                {
                    throw Invalid(parameter, $"'{word}' is not a number");
                }

                return Narrow(parameter, number);

            case CommandParameterKind.Boolean:
                if (!TryParseBoolean(word, out var flag))
                {
                    throw Invalid(parameter, $"'{word}' is not true or false");
                }

                return flag;

            case CommandParameterKind.Enum:
                return ParseEnum(parameter, word);

            default:
                return word;
        }
    }

    /// <summary>One JSON value to one value of the parameter's type.</summary>
    private static object ConvertJson(CommandParameter parameter, JsonElement element)
    {
        // "3", "true" and "vertex" in quotes: read like a console word. Agents send these often.
        if (element.ValueKind == JsonValueKind.String)
        {
            return ConvertWord(parameter, element.GetString() ?? "");
        }

        switch (parameter.Kind)
        {
            case CommandParameterKind.Integer when element.ValueKind == JsonValueKind.Number:
                if (element.TryGetInt64(out var whole))
                {
                    return Narrow(parameter, whole);
                }

                // 3.0 is a whole number written with a fraction; 3.5 is not.
                var asDouble = element.GetDouble();
                if (asDouble == Math.Floor(asDouble) && Math.Abs(asDouble) < 9e15)
                {
                    return Narrow(parameter, (long)asDouble);
                }

                throw Invalid(parameter, $"{element.GetRawText()} is not a whole number");

            case CommandParameterKind.Number when element.ValueKind == JsonValueKind.Number:
                return Narrow(parameter, element.GetDouble());

            case CommandParameterKind.Boolean when element.ValueKind is JsonValueKind.True or JsonValueKind.False:
                return element.GetBoolean();

            case CommandParameterKind.Json when element.ValueKind is JsonValueKind.Object or JsonValueKind.Array:
                return element.GetRawText();
        }

        var expected = parameter.Kind switch
        {
            CommandParameterKind.Integer => "a whole number",
            CommandParameterKind.Number => "a number",
            CommandParameterKind.Boolean => "true or false",
            CommandParameterKind.Enum => $"one of: {string.Join(", ", parameter.EnumValues)}",
            CommandParameterKind.Json => "a JSON object or list",
            _ => "a string"
        };

        throw Invalid(parameter, $"expected {expected}, not {Describe(element)}");
    }

    /// <summary>Checks the range, then converts to the exact C# type of the property (long to int, double to float).</summary>
    private static object Narrow(CommandParameter parameter, double number)
    {
        if (parameter.Minimum is { } minimum && number < minimum)
        {
            throw Invalid(parameter, $"{Format(number)} is below the minimum of {Format(minimum)}");
        }

        if (parameter.Maximum is { } maximum && number > maximum)
        {
            throw Invalid(parameter, $"{Format(number)} is above the maximum of {Format(maximum)}");
        }

        var type = parameter.ElementType;

        if (type == typeof(float))
        {
            return (float)number;
        }

        if (type == typeof(double))
        {
            return number;
        }

        if (type == typeof(int))
        {
            if (number is < int.MinValue or > int.MaxValue)
            {
                throw Invalid(parameter, $"{Format(number)} does not fit: the limit is {int.MaxValue}");
            }

            return (int)number;
        }

        return (long)number;
    }

    private static object Narrow(CommandParameter parameter, long whole)
    {
        // Above 2^53 a double cannot hold every whole number; no parameter here needs values that large.
        return Narrow(parameter, (double)whole);
    }

    private static object ParseEnum(CommandParameter parameter, string word)
    {
        var wanted = CommandNaming.Normalize(word);
        var type = parameter.ValueType is { IsEnum: true } ? parameter.ValueType : null;

        for (var index = 0; index < parameter.EnumValues.Count; index++)
        {
            if (CommandNaming.Normalize(parameter.EnumValues[index]) != wanted)
            {
                continue;
            }

            // EnumValues was built from Enum.GetNames in the same order, so the index picks the member.
            return type is null ? parameter.EnumValues[index] : Enum.Parse(type, Enum.GetNames(type)[index]);
        }

        // 'FooBar' typed the C# way instead of 'foo_bar'.
        if (type is not null && Enum.TryParse(type, word, true, out var parsed) && Enum.IsDefined(type, parsed!)
            && !long.TryParse(word, out _))
        {
            return parsed;
        }

        foreach (var value in type is null ? Array.Empty<object>() : Enum.GetValues(type))
        {
            foreach (var name in AlsoNamedAttribute.Of((Enum)value))
            {
                if (CommandNaming.Normalize(name) == wanted)
                {
                    return value;
                }
            }
        }

        throw Invalid(parameter, $"'{word}' is not one of: {string.Join(", ", parameter.EnumValues)}");
    }

    private static bool TryParseBoolean(string word, out bool value)
    {
        switch (word.Trim().ToLowerInvariant())
        {
            case "true" or "on" or "yes" or "1":
                value = true;
                return true;
            case "false" or "off" or "no" or "0":
                value = false;
                return true;
            default:
                value = false;
                return false;
        }
    }

    /// <summary>A typed array (int[], not object[]), so it can be assigned to the property as it is.</summary>
    private static Array ToArray(CommandParameter parameter, IEnumerable<object> items)
    {
        var list = items.ToList();
        var array = Array.CreateInstance(parameter.ElementType, list.Count);

        for (var index = 0; index < list.Count; index++)
        {
            array.SetValue(list[index], index);
        }

        return array;
    }

    private static CommandBindingException Invalid(CommandParameter parameter, string problem)
    {
        return new CommandBindingException(parameter.Name, $"parameter '{parameter.Name}': {problem}");
    }

    private static CommandBindingException UnknownParameter(CommandDescriptor descriptor, string name)
    {
        var known = descriptor.Parameters.Count == 0
            ? $"'{descriptor.Name}' takes no parameters"
            : $"'{descriptor.Name}' takes: {string.Join(", ", descriptor.Parameters.Select(parameter => parameter.Name))}";

        return new CommandBindingException(name, $"unknown parameter '{name}': {known}");
    }

    private static string Describe(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.Object => "an object",
            JsonValueKind.Array => "an array",
            JsonValueKind.String => $"the string \"{element.GetString()}\"",
            JsonValueKind.Number => $"the number {element.GetRawText()}",
            JsonValueKind.True or JsonValueKind.False => $"the boolean {element.GetRawText()}",
            _ => "null"
        };
    }

    private static string Format(double number)
    {
        return number.ToString("0.###############", CultureInfo.InvariantCulture);
    }
}

/// <summary>
///     The arguments a caller sent do not fit the command. The message names the parameter and says what is
///     wrong with it, in words a person or an agent can act on. It is the caller's mistake, not a bug.
/// </summary>
public sealed class CommandBindingException : Exception
{
    public CommandBindingException(string parameterName, string message) : base(message)
    {
        ParameterName = parameterName;
    }

    /// <summary>The parameter the problem is about, or null when it is about the call as a whole.</summary>
    public string ParameterName
    {
        get;
    }
}
