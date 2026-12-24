//
// CommandSchema.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Fluint.Layer.Commands;

/// <summary>
///     Writes a command's parameters as a JSON Schema: the standard, machine-readable way to say "this is
///     what a valid JSON value looks like". An AI agent is given this schema with each tool and builds its
///     arguments to fit it, which is why a command has to declare its parameters instead of parsing text.
/// </summary>
public static class CommandSchema
{
    /// <summary>
    ///     The schema of the JSON object a caller passes as arguments: one property per parameter, with its
    ///     type, description, allowed values, range and default; the required ones listed; nothing else
    ///     allowed. It describes exactly what <see cref="CommandBinder.FromJson" /> accepts. The one that takes
    ///     all the rest is last: an agent writes its arguments in this order, so the short ones, such as a
    ///     label, are known before a long list begins.
    /// </summary>
    public static JsonElement ForArguments(CommandDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        var schema = new JsonObject { ["type"] = "object" };

        if (descriptor.Parameters.Count > 0)
        {
            var properties = new JsonObject();

            foreach (var parameter in descriptor.Parameters.OrderBy(parameter => parameter.Rest))
            {
                properties[parameter.Name] = ForParameter(parameter);
            }

            schema["properties"] = properties;

            var required = descriptor.Parameters.Where(parameter => parameter.Required).ToList();

            if (required.Count > 0)
            {
                schema["required"] = new JsonArray(required.Select(parameter => (JsonNode)parameter.Name).ToArray());
            }
        }

        schema["additionalProperties"] = false;

        return JsonSerializer.SerializeToElement(schema);
    }

    private static JsonObject ForParameter(CommandParameter parameter)
    {
        var value = new JsonObject();

        switch (parameter.Kind)
        {
            case CommandParameterKind.Integer:
                value["type"] = "integer";
                break;
            case CommandParameterKind.Number:
                value["type"] = "number";
                break;
            case CommandParameterKind.Boolean:
                value["type"] = "boolean";
                break;
            case CommandParameterKind.Enum:
                value["type"] = "string";
                value["enum"] = new JsonArray(parameter.EnumValues.Select(word => (JsonNode)word).ToArray());
                break;
            case CommandParameterKind.Json:
                value["type"] = new JsonArray("object", "array", "string");
                value["items"] = new JsonObject { ["type"] = "object" };
                break;
            default:
                // A file path is a string to JSON Schema; the description says what it is.
                value["type"] = "string";
                break;
        }

        if (parameter.Minimum is { } minimum)
        {
            value["minimum"] = minimum;
        }

        if (parameter.Maximum is { } maximum)
        {
            value["maximum"] = maximum;
        }

        if (!parameter.IsArray)
        {
            Describe(value, parameter);
            return value;
        }

        var array = new JsonObject { ["type"] = "array", ["items"] = value };
        Describe(array, parameter);
        return array;
    }

    private static void Describe(JsonObject schema, CommandParameter parameter)
    {
        var description = parameter.Description ?? "";

        if (parameter.Kind == CommandParameterKind.FilePath)
        {
            description = $"{description} (A file path.)".TrimStart();
        }

        if (description.Length > 0)
        {
            schema["description"] = description;
        }

        var fallback = DefaultAsJson(parameter);

        if (fallback is not null)
        {
            schema["default"] = fallback;
        }
    }

    private static JsonNode DefaultAsJson(CommandParameter parameter)
    {
        return parameter.Default switch
        {
            null => null,
            string text => text,
            bool flag => flag,
            Enum word => CommandNaming.ToSnakeCase(word.ToString()),
            int or long => Convert.ToInt64(parameter.Default),
            float single => Math.Round((double)single, 6),
            double number => number,
            // An empty list as the default says nothing, so it is left out.
            IEnumerable items when items.Cast<object>().Any() => JsonSerializer.SerializeToNode(items.Cast<object>().ToArray()),
            _ => null
        };
    }
}
