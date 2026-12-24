//
// MaterialPartAttribute.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Fluint.Layer.Ecs;

namespace Fluint.Layer.Levels.Materials;

/// <summary>
///     Makes a struct a part of materials: values that a module adds to them, such as how something burns. A part is a component
///     like those of a level, with <see cref="Values.ValueAttribute" /> on each value, so that Fluint can check, show and change
///     it without knowing the module.
/// </summary>
/// <remarks>
///     In a file the part is a group under its name: <c>"fire": { "burns": 0.7, "seconds": 3 }</c>. The name is what the file and
///     the module have in common, so it has to stay when the struct is renamed. When the module is not there, the group stays in
///     the file as it is.
/// </remarks>
/// <example>
///     <code>
///     [MaterialPart("fire", "How it behaves in a fire.")]
///     public record struct Burnable(
///         [Value("How well it burns.", Min = 0, Max = 1)] float Burns = 0,
///         [Value("How long it burns.", Min = 1, Unit = "s")] int Seconds = 3);
///
///     if (materials.Find("wood")?.TryGet(out Burnable fire) == true) { ... }
///     </code>
/// </example>
/// <param name="part">Small letters, digits and <c>_</c>, unique among all modules.</param>
/// <param name="description">What it is for, in a sentence.</param>
[AttributeUsage(AttributeTargets.Struct, Inherited = false)]
public sealed class MaterialPartAttribute(string part, string description) : ComponentAttribute(Prefix + part)
{
    /// <summary>What the names of these components start with, so that they do not mix with those of levels.</summary>
    public const string Prefix = "material.";

    public string Part
    {
        get;
    } = part;

    public string Description
    {
        get;
    } = description;

    /// <summary>What it is called on the screen. Without it, the name.</summary>
    public string? Title
    {
        get;
        set;
    }
}
