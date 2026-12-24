//
// MaterialSurface.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using Fluint.Layer.Values;

namespace Fluint.Layer.Levels.Materials;

/// <summary>What Fluint itself knows about a material: how it looks.</summary>
/// <param name="Image">A picture in the project, or null. See <see cref="IMaterialImages" />.</param>
/// <param name="Color">Null when it is left to the name, as for a material without a file. With an image it is the tint of it, and null leaves the image as it is.</param>
/// <param name="Width">How much of a wall the picture covers.</param>
/// <param name="Height">How much of a wall the picture covers.</param>
/// <param name="Normal">A picture of small bumps and dents, or null. Red is right, green is up and blue is out of the wall, as in glTF. It covers as much as the other one.</param>
/// <param name="Roughness">0 is a mirror, 1 is plaster.</param>
/// <param name="Metalness">0 is anything else, 1 is metal: it only mirrors, in its own colour.</param>
/// <param name="Glow">How much of its own colour it sends out by itself. 1 is as bright as a white wall in the usual sun.</param>
/// <param name="Transparency">0 is a wall, 1 is a pane of which only the reflections are left.</param>
/// <param name="Script">A script that calculates all of this for every point, or null: see <see cref="IMaterialScripts" />. The other values then only count until it works.</param>
[MaterialPart(Name, "What it looks like.")]
public readonly record struct MaterialSurface(
    [Value("A picture in the project, such as \"textures/wood.png\".", Files = [".png", ".jpg", ".jpeg"])] string? Image = null,
    [Value("The colour. With a picture it tints it, and white or nothing leaves the picture as it is.")] MaterialColor? Color = null,
    [Value("How wide the picture is on a wall.", Min = 0.001, Max = 1000, Step = 0.01, Unit = "m")] float Width = 1,
    [Value("How high the picture is on a wall.", Min = 0.001, Max = 1000, Step = 0.01, Unit = "m")] float Height = 1,
    [Value("A picture of its bumps, a so-called normal map, such as \"textures/wood-bumps.png\".", Title = "Bumps", Files = [".png", ".jpg", ".jpeg"])] string? Normal = null,
    [Value("How rough it is: 0 is a mirror, 1 is plaster.", Min = 0, Max = 1, Step = 0.01)] float Roughness = 1,
    [Value("Whether it is metal, which only mirrors, in its own colour: 1 is steel or brass, 0 is everything else.", Min = 0, Max = 1, Step = 0.01)] float Metalness = 0,
    [Value("How much it glows in its colour: 1 is as bright as a white wall in the sun. It does not light other things.", Min = 0, Max = 100, Step = 0.05)] float Glow = 0,
    [Value("How see-through it is: 0 is a wall, 1 is clear glass.", Min = 0, Max = 1, Step = 0.01)] float Transparency = 0,
    [Value("A script that calculates what it looks like, such as \"materials/rusty steel.script\". It takes the place of the other values. Its settings are the part settings.", Files = [".script"])] string? Script = null)
{
    /// <summary>The name of the part in a file.</summary>
    public const string Name = "surface";
}
