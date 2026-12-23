//
// ThemeValues.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Fluint.Layer.UI;

/// <summary>All colours and sizes at one moment. It never changes: a change to the theme makes a new one.</summary>
public sealed class ThemeValues
{
    private readonly uint[] _colors;
    private readonly Vector2[] _sizes;

    /// <summary>The defaults.</summary>
    public ThemeValues()
    {
        _colors = [.. ThemeRole.All.Where(role => role.IsColor).Select(role => role.ReadColor(role.Default))];
        _sizes = [.. ThemeRole.All.Where(role => !role.IsColor).Select(role => role.ReadSize(role.Default))];
    }

    private ThemeValues(ThemeValues from, int version)
    {
        (_colors, _sizes, Version) = ([.. from._colors], [.. from._sizes], version);
    }

    /// <summary>
    ///     Higher after every change. Whoever keeps something made from the theme remembers this number with it, and makes
    ///     it again when the number is another one.
    /// </summary>
    public int Version
    {
        get;
    }

    /// <summary>Red, green and blue, one byte each: 0xRRGGBB.</summary>
    public uint this[ThemeColor color] => _colors[(int)color];

    /// <summary>In points. A size of one number has it in both places.</summary>
    public Vector2 this[ThemeSize size] => _sizes[(int)size];

    /// <summary>A value the way it is written in the theme file and in commands.</summary>
    public string this[ThemeRole role] => role.IsColor ? $"#{_colors[role.Index]:X6}" : role.Write(_sizes[role.Index]);

    /// <summary>The same with some values replaced.</summary>
    /// <exception cref="ThemeException">A value cannot be used.</exception>
    public ThemeValues With(IEnumerable<KeyValuePair<ThemeRole, string>> changes, int version)
    {
        var result = new ThemeValues(this, version);
        foreach (var (role, text) in changes)
        {
            if (role.IsColor)
            {
                result._colors[role.Index] = role.ReadColor(text);
            }
            else
            {
                result._sizes[role.Index] = role.ReadSize(text);
            }
        }

        return result;
    }
}
