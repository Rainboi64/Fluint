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
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Tools;

/// <summary>
///     The shapes that the block tool offers: every registered operation whose name starts with <c>create_</c> and whose
///     place and size can be read from a box that somebody drew. A shape that another module adds appears by itself, with
///     fields for its own parameters.
/// </summary>
/// <remarks>
///     Most shapes ask for the box itself, as <c>min</c> and <c>max</c>. Others ask for a point and some lengths, such as
///     <c>center</c>, <c>radius</c> and <c>height</c>; <see cref="Placement" /> works those out from the same box, so the
///     person draws every shape the same way.
/// </remarks>
public static class Shapes
{
    private const string Prefix = "create_";

    // Filled in from fields that are always there.
    private static readonly string[] Common = ["name", "material", "group"];

    // And those that say where something is on a wall.
    private static readonly string[] WallFields = ["wall", "at", "width", "height"], WallPlaces = [.. WallFields, "floor", "sill_height"];

    private static readonly LevelBounds AnyBox = new(Vector3.Zero, Vector3.One);

    public static IReadOnlyList<OperationInfo> Of(IEnumerable<OperationInfo> operations)
    {
        return operations.Where(operation => operation.Name.StartsWith(Prefix, StringComparison.Ordinal)
                                             && Placement(operation, AnyBox) != null).ToList();
    }

    /// <summary>
    ///     What is drawn on a wall and becomes a part of it at once, such as a door: every operation that asks for a <c>wall</c>, a point <c>at</c> it, a <c>width</c> and a <c>height</c>.
    /// </summary>
    public static IReadOnlyList<OperationInfo> OnWalls(IEnumerable<OperationInfo> operations)
    {
        return operations.Where(operation => operation.Name.StartsWith(Prefix, StringComparison.Ordinal) && WallFields.All(field => Has(operation, field))).ToList();
    }

    /// <summary>The request for one of <see cref="OnWalls" />.</summary>
    /// <param name="state">What was chosen.</param>
    /// <param name="shape">What to build.</param>
    /// <param name="wall">The id of the wall.</param>
    /// <param name="bounds">The box around the wall. What is drawn beyond it is left out.</param>
    /// <param name="drawn">The rectangle on the wall.</param>
    /// <param name="isOnFloor">One walks through what has no sill, so that goes down to the foot of the wall when it nearly does.</param>
    public static string RequestOnWall(MapState state, OperationInfo shape, string wall, LevelBounds bounds, LevelBounds drawn, bool isOnFloor)
    {
        const float step = 0.5f;
        const string sill = "sill_height";
        var (low, high) = (MathF.Max(drawn.Min.Y, bounds.Min.Y), MathF.Min(drawn.Max.Y, bounds.Max.Y));
        low = isOnFloor && !Has(shape, sill) && low - bounds.Min.Y < step ? bounds.Min.Y : low;
        var request = new JsonObject
        {
            ["op"] = shape.Name, ["wall"] = wall, ["at"] = Json(drawn.Center), ["width"] = MathF.Sqrt(drawn.Size.X * drawn.Size.X + drawn.Size.Z * drawn.Size.Z), ["height"] = high - low, ["floor"] = low
        };
        if (Has(shape, sill))
        {
            request[sill] = 0;
        }

        foreach (var option in OptionsOf(shape))
        {
            if (state.ShapeOptions.TryGetValue(shape.Name, out var chosen) && chosen[option.Name] is { } value)
            {
                request[option.Name] = JsonNode.Parse(value);
            }
        }

        return request.ToJsonString();
    }

    /// <summary>
    ///     Operations that make something solid but need more than a box, such as a list of corners. Not the one that pulls up an
    ///     outline: lines are drawn for that.
    /// </summary>
    public static IReadOnlyList<OperationInfo> NotDrawable(IEnumerable<OperationInfo> operations)
    {
        return operations.Where(operation => operation.Name.StartsWith(Prefix, StringComparison.Ordinal)
                                             && Has(operation, "material") && !(Has(operation, "points") && Has(operation, "by")) && !WallFields.All(field => Has(operation, field))
                                             && Placement(operation, AnyBox) == null).ToList();
    }

    /// <summary>
    ///     The parameters that say where the shape is and how large, calculated from the box. Null when they cannot be: then
    ///     the shape cannot be drawn with the mouse.
    /// </summary>
    public static JsonObject? Placement(OperationInfo shape, LevelBounds box)
    {
        var placed = new JsonObject();
        var (hasPlace, hasSize) = (false, false);
        foreach (var parameter in shape.Parameters)
        {
            switch (parameter)
            {
                case { Name: "min", Type: "vector3" }:
                    placed["min"] = Json(box.Min);
                    hasPlace = true;
                    break;
                case { Name: "max", Type: "vector3" }:
                    placed["max"] = Json(box.Max);
                    hasSize = true;
                    break;
                case { Name: "center" or "centre" or "middle" or "base" or "base_center" or "bottom" or "position" or "origin", Type: "vector3" }:
                    placed[parameter.Name] = Json(IsOnFloor(parameter) ? box.Center with { Y = box.Min.Y } : box.Center);
                    hasPlace = true;
                    break;
                case { Name: "size", Type: "vector3" }:
                    placed["size"] = Json(box.Size);
                    hasSize = true;
                    break;
                case { Type: "number", Name: "height" or "width" or "depth" or "length" or "radius" or "outer_radius" or "diameter" }:
                    var ground = Math.Min(box.Size.X, box.Size.Z);
                    placed[parameter.Name] = parameter.Name switch
                    {
                        "height" => box.Size.Y,
                        "width" => box.Size.X,
                        "depth" or "length" => box.Size.Z,
                        "diameter" => ground,
                        _ => ground / 2
                    };
                    hasSize |= parameter.Required;
                    break;
            }
        }

        // A box shape may have a "height" that means something else, for example that of a door.
        if (placed.ContainsKey("min") && placed.ContainsKey("max"))
        {
            foreach (var name in placed.Select(entry => entry.Key).Where(name => name is not ("min" or "max")).ToList())
            {
                placed.Remove(name);
            }

            // A roof lies flat on what is below it, and the height of the box is how high it rises from there.
            if (shape.Parameters.Any(parameter => parameter is { Name: "rise", Type: "number" }))
            {
                placed["max"] = Json(box.Max with { Y = box.Min.Y });
                placed["rise"] = box.Size.Y;
            }
        }

        var missing = shape.Parameters.Any(parameter => parameter.Required && !placed.ContainsKey(parameter.Name)
                                                                            && (parameter.Type.StartsWith("vector", StringComparison.Ordinal)
                                                                                || parameter.Type is "faces" or "edge" or "object"
                                                                                || parameter.Type.EndsWith("[]", StringComparison.Ordinal)));
        return hasPlace && hasSize && !missing ? placed : null;
    }

    // "center" can be the middle of the shape or of the circle it stands on. Only the description tells.
    private static bool IsOnFloor(OperationParameter parameter)
    {
        return parameter.Name is "base" or "base_center" or "bottom" or "position" or "origin"
               || ((string[])["bottom", "floor", "foot", "ground", "base"]).Any(word =>
                   parameter.Description.Contains(word, StringComparison.OrdinalIgnoreCase));
    }

    private static JsonArray Json(Vector3 vector)
    {
        return new JsonArray(vector.X, vector.Y, vector.Z);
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
        var placed = Placement(shape, AnyBox);
        return shape.Parameters.Where(parameter => !Has(shape, "wall") || !WallPlaces.Contains(parameter.Name)).Where(parameter => !Common.Contains(parameter.Name) && placed?.ContainsKey(parameter.Name) != true);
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
    /// <param name="state">What was chosen.</param>
    /// <param name="shape">What to build.</param>
    /// <param name="box">Where.</param>
    /// <param name="towards">For a shape that can lie: the axis of the world to turn it to, unless the person has chosen one.</param>
    public static string Request(MapState state, OperationInfo shape, LevelBounds box, LevelAxis? towards = null)
    {
        var request = Placement(shape, box) ?? [];
        request["op"] = shape.Name;
        if (state.Material.Length > 0 && Has(shape, "material"))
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

        const string axis = "axis";
        if (towards is { } way && shape.Parameters.Any(parameter => parameter is { Name: axis, Type: "choice" })
            && !(state.ShapeOptions.TryGetValue(shape.Name, out var chosen) && chosen[axis] != null))
        {
            request[axis] = way.ToString().ToLowerInvariant();
        }

        return request.ToJsonString();
    }

    private static bool Has(OperationInfo operation, string name)
    {
        return operation.Parameters.Any(parameter => parameter.Name == name);
    }
}
