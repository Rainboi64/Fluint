//
// Shapes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;

namespace Fluint.Editor.Map.Tools;

/// <summary>
///     The shapes that the block tool offers: every registered operation whose name starts with <c>create_</c> and that
///     fills a box given as <c>min</c> and <c>max</c>. A shape that another module adds appears by itself, with fields for
///     its own parameters.
/// </summary>
public static class Shapes
{
    private const string Prefix = "create_";

    // Filled in by the tool itself or from fields that are always there.
    private static readonly string[] Common = ["min", "max", "name", "material", "group"];

    public static IReadOnlyList<OperationInfo> Of(IEnumerable<OperationInfo> operations)
    {
        return operations.Where(operation => operation.Name.StartsWith(Prefix, StringComparison.Ordinal)
                                                         && IsCorner(operation, "min") && IsCorner(operation, "max")).ToList();
    }

    /// <summary><c>create_round_tower</c> becomes "Round tower".</summary>
    public static string TitleOf(string operation)
    {
        var words = operation.StartsWith(Prefix, StringComparison.Ordinal) ? operation[Prefix.Length..] : operation;
        words = words.Replace('_', ' ');
        return words.Length == 0 ? operation : char.ToUpperInvariant(words[0]) + words[1..];
    }

    /// <summary>The parameters that are this shape's own.</summary>
    public static IEnumerable<OperationParameter> OptionsOf(OperationInfo shape)
    {
        return shape.Parameters.Where(parameter => !Common.Contains(parameter.Name));
    }

    /// <summary>
    ///     The value an option has at the moment as JSON: what was chosen, else the operation's default, else a guess that
    ///     fits the box. Null when the operation should decide.
    /// </summary>
    public static string? ValueOf(MapState state, OperationInfo shape, OperationParameter option, LevelBounds box)
    {
        if (state.ShapeOptions.TryGetValue(shape.Name, out var chosen) && chosen[option.Name] is { } value)
        {
            return value;
        }

        if (option.Default != null || !option.Required)
        {
            return option.Default;
        }

        // Required, so somebody has to say something. These suit the shapes there are; for one of another module they are
        // a start that can be changed in the panel.
        return option.Type switch
        {
            // Steps of a stair are about 18 cm high.
            "integer" => Math.Clamp((int)MathF.Round(box.Size.Y / 0.18f), 2, 200).ToString(CultureInfo.InvariantCulture),
            "number" => MathF.Round(Math.Max(Math.Min(box.Size.X, Math.Min(box.Size.Y, box.Size.Z)) / 4, 0.05f), 3)
                .ToString(CultureInfo.InvariantCulture),
            "choice" => $"\"{option.Choices?.FirstOrDefault()}\"",
            "boolean" => "false",
            "text" => "\"\"",
            _ => null
        };
    }

    /// <summary>The request that builds the shape, for <see cref="ILevelEditor.ExecuteJson" />.</summary>
    public static string Request(MapState state, OperationInfo shape, LevelBounds box)
    {
        var request = new JsonObject
        {
            ["op"] = shape.Name,
            ["min"] = new JsonArray(box.Min.X, box.Min.Y, box.Min.Z),
            ["max"] = new JsonArray(box.Max.X, box.Max.Y, box.Max.Z)
        };
        if (state.Material.Length > 0 && shape.Parameters.Any(parameter => parameter.Name == "material"))
        {
            request["material"] = state.Material;
        }

        foreach (var option in OptionsOf(shape))
        {
            if (ValueOf(state, shape, option, box) is { } value)
            {
                request[option.Name] = JsonNode.Parse(value);
            }
        }

        return request.ToJsonString();
    }

    private static bool IsCorner(OperationInfo operation, string name)
    {
        return operation.Parameters.Any(parameter => parameter is { Type: "vector3", Required: true } && parameter.Name == name);
    }
}
