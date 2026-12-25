//
// IMaterialImages.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Layer.Levels.Materials;

/// <summary>
///     The image that each material shows. Everything that draws or exports a level asks here and never reads a picture file
///     itself, so that an image can also come from somewhere else.
/// </summary>
/// <remarks>
///     Images follow their files: ask again each time instead of keeping an answer. The kept pixels have a limit in total, and
///     what nobody asked for in a while is given up and read again when needed. Any thread may call this.
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface IMaterialImages : IModule
{
    /// <summary>Another number whenever any image became ready, changed or was lost. There is no event.</summary>
    long Version
    {
        get;
    }

    /// <summary>The image as far as it is known now. Never waits: a file is read on another thread, and what was there before stays until that is done.</summary>
    /// <returns>Null when the material has no image, or no file.</returns>
    MaterialImage? Find(string material, MaterialImageKind kind = MaterialImageKind.Color);

    /// <summary>Like <see cref="Find" />, but waits until the image is read. For pictures and checks, not for a frame.</summary>
    MaterialImage? Load(string material, MaterialImageKind kind = MaterialImageKind.Color);

    /// <summary>The image in full size, for exports. Waits.</summary>
    /// <returns>Null when there is none, or it cannot be read; <see cref="Load" /> says why.</returns>
    MaterialImageFile? FileOf(string material, MaterialImageKind kind = MaterialImageKind.Color);

    /// <summary>A picture of the project that no material names, as for a script that looks into it. Like <see cref="Find" /> it never waits.</summary>
    /// <param name="path">Its file.</param>
    MaterialImage FindPicture(string path);

    /// <summary>Like <see cref="FindPicture" />, but waits until it is read.</summary>
    MaterialImage LoadPicture(string path);

    /// <summary>What is wrong with the images that a level uses, in sentences, without what <see cref="IMaterials.ProblemsIn" /> says already.</summary>
    /// <param name="document">The level.</param>
    /// <param name="waits">Whether to wait for images that are not read yet. Otherwise they count as good.</param>
    IReadOnlyList<string> ProblemsIn(LevelDocument document, bool waits = false);
}

/// <summary>What an image of a material is about.</summary>
public enum MaterialImageKind
{
    /// <summary>What it looks like: <see cref="MaterialSurface.Image" />.</summary>
    Color,

    /// <summary>Its bumps: <see cref="MaterialSurface.Normal" />.</summary>
    Normal
}

/// <summary>The image of a material at one moment. Two of them are equal when they look the same.</summary>
/// <param name="Name">What people know it by: the path of its file.</param>
/// <param name="Width">How many metres it covers on a wall.</param>
/// <param name="Height">How many metres it covers on a wall.</param>
/// <param name="Pixels">
///     Null as long as it is not read, and when it cannot be; show the colour of the material then. They have no transparency,
///     and can be fewer than in the file. The same object for all materials with the same file, and as long as it does not change.
/// </param>
/// <param name="Problem">Why there are no pixels or fewer than in the file, in a sentence, or null.</param>
public sealed record MaterialImage(string Name, float Width, float Height, ImagePixels? Pixels = null, string? Problem = null)
{
    /// <summary>The place in the image for what <see cref="TextureMapping.Project" /> says, in repeats: 0 to 1 is the image once.</summary>
    public (double U, double V) CoordinateAt((double U, double V) texture)
    {
        return (texture.U / Width, texture.V / Height);
    }
}

/// <param name="Name">The name of the image without folder and ending.</param>
/// <param name="Ending"><c>.png</c> or <c>.jpg</c>, which is what the content is.</param>
/// <param name="Content">A picture file without transparency that matters.</param>
public sealed record MaterialImageFile(string Name, string Ending, byte[] Content);
