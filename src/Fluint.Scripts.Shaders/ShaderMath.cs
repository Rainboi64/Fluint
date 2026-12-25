//
// ShaderMath.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Globalization;
using Fluint.Layer.Levels;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Shaders;

/// <summary>What the operations of the language do on a graphics card, where one instruction is not enough. <see cref="ScriptOperations" /> says what they mean.</summary>
/// <remarks>.NET calculates with twice as many digits. Otherwise both give the same, and a test compares them.</remarks>
internal static class ShaderMath
{
    /// <summary>In front of every surface.</summary>
    public const string Tools =
        """
        float script_within(float value, float least, float most)
        {
            return value > least ? (value < most ? value : most) : (least < most ? least : most);
        }

        int script_within(int value, int least, int most)
        {
            return value > least ? (value < most ? value : most) : (least < most ? least : most);
        }

        float script_divide(float a, float b)
        {
            return b == 0.0 ? 0.0 : a / b;
        }

        float script_remainder(float a, float b)
        {
            return b == 0.0 ? 0.0 : a - b * floor(a / b);
        }

        // A graphics card only knows powers of what is more than 0.
        float script_power(float a, float b)
        {
            if (b == 0.0) {
                return 1.0;
            }
            if (a == 0.0) {
                return b > 0.0 ? 0.0 : 1e38;
            }
            if (a > 0.0) {
                return pow(a, b);
            }
            return floor(b) == b ? pow(-a, b) * (floor(b * 0.5) * 2.0 == b ? 1.0 : -1.0) : 0.0;
        }

        float script_round(float a)
        {
            return sign(a) * floor(abs(a) + 0.5);
        }

        int script_whole(float a)
        {
            return int(clamp(script_round(a), -2147483520.0, 2147483520.0));
        }

        // Few digits are left of many degrees, so whole turns go first.
        float script_radians(float degrees)
        {
            return radians(degrees - 360.0 * floor(degrees / 360.0));
        }

        float script_corner(uint x, uint y, uint z)
        {
            uint h = (x * 0x8DA6B343u) ^ (y * 0xD8163841u) ^ (z * 0xCB1AB31Fu);
            h = (h ^ (h >> 15u)) * 0x2C1B3C6Du;
            h = (h ^ (h >> 12u)) * 0x297A2D39u;
            h ^= h >> 15u;
            return float(h) * (1.0 / 4294967296.0);
        }

        float script_noise(vec3 at, float size)
        {
            vec3 place = at / size;
            vec3 low = floor(place);
            vec3 t = place - low;
            t = t * t * (3.0 - 2.0 * t);
            uvec3 c = uvec3(ivec3(low));
            vec4 back = vec4(script_corner(c.x, c.y, c.z), script_corner(c.x + 1u, c.y, c.z), script_corner(c.x, c.y + 1u, c.z), script_corner(c.x + 1u, c.y + 1u, c.z));
            vec4 front = vec4(script_corner(c.x, c.y, c.z + 1u), script_corner(c.x + 1u, c.y, c.z + 1u), script_corner(c.x, c.y + 1u, c.z + 1u), script_corner(c.x + 1u, c.y + 1u, c.z + 1u));
            vec4 between = mix(back, front, t.z);
            vec2 row = mix(between.xy, between.zw, t.y);
            return mix(row.x, row.y, t.x);
        }

        // Pictures are made for screens, and grow downwards.
        vec3 script_picture(sampler2D picture, vec3 on, float width, float height)
        {
            vec3 shown = texture(picture, vec2(on.x / width, -on.y / height)).rgb;
            return mix(shown / 12.92, pow((shown + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), shown));
        }


        """;

    /// <summary>The name of a type, or null when a graphics card has none for it.</summary>
    public static string? NameOf(ScriptType type)
    {
        return type == ScriptTypes.Truth ? "bool" : type == ScriptTypes.Number ? "float" : type == ScriptTypes.Whole ? "int" : type == ScriptTypes.Color || type == ScriptTypes.Place ? "vec3" : null;
    }

    public static string Literal(object value)
    {
        return value switch
        {
            bool truth => truth ? "true" : "false",
            int whole => whole == int.MinValue ? "(-2147483647 - 1)" : whole.ToString(CultureInfo.InvariantCulture),
            double number => Number(number),
            ScriptColor color => $"vec3({Number(color.Red)}, {Number(color.Green)}, {Number(color.Blue)})",
            Pose place => $"vec3({Number(place.Position.X)}, {Number(place.Position.Y)}, {Number(place.Position.Z)})",
            _ => throw new ArgumentException($"There is no text for {value}.", nameof(value))
        };
    }

    public static string Number(double value)
    {
        var text = ((float)Math.Clamp(double.IsNaN(value) ? 0 : value, -3e38, 3e38)).ToString("R", CultureInfo.InvariantCulture);
        return text.AsSpan().ContainsAny('.', 'E') ? text : text + ".0";
    }
}
