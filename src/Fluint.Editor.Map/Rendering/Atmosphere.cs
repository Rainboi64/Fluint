//
// Atmosphere.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Rendering;

/// <summary>The air around the earth: what it scatters of the light of the sun, and what it swallows.</summary>
/// <remarks>
///     After Hillaire, "A Scalable and Production Ready Sky and Atmosphere Rendering Technique" (2020), with the numbers from there. Light that was scattered
///     once is added up along every ray. For all that is scattered more often there is a small picture, because it looks nearly the same in every direction.
///     All of it is only calculated when the sun or the air has changed.
/// </remarks>
internal static class Atmosphere
{
    /// <summary>The picture with all that shaders ask for: the sky itself, four blurred ones for faces that mirror it less and less sharply, and the light that a matt face gets.</summary>
    public const int Width = 256, Height = 288;

    /// <summary>The small picture for what is scattered often.</summary>
    public const int Often = 32;

    // Kilometres. As in Air below.
    private const double Ground = 6360, Top = 6460, Eye = 0.2;

    // Where white paper in the sun is as bright as without a sky. A camera is set to daylight, too.
    private const double Usual = Math.PI / 3;

    /// <summary>What is left of the light of the sun on the ground, in parts of what is left when it is high.</summary>
    /// <param name="height">The sine of its angle above the horizon.</param>
    /// <param name="haze">See <see cref="Fluint.Layer.Levels.Lights.SkyLight" />.</param>
    public static Vector3 SunThrough(float height, float haze)
    {
        // It goes down slowly, because it is a disc.
        var above = Math.Clamp((height + 0.013) / 0.026, 0, 1);
        return (Through(Math.Max(height, 0.0), haze) / Through(Math.Sin(Usual), haze)) * (float)above;
    }

    /// <summary>What light has to be before it comes into the air, so that it is 1 on the ground when the sun is high.</summary>
    public static Vector3 Before(float haze)
    {
        return Vector3.One / Through(Math.Sin(Usual), haze);
    }

    private static Vector3 Through(double height, double haze)
    {
        const int Steps = 64;
        var from = Ground + Eye;
        var way = -from * height + Math.Sqrt(from * from * (height * height - 1) + Top * Top);
        var (r, g, b) = (0.0, 0.0, 0.0);
        for (var i = 0; i < Steps; i++)
        {
            var t = way * (i + 0.5) / Steps;
            var h = Math.Sqrt(from * from + t * t + 2 * from * t * height) - Ground;
            var (small, large, ozone) = (Math.Exp(-h / 8), Math.Exp(-h / 1.2) * haze * 0.008396, Math.Max(1 - Math.Abs(h - 25) / 15, 0));
            r += small * 0.005802 + large + ozone * 0.00065;
            g += small * 0.013558 + large + ozone * 0.001881;
            b += small * 0.0331 + large + ozone * 0.000085;
        }

        var step = way / Steps;
        return new Vector3((float)Math.Exp(-r * step), (float)Math.Exp(-g * step), (float)Math.Exp(-b * step));
    }

    /// <summary>Where a direction is in each part of the picture. Left is the sun, right the other side; around the horizon there are more rows. Also for the shaders of looks.</summary>
    public const string Places =
        """
        vec2 sky_place(vec3 direction, vec3 sun)
        {
            float height = asin(clamp(direction.y, -1.0, 1.0)) / 1.57079633;
            vec2 a = direction.xz;
            vec2 b = sun.xz;
            float along = dot(a, b) / max(length(a) * length(b), 1e-6);
            return vec2(sqrt(clamp(0.5 - 0.5 * along, 0.0, 1.0)), 0.5 + 0.5 * sign(height) * sqrt(abs(height)));
        }

        vec3 sky_part(sampler2D map, vec2 place, vec4 part)
        {
            return texture(map, (part.xy + clamp(place * part.zw, vec2(0.5), part.zw - 0.5)) / vec2(256.0, 288.0)).rgb;
        }

        """;

    private const string Air =
        """
        UNIFORM_BLOCK(0, SkyConstants) {
            vec4 u_height; // the sine and the cosine of the sun above the horizon, haze
            vec4 u_before; // the light before it comes into the air
        };

        layout(location = 0) out vec4 out_color;

        const float ground = 6360.0;
        const float top = 6460.0;
        const float pi = 3.14159265;

        // What a kilometre scatters of small things and of haze, and what it takes away in all.
        void air_at(float h, out vec3 small, out float large, out vec3 lost)
        {
            small = vec3(0.005802, 0.013558, 0.0331) * exp(-h / 8.0);
            float haze = exp(-h / 1.2) * u_height.z;
            large = 0.003996 * haze;
            lost = small + 0.008396 * haze + vec3(0.00065, 0.001881, 0.000085) * max(1.0 - abs(h - 25.0) / 15.0, 0.0);
        }

        float to_sphere(float from, float up, float radius, float side)
        {
            float inside = from * from * (up * up - 1.0) + radius * radius;
            return inside < 0.0 ? -1.0 : -from * up + side * sqrt(inside);
        }

        // What arrives of the sun. Nothing when the earth is in the way.
        vec3 sun_at(float from, float up)
        {
            if (up < 0.0 && to_sphere(from, up, ground, -1.0) > 0.0) {
                return vec3(0.0);
            }
            float way = to_sphere(from, up, top, 1.0);
            vec3 all = vec3(0.0);
            for (int i = 0; i < 20; i++) {
                float t = way * (float(i) + 0.5) / 20.0;
                vec3 small;
                float large;
                vec3 lost;
                air_at(sqrt(from * from + t * t + 2.0 * from * t * up) - ground, small, large, lost);
                all += lost;
            }
            return exp(-all * way / 20.0);
        }

        // Evenly spread over a sphere.
        vec3 on_sphere(int number, int count)
        {
            float y = 1.0 - 2.0 * (float(number) + 0.5) / float(count);
            float angle = float(number) * 2.39996323;
            return vec3(cos(angle) * sqrt(1.0 - y * y), y, sin(angle) * sqrt(1.0 - y * y));
        }

        """;

    /// <summary>How much of the light of the sun comes from all around after it was scattered at least twice, by the height of the sun and that of the place.</summary>
    public const string OftenPixel = Air +
        """
        void main()
        {
            vec2 place = (gl_FragCoord.xy - 0.5) / 31.0;
            float sun_up = place.x * 2.0 - 1.0;
            vec3 sun = vec3(sqrt(max(1.0 - sun_up * sun_up, 0.0)), sun_up, 0.0);
            float from = ground + 0.01 + place.y * place.y * (top - ground - 0.02);
            vec3 twice = vec3(0.0);
            vec3 again = vec3(0.0);
            for (int i = 0; i < 48; i++) {
                vec3 way = on_sphere(i, 48);
                float to_ground = to_sphere(from, way.y, ground, -1.0);
                bool is_down = way.y < 0.0 && to_ground > 0.0;
                float far = is_down ? to_ground : to_sphere(from, way.y, top, 1.0);
                vec3 left = vec3(1.0);
                float one = far / 16.0;
                for (int j = 0; j < 16; j++) {
                    float t = (float(j) + 0.4) * one;
                    vec3 at = vec3(way.x * t, from + way.y * t, way.z * t);
                    float height = length(at);
                    vec3 small;
                    float large;
                    vec3 lost;
                    air_at(height - ground, small, large, lost);
                    vec3 step_left = exp(-lost * one);
                    vec3 share = (1.0 - step_left) / max(lost, vec3(1e-7));
                    twice += left * share * (small + large) * sun_at(height, dot(at / height, sun)) / (4.0 * pi);
                    again += left * share * (small + large);
                    left *= step_left;
                }
                if (is_down) {
                    vec3 at = vec3(way.x * far, from + way.y * far, way.z * far);
                    float up = dot(normalize(at), sun);
                    twice += left * sun_at(ground + 0.001, up) * max(up, 0.0) * 0.3 / pi;
                }
            }
            out_color = vec4(twice / 48.0 / (1.0 - again / 48.0), 1.0);
        }
        """;

    /// <summary>The sky as somebody on the ground sees it, in numbers as everywhere in Fluint: white paper in the sun is 1.</summary>
    public const string SkyPixel = Air +
        """
        TEXTURE_2D(5, u_often);

        void main()
        {
            vec2 place = gl_FragCoord.xy / vec2(256.0, 128.0);
            float height = (place.y - 0.5) * 2.0;
            height = sign(height) * height * height * 1.57079633;
            float along = 1.0 - 2.0 * place.x * place.x;
            vec3 way = vec3(cos(height) * along, sin(height), cos(height) * sqrt(max(1.0 - along * along, 0.0)));
            vec3 sun = vec3(u_height.y, u_height.x, 0.0);
            float from = ground + 0.2;
            float to_ground = to_sphere(from, way.y, ground, -1.0);
            bool is_down = way.y < 0.0 && to_ground > 0.0;
            float far = is_down ? to_ground : to_sphere(from, way.y, top, 1.0);
            float towards = dot(way, sun);
            float of_small = 3.0 / (16.0 * pi) * (1.0 + towards * towards);
            const float g = 0.8;
            float of_large = 3.0 / (8.0 * pi) * (1.0 - g * g) * (1.0 + towards * towards) / ((2.0 + g * g) * pow(1.0 + g * g - 2.0 * g * towards, 1.5));
            vec3 left = vec3(1.0);
            vec3 light = vec3(0.0);
            float before = 0.0;
            for (int i = 0; i < 40; i++) {
                float part = (float(i) + 1.0) / 40.0;
                float t = far * part * part;
                float one = t - before;
                float middle = before + one * 0.4;
                before = t;
                vec3 at = vec3(way.x * middle, from + way.y * middle, way.z * middle);
                float high = length(at);
                float up = dot(at / high, sun);
                vec3 small;
                float large;
                vec3 lost;
                air_at(high - ground, small, large, lost);
                vec3 often = texture(u_often, (vec2(up * 0.5 + 0.5, sqrt(clamp((high - ground) / (top - ground), 0.0, 1.0))) * 31.0 + 0.5) / 32.0).rgb;
                vec3 added = sun_at(high, up) * (small * of_small + large * of_large) + often * (small + large);
                vec3 step_left = exp(-lost * one);
                light += left * added * (1.0 - step_left) / max(lost, vec3(1e-7));
                left *= step_left;
            }
            if (is_down) {
                // The land far away is grey. Fluint gives it no colour. After the sun has set it still has the light of the sky.
                vec3 from_sky = texture(u_often, (vec2(sun.y * 0.5 + 0.5, 0.05) * 31.0 + 0.5) / 32.0).rgb * 0.6;
                light += left * (sun_at(ground + 0.001, sun.y) * max(sun.y, 0.0) / pi + from_sky) * 0.3;
            }
            out_color = vec4(light * pi * u_before.rgb, 1.0);
        }
        """;

    /// <summary>All parts of the picture that shaders ask, from the sky alone.</summary>
    public const string AllPixel = Air +
        """
        TEXTURE_2D(5, u_only);

        vec3 only(vec3 way)
        {
            float height = asin(clamp(way.y, -1.0, 1.0)) / 1.57079633;
            float along = way.x / max(length(way.xz), 1e-6);
            vec2 place = vec2(sqrt(clamp(0.5 - 0.5 * along, 0.0, 1.0)), 0.5 + 0.5 * sign(height) * sqrt(abs(height)));
            return texture(u_only, clamp(place * vec2(256.0, 128.0), vec2(0.5), vec2(255.5, 127.5)) / vec2(256.0, 128.0)).rgb;
        }

        void main()
        {
            vec2 at = gl_FragCoord.xy;
            if (at.y < 128.0) {
                out_color = vec4(texelFetch(u_only, ivec2(at), 0).rgb, 1.0);
                return;
            }
            bool is_matt = at.y >= 256.0;
            vec2 size = is_matt ? vec2(64.0, 32.0) : vec2(128.0, 64.0);
            vec2 cell = is_matt ? vec2(0.0) : floor((at - vec2(0.0, 128.0)) / size);
            vec2 place = min((at - vec2(0.0, is_matt ? 256.0 : 128.0) - cell * size) / size, vec2(1.0));
            float rough = (1.0 + cell.x + cell.y * 2.0) * 0.25;
            float height = (place.y - 0.5) * 2.0;
            height = sign(height) * height * height * 1.57079633;
            float along = 1.0 - 2.0 * place.x * place.x;
            vec3 way = vec3(cos(height) * along, sin(height), cos(height) * sqrt(max(1.0 - along * along, 0.0)));
            vec3 right = normalize(cross(abs(way.y) < 0.9 ? vec3(0.0, 1.0, 0.0) : vec3(1.0, 0.0, 0.0), way));
            vec3 up = cross(way, right);
            vec4 all = vec4(0.0);
            for (int i = 0; i < 256; i++) {
                float part = (float(i) + 0.5) / 256.0;
                float angle = float(i) * 2.39996323;
                vec3 to;
                float weight = 1.0;
                if (is_matt) {
                    to = way * sqrt(1.0 - part) + (right * cos(angle) + up * sin(angle)) * sqrt(part);
                } else {
                    float a = rough * rough;
                    float c = sqrt((1.0 - part) / (1.0 + (a * a - 1.0) * part));
                    vec3 middle = way * c + (right * cos(angle) + up * sin(angle)) * sqrt(max(1.0 - c * c, 0.0));
                    to = reflect(-way, middle);
                    weight = max(dot(to, way), 0.0);
                }
                all += vec4(only(to), 1.0) * weight;
            }
            out_color = vec4(all.rgb / max(all.a, 0.001), 1.0);
        }
        """;
}
