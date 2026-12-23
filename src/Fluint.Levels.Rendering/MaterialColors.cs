//
// MaterialColors.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.Linq;

namespace Fluint.Levels.Rendering;

/// <summary>
///     Gives the materials of a level colours that can be told apart. A material keeps its colour from picture to
///     picture, unless one with the same first choice is added before it.
/// </summary>
internal sealed class MaterialColors
{
    private static readonly Color[] Palette =
    [
        new(0.91f, 0.82f, 0.62f), new(0.67f, 0.80f, 0.93f), new(0.93f, 0.66f, 0.58f), new(0.70f, 0.87f, 0.68f),
        new(0.80f, 0.71f, 0.91f), new(0.98f, 0.87f, 0.45f), new(0.60f, 0.86f, 0.84f), new(0.95f, 0.73f, 0.84f),
        new(0.76f, 0.70f, 0.62f), new(0.80f, 0.90f, 0.52f), new(0.62f, 0.68f, 0.86f), new(0.96f, 0.74f, 0.45f)
    ];

    private readonly Dictionary<string, Color> _colors = new() { [""] = Color.Gray(0.86f) };

    public MaterialColors(IEnumerable<string> materials)
    {
        var taken = new HashSet<int>();
        foreach (var name in materials.Where(name => name.Length > 0).Distinct().Order(System.StringComparer.Ordinal))
        {
            var hash = 2166136261u; // FNV-1a; string.GetHashCode is different in every run.
            foreach (var letter in name)
            {
                hash = (hash ^ letter) * 16777619;
            }

            var choice = (int)((hash ^ (hash >> 15)) % Palette.Length);
            while (taken.Count < Palette.Length && !taken.Add(choice))
            {
                choice = (choice + 1) % Palette.Length;
            }

            _colors[name] = Palette[choice];
        }
    }

    public Color this[string material] => _colors[material];
}
