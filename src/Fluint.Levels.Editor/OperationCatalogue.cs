//
// OperationCatalogue.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Editor;

/// <summary>
///     Finds operations and reads their requests from JSON. It remembers nothing: the operations are passed in
///     fresh for every call, so one that was replaced a moment ago is used in its new version.
/// </summary>
internal static class OperationCatalogue
{
    public static OperationInfo Describe(ILevelOperation operation)
    {
        var type = operation.RequestType;
        var blank = Blank(type);
        var parameters = Parameters(type).Select(parameter => parameter.Required || blank == null
            ? parameter
            : parameter with { Default = DefaultOf(blank, parameter.Name) }).ToList();
        return new OperationInfo(operation.Name, operation.Description, parameters);
    }

    // A request nobody filled in has the default values. ("required" is a rule of the compiler; reflection ignores it.)
    private static object? Blank(Type type)
    {
        return type.GetConstructor(Type.EmptyTypes) == null ? null : Activator.CreateInstance(type);
    }

    private static string? DefaultOf(object blank, string parameter)
    {
        var property = blank.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .First(candidate => JsonNamingPolicy.SnakeCaseLower.ConvertName(candidate.Name) == parameter);
        return property.GetValue(blank) switch
        {
            null or "" or System.Collections.ICollection { Count: 0 } => null, // Nothing worth telling.
            var value => LevelJson.Serialize(value)
        };
    }

    public static ILevelOperation ByRequest(IEnumerable<ILevelOperation> operations, Type requestType)
    {
        var matches = operations.Where(operation => operation.RequestType == requestType).ToList();
        return matches.Count switch
        {
            1 => matches[0],
            0 => throw new LevelEditException("unknown_operation", $"No operation takes a {requestType.Name}.",
                "Is the module that provides it loaded?"),
            _ => throw Several(matches)
        };
    }

    public static (ILevelOperation Operation, object Request) Read(IReadOnlyList<ILevelOperation> operations,
        JsonElement step)
    {
        if (step.ValueKind != JsonValueKind.Object || !step.TryGetProperty("op", out var op)
                                                   || op.ValueKind != JsonValueKind.String)
        {
            throw new LevelEditException("invalid_json", "A step must be an object with an \"op\".",
                "For example {\"op\": \"create_box\", \"min\": [0, 0, 0], \"max\": [2, 1, 2]}.");
        }

        var name = op.GetString()!;
        var matches = operations.Where(candidate => candidate.Name == name).ToList();
        if (matches.Count > 1)
        {
            throw Several(matches);
        }

        if (matches.Count == 0)
        {
            var known = operations.Select(candidate => candidate.Name).Order(StringComparer.Ordinal);
            throw new LevelEditException("unknown_operation", $"There is no operation \"{name}\".",
                $"There are: {string.Join(", ", known)}.");
        }

        var operation = matches[0];
        var parameters = Parameters(operation.RequestType);
        var usage = "Parameters: " + string.Join(", ",
            parameters.Select(p => $"{p.Name} ({p.Type}{(p.Required ? ", required" : "")})")) + ".";
        var given = new JsonObject();
        foreach (var property in step.EnumerateObject().Where(property => property.Name != "op"))
        {
            if (parameters.All(parameter => parameter.Name != property.Name))
            {
                throw new LevelEditException("invalid_parameter", $"{name} has no parameter \"{property.Name}\".", usage);
            }

            given[property.Name] = JsonNode.Parse(property.Value.GetRawText());
        }

        var missing = parameters.Where(p => p.Required && given[p.Name] == null).Select(p => $"\"{p.Name}\"").ToList();
        if (missing.Count > 0)
        {
            throw new LevelEditException("missing_parameter", $"{name} needs {string.Join(" and ", missing)}.", usage);
        }

        try
        {
            return (operation, LevelJson.Deserialize(given.ToJsonString(), operation.RequestType));
        }
        catch (JsonException exception)
        {
            var path = (exception.Path ?? "$").TrimStart('$', '.');
            var parameter = parameters.FirstOrDefault(p => path == p.Name || path.StartsWith(p.Name + "[", StringComparison.Ordinal)
                                                                         || path.StartsWith(p.Name + ".", StringComparison.Ordinal));
            var reason = parameter == null ? exception.Message
                : exception.Message.StartsWith("The JSON value", StringComparison.Ordinal)
                    ? $"Expected {Expected(parameter)}."
                    : exception.Message.Split(" Path:")[0];
            throw new LevelEditException("invalid_parameter",
                $"The parameter \"{(path.Length == 0 ? "?" : path)}\" of {name} is not valid. {reason}", usage);
        }
    }

    private static string Expected(OperationParameter parameter)
    {
        return parameter.Choices != null ? $"one of {string.Join(", ", parameter.Choices)}" : $"a value of type {parameter.Type}";
    }

    private static LevelEditException Several(List<ILevelOperation> matches)
    {
        return new LevelEditException("ambiguous_operation",
            $"Several modules provide \"{matches[0].Name}\": {string.Join(", ", matches.Select(m => m.GetType().FullName))}.",
            "Deactivate all but one of them in the module manifest.");
    }

    private static List<OperationParameter> Parameters(Type request)
    {
        return request.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.CanWrite)
            .Select(property =>
            {
                var type = property.PropertyType;
                var (form, element) = Form(type);
                return new OperationParameter(JsonNamingPolicy.SnakeCaseLower.ConvertName(property.Name), form,
                    property.IsDefined(typeof(RequiredMemberAttribute)),
                    property.GetCustomAttribute<DescriptionAttribute>()?.Description ?? "",
                    element.IsEnum
                        ? Enum.GetNames(element).Select(JsonNamingPolicy.SnakeCaseLower.ConvertName).ToList()
                        : null) { Count = property.GetCustomAttribute<CountAttribute>() is { } count ? (count.Least, count.Most) : null };
            }).ToList();
    }

    private static (string Form, Type Element) Form(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type.IsArray || (type.IsGenericType && type.GetGenericArguments().Length == 1
                                                && typeof(System.Collections.IEnumerable).IsAssignableFrom(type)))
        {
            var (form, element) = Form(type.IsArray ? type.GetElementType()! : type.GetGenericArguments()[0]);
            return (form + "[]", element);
        }

        var name = type == typeof(string) ? "text"
            : type == typeof(bool) ? "boolean"
            : type == typeof(int) || type == typeof(long) ? "integer"
            : type == typeof(float) || type == typeof(double) ? "number"
            : type == typeof(Vector2) ? "vector2"
            : type == typeof(Vector3) ? "vector3"
            : type == typeof(FaceSelector) ? "faces"
            : type == typeof(SolidEdge) ? "edge"
            : type == typeof(PropertyMap) ? "properties"
            : type.IsEnum ? "choice"
            : "object";
        return (name, type);
    }
}
