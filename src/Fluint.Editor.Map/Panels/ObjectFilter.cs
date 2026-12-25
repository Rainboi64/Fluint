//
// ObjectFilter.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Levels;

namespace Fluint.Editor.Map.Panels;

/// <summary>
///     What somebody typed to find objects, for example <c>brick, w&gt;2</c>. A word is a part of a name, an entity class or a material. <c>w</c>,
///     <c>h</c> and <c>d</c> are the width, height and depth in metres. An object has to have everything.
/// </summary>
internal sealed partial class ObjectFilter
{
    // Sizes that differ by less look the same to a person: 2 finds 1.9999998 too.
    private const float Near = 5e-4f;

    private readonly List<(int Axis, string Sign, float Number)> _sizes = [];
    private readonly List<string> _words = [];

    public ObjectFilter(string text)
    {
        Text = text;
        foreach (var part in SignPattern().Replace(text, "$1").Split([' ', ','], StringSplitOptions.RemoveEmptyEntries))
        {
            if (SizePattern().Match(part) is { Success: true } size && float.TryParse(size.Groups[3].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
            {
                _sizes.Add(("whd".IndexOf(char.ToLowerInvariant(size.Groups[1].Value[0])), size.Groups[2].Value, number));
            }
            else if (!HalfPattern().IsMatch(part))
            {
                _words.Add(part);
            }
        }
    }

    public string Text
    {
        get;
    }

    /// <summary>Whether it lets everything through.</summary>
    public bool IsEmpty => _words.Count == 0 && _sizes.Count == 0;

    public bool Matches(SceneObject item)
    {
        if (_sizes.Count > 0)
        {
            // A group has no size of its own here: what is in it is looked at one by one.
            if (!item.HasGeometry)
            {
                return false;
            }

            var size = item.Bounds.Size;
            foreach (var (axis, sign, number) in _sizes)
            {
                var value = size[axis];
                var isIt = sign switch
                {
                    ">" => value > number + Near,
                    "<" => value < number - Near,
                    ">=" => value >= number - Near,
                    "<=" => value <= number + Near,
                    _ => Math.Abs(value - number) <= Near
                };
                if (!isIt)
                {
                    return false;
                }
            }
        }

        foreach (var word in _words)
        {
            if (!Has(item.Name, word) && !Has(item.Class, word) && !(item.HasGeometry && item.Kind != LevelObjectKind.Entity && item.Materials.Any(material => Has(material, word))))
            {
                return false;
            }
        }

        return true;
    }

    private static bool Has(string? text, string word)
    {
        return text?.Contains(word, StringComparison.OrdinalIgnoreCase) == true;
    }

    [GeneratedRegex(@"\s*([<>]=?|=)\s*")]
    private static partial Regex SignPattern();

    [GeneratedRegex(@"^([whd])(>=|<=|>|<|=)(\d*\.?\d+)m?$", RegexOptions.IgnoreCase)]
    private static partial Regex SizePattern();

    // On the way to "w>2", when "w>" should not empty the list yet.
    [GeneratedRegex(@"^[whd](>=|<=|>|<|=)\.?$", RegexOptions.IgnoreCase)]
    private static partial Regex HalfPattern();
}
