//
// ScriptColor.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Fluint.Layer.Levels;

namespace Fluint.Layer.Scripts;

/// <summary>A colour as amounts of light, so that mixing two of them does what light does. 1 is as bright as a screen can be.</summary>
public readonly record struct ScriptColor(float Red, float Green, float Blue)
{
    public static ScriptColor From(MaterialColor color)
    {
        return new ScriptColor(ToLight(color.R), ToLight(color.G), ToLight(color.B));

        static float ToLight(byte value)
        {
            var part = value / 255.0;
            return (float)(part <= 0.04045 ? part / 12.92 : Math.Pow((part + 0.055) / 1.055, 2.4));
        }
    }

    /// <summary>The nearest one that can be written as <c>#rrggbb</c>.</summary>
    public MaterialColor ToMaterialColor()
    {
        return new MaterialColor(ToByte(Red), ToByte(Green), ToByte(Blue));

        static byte ToByte(double light)
        {
            var part = light <= 0.0031308 ? light * 12.92 : 1.055 * Math.Pow(light, 1 / 2.4) - 0.055;
            return (byte)Math.Round(double.IsNaN(part) ? 0 : Math.Clamp(part, 0, 1) * 255);
        }
    }

    public override string ToString()
    {
        return ToMaterialColor().ToString();
    }
}
