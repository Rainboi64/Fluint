//
// SoftSun.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels.Looks;

namespace Fluint.Editor.Map.Rendering;

/// <summary>A way to find out how much of the sun reaches each place that a view shows.</summary>
internal interface ISunlit
{
    /// <summary>Adds the passes for it.</summary>
    /// <param name="frame">The view.</param>
    /// <param name="surfaces">What <c>surface()</c> has written.</param>
    /// <returns>A target with the part of the sun, from 0 to 1 or -1 on a face that is turned away from it, and the depth that it belongs to.</returns>
    ILookTarget Draw(IViewFrame frame, ILookTarget surfaces);
}

/// <summary>Shadows that are sharp where they begin and soft far away, because the sun is a disc and no point.</summary>
/// <remarks>
///     After Fernando, "Percentage-Closer Soft Shadows" (2005). First a few places of the picture of the shadows say how far away on average the thing is
///     that is in the way. From that and from the size of the sun follows how wide the soft edge is, and over so much of the picture is asked. Sixteen pixels
///     beside each other ask at other places, and share what they find where the edge is wide. Where it is narrow each stays by itself, so it is sharp.
/// </remarks>
internal sealed class SoftSun : ISunlit
{
    private const string Discs =
        """
        // The places of a disc, evenly spread (Vogel).
        vec2 on_disc(int number, int count, float turned)
        {
            float angle = float(number) * 2.39996323 + turned;
            return sqrt((float(number) + 0.5) / float(count)) * vec2(cos(angle), sin(angle));
        }

        // How much of the sun arrives, and how wide the soft edge there is in metres.
        vec2 soft_light(sampler2D map, vec4 form, vec3 at, vec2 slope, float turned)
        {
            float size = 2.0 * form.z / form.w;
            float spread = u_shades.w;
            float room = size * 1.2 + 0.002 + 0.01 * size * (abs(slope.x) + abs(slope.y));
            vec2 middle = ((at.xy - form.xy) / form.z * vec2(0.5, 0.5 * UP) + 0.5) * form.w;
            ivec2 last = ivec2(int(form.w) - 1);
            // Nothing in a level is farther away than its first block, and no edge is wider than half a metre.
            float widest = max(min(at.z * spread, 0.5), size * 1.5);
            vec2 found = vec2(0.0);
            for (int i = 0; i < 12; i++) {
                ivec2 cell = ivec2(floor(middle + on_disc(i, 12, turned) * widest / size));
                float hit = texelFetch(map, clamp(cell, ivec2(0), last), 0).x;
                float own = at.z + dot(slope, (vec2(cell) + 0.5 - middle) * vec2(1.0, UP)) * size;
                if (hit > 0.0 && hit < own - room) {
                    found += vec2(own - hit, 1.0);
                }
            }
            if (found.y < 0.5) {
                return vec2(1.0, 0.0);
            }
            float width = min(found.x / found.y * spread, widest);
            // As sharp as the picture is.
            float sharp = 1.0 - smoothstep(1.5, 3.0, width / size);
            float light = sharp > 0.0 ? passes(map, form, at, slope) * sharp : 0.0;
            if (sharp < 1.0) {
                float soft = 0.0;
                for (int i = 0; i < 16; i++) {
                    ivec2 cell = ivec2(floor(middle + on_disc(i, 16, turned) * width / size));
                    float hit = texelFetch(map, clamp(cell, ivec2(0), last), 0).x;
                    float own = at.z + dot(slope, (vec2(cell) + 0.5 - middle) * vec2(1.0, UP)) * size;
                    soft += hit > 0.0 && hit < own - room ? 0.0 : 1.0 / 16.0;
                }
                light += soft * (1.0 - sharp);
            }
            return vec2(light, width * (1.0 - sharp));
        }

        """;

    public ILookTarget Draw(IViewFrame frame, ILookTarget surfaces)
    {
        var each = frame.Target("sun of each pixel", Format.R16G16B16A16Float);
        var even = frame.Target("sun", Format.R16G16B16A16Float);
        frame.DrawScreen(new ScreenPass
        {
            Name = "where the sun shines", Into = [each], Inputs = [surfaces], WithLight = true, Functions = Discs,
            Shader = """
                     Surface here = surface_at(input0, ivec2(pixel));
                     out_color = vec4(1.0, here.depth >= nothing ? 0.0 : here.depth, 0.0, 1.0);
                     if (here.depth >= nothing || u_sun.w < 0.5) {
                         return;
                     }
                     float towards = dot(here.normal, to_sun);
                     if (towards <= 0.0) {
                         out_color.x = -1.0; // Nothing that somebody beside it could use.
                         return;
                     }
                     vec3 at = in_sun(here.point);
                     vec2 slope = sun_slope(here.normal);
                     ivec2 cell = ivec2(pixel) & 3;
                     float turned = (float((cell.x + cell.y * 2) & 3) * 0.25 + float(cell.y) * 0.0625 + frame_round * 0.61803399) * 6.2831853;
                     float inside = in_near(at);
                     vec2 near = inside > 0.0 ? soft_light(u_near_map, u_near_shadows, at, slope, turned) : vec2(1.0, 0.0);
                     vec2 far = inside < 1.0 ? soft_light(u_all_map, u_all_shadows, at, slope, turned) : vec2(1.0, 0.0);
                     vec2 light = mix(far, near, inside);
                     out_color.x = light.x;
                     out_color.z = light.y / metres(here.depth);
                     """
        });
        frame.DrawScreen(new ScreenPass
        {
            Name = "sun on a face", Into = [even], Inputs = [each],
            Shader = """
                     vec3 own = texelFetch(input0, ivec2(pixel), 0).xyz;
                     out_color = vec4(own, 1.0);
                     ivec2 last = textureSize(input0, 0) - 1;
                     // Beside a wide edge there may be pixels that have not noticed it.
                     float widest = 0.0;
                     vec3 near[16];
                     for (int i = 0; i < 16; i++) {
                         near[i] = texelFetch(input0, clamp(ivec2(pixel) + ivec2(i % 4 - 2, i / 4 - 2), ivec2(0), last), 0).xyz;
                         widest = max(widest, near[i].z);
                     }
                     if (own.y <= 0.0 || own.x < 0.0 || widest <= 2.0) {
                         return;
                     }
                     float left = near[9].y - own.y;
                     float right = near[11].y - own.y;
                     float below = near[6].y - own.y;
                     float above = near[14].y - own.y;
                     vec2 slope = vec2(abs(left) < abs(right) ? -left : right, abs(below) < abs(above) ? -below : above);
                     float room = metres(own.y) * 3.0 + own.y * 0.001;
                     vec2 all = vec2(0.0);
                     for (int i = 0; i < 16; i++) {
                         vec2 away = vec2(float(i % 4 - 2), float(i / 4 - 2));
                         float weight = near[i].y > 0.0 && near[i].x >= 0.0 ? max(1.0 - abs(near[i].y - own.y - dot(slope, away)) / room, 0.0) : 0.0;
                         all += vec2(near[i].x, 1.0) * weight;
                     }
                     if (all.y > 0.0) {
                         out_color.x = mix(own.x, all.x / all.y, smoothstep(2.0, 6.0, widest));
                     }
                     """
        });
        return even;
    }
}
