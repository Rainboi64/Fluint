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
[MaterialPart(Name, "What it looks like.")]
public readonly record struct MaterialSurface(
    [Value("A picture in the project, such as \"textures/wood.png\".", Files = [".png", ".jpg", ".jpeg"])] string? Image = null,
    [Value("The colour. With a picture it tints it, and white or nothing leaves the picture as it is.")] MaterialColor? Color = null,
    [Value("How wide the picture is on a wall.", Min = 0.001, Max = 1000, Step = 0.01, Unit = "m")] float Width = 1,
    [Value("How high the picture is on a wall.", Min = 0.001, Max = 1000, Step = 0.01, Unit = "m")] float Height = 1)
{
    /// <summary>The name of the part in a file.</summary>
    public const string Name = "surface";
}
