//
// EntityForm.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Values;

namespace Fluint.Layer.Levels;

/// <summary>What a class of entities has, so that nobody has to know the names of its properties.</summary>
/// <remarks>
///     An entity may still have any other property, and values that are not allowed stay in the level as they are: whoever reads them
///     with <see cref="Read" /> gets the default. Do not keep one longer than needed, <see cref="Values" /> can be from a module.
/// </remarks>
/// <param name="ClassName">As it is written into the level.</param>
/// <param name="Values">A record whose values are marked with <see cref="ValueAttribute" />.</param>
public sealed record EntityForm(string ClassName, Type Values)
{
    /// <summary>Whether it matters where it looks to. Its direction is north (-Z), turned by its <see cref="Pose" />.</summary>
    public bool HasDirection
    {
        get;
        init;
    }

    /// <summary>Whether a block of this class is only an area that the game knows about, such as a trigger. It is not in a finished picture and throws no shadow.</summary>
    public bool IsUnseen
    {
        get;
        init;
    }

    /// <summary>Whether the editor puts a new one above everything that is there, such as a sun, and not on the ground.</summary>
    public bool StartsAbove
    {
        get;
        init;
    }

    /// <summary>The rotation, in degrees about X, Y and Z, that a new one gets in the editor.</summary>
    public Mathematics.Vector3 FirstRotation
    {
        get;
        init;
    }

    /// <summary>The values of an entity. What is missing or not allowed has its default.</summary>
    public object Read(PropertyMap properties)
    {
        ArgumentNullException.ThrowIfNull(properties);
        var described = DescribedValues.Of(Values);
        var result = described.CreateDefault();
        foreach (var value in described.Values)
        {
            if (properties[value.Name] is { } json)
            {
                using var parsed = JsonDocument.Parse(value.Kind == ValueKind.Color ? ColorIn(json) : json);
                described.Set(result, value.Name, parsed.RootElement);
            }
        }

        return result;
    }

    /// <summary>A colour as <c>"#rrggbb"</c>, also when it is written as three numbers from 0 to 1, as many programs do. Anything else comes back as it is.</summary>
    public static string ColorIn(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (!json.StartsWith('['))
        {
            return json;
        }

        using var parsed = JsonDocument.Parse(json);
        var parts = parsed.RootElement.EnumerateArray().Select(part => part.ValueKind == JsonValueKind.Number && part.TryGetDouble(out var number) ? number : double.NaN).ToList();
        return parts.Count == 3 && parts.All(double.IsFinite) ? $"\"{new MaterialColor(Whole(parts[0]), Whole(parts[1]), Whole(parts[2]))}\"" : json;

        static byte Whole(double part)
        {
            return (byte)Math.Round(Math.Clamp(part, 0, 1) * 255);
        }
    }
}
