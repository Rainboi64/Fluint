//
// MapShaders.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

namespace Fluint.Editor.Map.Rendering;

/// <summary>The shaders for lines, and for faces with an image. Other faces use the shaders for coloured triangles that come with every backend.</summary>
/// <remarks>
///     A graphics card draws lines exactly one pixel wide and with jagged edges. So every line is a thin rectangle here:
///     six corners that the first shader calculates from the two ends, and the second one fades its long sides.
/// </remarks>
internal static class MapShaders
{
    /// <summary>Per line two entries: (start, colour) and (end, width). The colour is packed into one number.</summary>
    public const string LineVertex =
        """
        UNIFORM_BLOCK(0, LineConstants) {
            mat4 view;
            mat4 projection;
            vec4 u_screen; // width and height in pixels, line width in pixels, near plane (0 in a flat view)
            vec4 u_style;  // opacity, how far to pull towards the viewer, distance at which lines are gone (0: never), how far to push away in metres
            vec4 u_short;  // short lines fade: from this distance, fully at this one (0: never), gone at this many pixels, whole at this many
        };

        STRUCTURED_BUFFER(0, u_lines);

        VARYING(0) out vec4 v_color;
        VARYING(1) out float v_side;
        VARYING(2) out float v_half;

        void main()
        {
            int line_index = VERTEX_ID / 6;
            int corner = VERTEX_ID % 6;
            float at_end = (corner == 2 || corner == 4 || corner == 5) ? 1.0 : 0.0;
            float side = (corner == 1 || corner == 2 || corner == 4) ? 1.0 : -1.0;

            vec4 a = STRUCTURED_LOAD(u_lines, line_index * 2);
            vec4 b = STRUCTURED_LOAD(u_lines, line_index * 2 + 1);
            vec4 from = view * vec4(a.xyz, 1.0);
            vec4 to = view * vec4(b.xyz, 1.0);
            float half_width = max(u_screen.z * b.w, 1.0) * 0.5 + 1.0;
            float fade = 1.0;

            v_side = side * half_width;
            v_half = half_width;
            v_color = vec4(0.0);

            if (u_screen.w > 0.0) {
                // A point behind the viewer has no place on the screen, so that part of the line is cut off.
                float limit = -u_screen.w;
                if (from.z > limit && to.z > limit) {
                    gl_Position = vec4(2.0, 2.0, 2.0, 1.0);
                    return;
                }
                if (from.z > limit) {
                    from = mix(from, to, (from.z - limit) / (from.z - to.z));
                } else if (to.z > limit) {
                    to = mix(to, from, (to.z - limit) / (to.z - from.z));
                }
                if (u_style.z > 0.0) {
                    fade = 1.0 - smoothstep(u_style.z * 0.25, u_style.z, length(mix(from.xyz, to.xyz, at_end)));
                }
                // A little closer to the viewer, on the same spot of the screen: a line on a face wins against it.
                from.xyz *= 1.0 - u_style.y + u_style.w / length(from.xyz);
                to.xyz *= 1.0 - u_style.y + u_style.w / length(to.xyz);
            } else {
                from.z -= u_style.w;
                to.z -= u_style.w;
            }

            vec4 clip_from = projection * from;
            vec4 clip_to = projection * to;
            vec2 pixel_from = clip_from.xy / clip_from.w * u_screen.xy * 0.5;
            vec2 pixel_to = clip_to.xy / clip_to.w * u_screen.xy * 0.5;
            vec2 along = pixel_to - pixel_from;
            float pixels = length(along);
            if (u_short.y > 0.0) {
                float distant = smoothstep(u_short.x, u_short.y, length(mix(from.xyz, to.xyz, at_end)));
                fade *= 1.0 - distant * (1.0 - smoothstep(u_short.z, u_short.w, pixels / u_screen.z));
            }
            along = pixels > 0.0001 ? along / pixels : vec2(1.0, 0.0);

            // Half a pixel longer at both ends, so that the corners of a box have no gaps.
            vec2 offset = vec2(-along.y, along.x) * side * half_width + along * (at_end * 2.0 - 1.0) * 0.5;
            vec4 clip = at_end > 0.5 ? clip_to : clip_from;
            clip.xy += offset / (u_screen.xy * 0.5) * clip.w;
            gl_Position = clip;

            float packed_color = a.w;
            float red = floor(packed_color / 65536.0);
            float green = floor((packed_color - red * 65536.0) / 256.0);
            float blue = packed_color - red * 65536.0 - green * 256.0;
            v_color = vec4(vec3(red, green, blue) / 255.0, u_style.x * fade);
        }
        """;

    public const string LinePixel =
        """
        VARYING(0) in vec4 v_color;
        VARYING(1) in float v_side;
        VARYING(2) in float v_half;

        layout(location = 0) out vec4 out_color;

        void main()
        {
            float edge = clamp(v_half - 0.5 - abs(v_side), 0.0, 1.0);
            out_color = vec4(v_color.rgb, v_color.a * edge);
        }
        """;

    /// <summary>
    ///     A face with an image. The place is calculated exactly as for faces without one, because the tint of the selection is
    ///     drawn over both and must land on the same depth. The light is that of <see cref="Palette.Shade" />.
    /// </summary>
    public const string SkinVertex =
        """
        layout(location = 0) in vec3 i_position;
        layout(location = 1) in vec2 i_uv;
        layout(location = 2) in vec3 i_normal;

        UNIFORM_BLOCK(0, SkinConstants) {
            mat4 model;
            mat4 view;
            mat4 projection;
            vec4 u_tint;
            vec4 u_light; // direction, and the light that is everywhere
            vec4 u_shade; // how much the direction counts, how much east does, the darkest
        };

        VARYING(0) out vec2 v_uv;
        VARYING(1) out vec3 v_color;

        void main()
        {
            float light = u_light.w + u_shade.x * dot(i_normal, u_light.xyz) + u_shade.y * i_normal.x;
            v_uv = i_uv;
            v_color = u_tint.rgb * clamp(light, u_shade.z, 1.0);
            gl_Position = projection * view * model * vec4(i_position, 1.0);
        }
        """;

    public const string SkinPixel =
        """
        TEXTURE_2D(0, u_image);

        VARYING(0) in vec2 v_uv;
        VARYING(1) in vec3 v_color;

        layout(location = 0) out vec4 out_color;

        void main()
        {
            out_color = vec4(texture(u_image, v_uv).rgb * v_color, 1.0);
        }
        """;
}
