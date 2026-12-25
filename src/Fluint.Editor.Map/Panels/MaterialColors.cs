//
// MaterialColors.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;

namespace Fluint.Editor.Map.Panels;

/// <summary>The colours of materials for the small squares in lists, each asked for once as long as nothing about materials changed.</summary>
internal sealed class MaterialColors(IMaterialPalette? palette)
{
    private readonly Dictionary<string, uint> _colors = new(StringComparer.Ordinal);
    private (LevelDocument? Document, int Version, long Images) _for;

    /// <summary>0xRRGGBB, or null when no module knows colours. A material with an image has the colour that the image has from far away.</summary>
    public uint? Of(MapController map, string material)
    {
        if (palette == null)
        {
            return null;
        }

        var now = (map.Document, map.Scene.MaterialVersion, map.Images?.Version ?? 0);
        if (_for != now)
        {
            _for = now;
            _colors.Clear();
        }

        if (!_colors.TryGetValue(material, out var color))
        {
            var pixels = map.Images?.Find(material)?.Pixels;
            var (r, g, b) = pixels == null ? palette.ColorOf(map.Document, material) : palette.TintOf(map.Document, material);
            var (x, y, z) = pixels == null ? (1, 1, 1) : AverageOf(pixels);
            _colors[material] = color = ((uint)(r * x) << 16) | ((uint)(g * y) << 8) | (uint)(b * z);
        }

        return color;
    }

    // From 0 to 1. A few hundred of its pixels say as much as all of them.
    private static (float R, float G, float B) AverageOf(ImagePixels image)
    {
        var (r, g, b, count) = (0L, 0L, 0L, 0);
        // An odd step, so that it does not always hit the same column.
        var step = Math.Max(image.Data.Length / 4 / 700, 1) | 1;
        for (var i = 0; i + 3 < image.Data.Length; i += step * 4)
        {
            (r, g, b, count) = (r + image.Data[i], g + image.Data[i + 1], b + image.Data[i + 2], count + 1);
        }

        return count == 0 ? (1, 1, 1) : (r / 255f / count, g / 255f / count, b / 255f / count);
    }
}
