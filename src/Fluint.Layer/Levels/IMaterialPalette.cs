//
// IMaterialPalette.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Globalization;

namespace Fluint.Layer.Levels;

/// <summary>
///     Says which colour a material has: in pictures, on screen and in exported files.
///     Stateless.
/// </summary>
/// <remarks>
///     The colour somebody chose with <c>set_material_color</c> comes first; it is part of the level. Then that of a prefab in
///     the level, then that in the file of the material, see <see cref="Materials.IMaterials" />. Without any it is
///     guessed from the name alone. The guess must not depend on what else is in the level, or wood would change its colour
///     whenever a material is added.
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface IMaterialPalette : IModule
{
    /// <summary>The colour of a material in a level.</summary>
    MaterialColor ColorOf(LevelDocument document, string material);

    /// <summary>
    ///     What the image of a material is multiplied with: the colour that somebody chose for it, in the same order as for
    ///     <see cref="ColorOf" />, or white. A guess from the name would only spoil an image that shows the material already.
    /// </summary>
    MaterialColor TintOf(LevelDocument document, string material);

    /// <summary>What the name suggests: green for grass, brown for wood, and always the same for the same name.</summary>
    MaterialColor Guess(string material);
}

/// <summary>A colour as people write it for the web: red, green and blue from 0 to 255 (<i>sRGB</i>).</summary>
public readonly record struct MaterialColor(byte R, byte G, byte B)
{
    /// <summary>Reads <c>#7fa650</c>.</summary>
    public static bool TryParse(string? text, out MaterialColor color)
    {
        color = default;
        if (text is not { Length: 7 } || text[0] != '#'
                                      || !uint.TryParse(text.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value))
        {
            return false;
        }

        color = new MaterialColor((byte)(value >> 16), (byte)(value >> 8), (byte)value);
        return true;
    }

    /// <summary>
    ///     The amounts of light, 0 to 1. The numbers people write are spaced the way eyes see brightness; formats that
    ///     calculate with light, such as glTF, want these instead.
    /// </summary>
    public (double R, double G, double B) ToLinear()
    {
        return (Channel(R), Channel(G), Channel(B));

        static double Channel(byte value)
        {
            var v = value / 255.0;
            return Math.Round(v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4), 4);
        }
    }

    public override string ToString()
    {
        return string.Create(CultureInfo.InvariantCulture, $"#{R:x2}{G:x2}{B:x2}");
    }
}
