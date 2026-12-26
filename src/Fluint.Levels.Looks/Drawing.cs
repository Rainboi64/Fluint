//
// Drawing.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels.Looks;

namespace Fluint.Levels.Looks;

/// <summary>What the looks that consist of lines have in common.</summary>
/// <remarks>
///     First the faces are drawn as numbers: how far away, where they look to, which block it is. Then every edge of the level is drawn as a
///     line that looks into those numbers on both of its sides. So it knows whether something is in front of it, and whether it is an outline
///     with something far behind it or only a corner. That has smooth sides on every screen and any width, which looking for jumps in the
///     numbers pixel by pixel does not. Only where one block sticks into another there is no edge to draw. Those lines are calculated from the
///     two faces that meet there.
/// </remarks>
internal static class Drawing
{
    /// <summary>For the pixel shader of a line.</summary>
    /// <param name="frame">Among very many things nobody sees how exactly a single line is drawn, so there it asks for less.</param>
    public static string OfLines(IViewFrame frame)
    {
        return $"const bool is_crowded = {(frame.IsCrowded ? "true" : "false")};\n" + Lines;
    }

    private const string Lines =
        """
        // What can be seen of an edge: how much of it, and how far behind it the next thing is, from 0 for a corner between two faces that both can be
        // seen to 1 for a line with nothing near behind it. Both change slowly from pixel to pixel, so nothing flickers or breaks into dashes.
        struct Sight {
            float visible;
            float outline;
            float narrow; // 1 where it belongs to something so narrow that both of its sides are outlines, or to the small end of that
        };

        // The edges of leaves, and of copies that are far away. There how far away things are says enough, without the direction of their faces.
        bool is_tiny()
        {
            return whole > 0.0 && v_span.y - v_span.x < 24.0 * frame_scale;
        }

        // Two pixels beside each other, in the row or column of this pixel that goes across the line, so far from the line. What is between them changes
        // evenly. Faces are not exact, and a line on a face is not behind it.
        vec2 sight_at(sampler2D seen, float away)
        {
            bool is_flat = abs(across.y) > abs(across.x);
            float at = (is_flat ? on_line.y - across.x / across.y * (pixel.x - on_line.x) : on_line.x - across.y / across.x * (pixel.y - on_line.y)) + away * (is_flat ? sign(across.y) : sign(across.x)) - 0.5;
            // Of a line that is only a dot there is nothing to see of what changes evenly along it, and a forest has very many of them.
            bool is_dot = is_crowded || v_span.y - v_span.x < 6.0 * frame_scale;
            float first = is_dot ? floor(at + 0.5) : floor(at);
            float one = metres(depth);
            if (is_crowded && is_tiny()) {
                float there = texelFetch(seen, clamp(is_flat ? ivec2(int(pixel.x), int(first)) : ivec2(int(first), int(pixel.y)), ivec2(0), textureSize(seen, 0) - 1), 0).x;
                return vec2(there > 0.0 ? smoothstep(-2.0, -1.0, (there - depth) / one) : 1.0, 0.5);
            }
            float slack = one * 0.3 + 0.0005 + abs(depth) * 0.00002;
            vec2 result = vec2(0.0);
            for (int i = 0; i < (is_dot ? 1 : 2); i++) {
                int there = int(first) + i;
                Surface surface = surface_at(seen, is_flat ? ivec2(int(pixel.x), there) : ivec2(there, int(pixel.y)));
                float gap = dot(surface.normal, point - surface.point);
                result += (is_dot ? 1.0 : i == 1 ? at - first : 1.0 - at + first) * vec2(smoothstep(-2.0 * slack, -slack, gap), smoothstep(1.5, 14.0, gap / one / frame_scale));
            }
            return result;
        }

        // How far the next thing is behind the line at some other place, as in Sight.outline.
        float room_at(sampler2D seen, vec2 at)
        {
            Surface surface = surface_at(seen, ivec2(floor(at)));
            return smoothstep(1.5, 14.0, dot(surface.normal, point - surface.point) / metres(depth) / frame_scale);
        }

        // An edge right behind an outline is hidden at its own place, although one of its sides may look past the outline.
        Sight sight(sampler2D seen)
        {
            if (is_speck) {
                return Sight(1.0, 0.5, 0.0); // A leaf far away. Its sides would tell nothing that somebody sees.
            }
            float visible = sight_at(seen, 0.0).x;
            if (visible <= 0.0) {
                return Sight(0.0, 0.0, 0.0);
            }
            if (is_crowded && is_tiny()) {
                return Sight(visible, 0.5, 0.0);
            }
            vec2 left = sight_at(seen, 1.3);
            vec2 right = sight_at(seen, -1.3);
            float result = max(left.y, right.y);
            float narrow = 0.0;
            if (result > 0.0 && !is_crowded) {
                if (v_span.y - v_span.x > 10.0 * frame_scale) {
                    // Where a bar meets a rail there is something beside the rail for a few pixels. So it is asked before that and after it.
                    vec2 along = vec2(across.y, -across.x);
                    float here = dot(on_line - v_line.xy, along);
                    for (int i = 0; i < 2; i++) {
                        vec2 at = v_line.xy + along * clamp(here + (i == 0 ? -6.0 : 6.0) * frame_scale, v_span.x + 2.0, v_span.y - 2.0);
                        narrow = max(narrow, min(max(left.y, room_at(seen, at + across * 3.5 * frame_scale)), max(right.y, room_at(seen, at - across * 3.5 * frame_scale))));
                    }
                } else {
                    // Short: the end of a bar, or a part of a circle. Beside the end of a bar nothing is on either side, also a little inside of it.
                    vec2 along = vec2(across.y, -across.x);
                    vec2 inside = across * (left.y < right.y ? 2.5 : -2.5) * frame_scale;
                    narrow = min(room_at(seen, v_line.xy + along * (v_span.x - 2.5 * frame_scale) + inside), room_at(seen, v_line.xy + along * (v_span.y + 2.5 * frame_scale) + inside));
                }
            }
            return Sight(visible * max(left.x, right.x), result, narrow);
        }

        """;

    public const string Nearness =
        """
        // Far away things are less important: 1 for the nearest of the level, 0 for the farthest.
        float nearness(float depth)
        {
            return 1.0 - clamp((depth - frame_near) / max(frame_far - frame_near, 0.001), 0.0, 1.0);
        }

        """;

    /// <summary>For the pixel shader of a <see cref="ScreenPass" /> that finds the lines that no edge is at.</summary>
    public const string OfScreen =
        """
        // How deep the face of a surface would be at some other pixel. In a 3D view one divided by that, which is even over a face.
        float even_depth(Surface face, vec2 at)
        {
            vec3 start = world(at, 0.0);
            vec3 along = world(at, 1.0) - start;
            float slope = dot(along, face.normal);
            float way = dot(face.point - start, face.normal);
            return frame_flat ? way / slope : slope / way;
        }

        // How much of a pixel is covered by the line in which two blocks cut each other.
        float cut(sampler2D seen, float width)
        {
            ivec2 here = ivec2(pixel);
            Surface own = surface_at(seen, here);
            float result = 0.0;
            for (int i = 0; i < 8 && own.depth < nothing; i++) {
                ivec2 there = here + ivec2(i % 4 == 0 ? 1 : i % 4 == 1 ? -1 : 0, i % 4 == 2 ? 1 : i % 4 == 3 ? -1 : 0) * (1 + i / 4);
                vec4 numbers = texelFetch(seen, clamp(there, ivec2(0), textureSize(seen, 0) - 1), 0);
                if (numbers.x <= 0.0 || (numbers.z == own.part && numbers.w == own.whole)) {
                    continue;
                }
                Surface other = surface_at(seen, there);
                if (dot(other.normal, own.normal) > 0.9999) {
                    continue;
                }
                float between = even_depth(own, pixel) - even_depth(other, pixel);
                vec2 slope = vec2(even_depth(own, pixel + vec2(1.0, 0.0)) - even_depth(other, pixel + vec2(1.0, 0.0)),
                    even_depth(own, pixel + vec2(0.0, 1.0)) - even_depth(other, pixel + vec2(0.0, 1.0))) - between;
                float away = abs(between) / max(length(slope), 1e-20);
                result = max(result, clamp(width * 0.5 + 0.5 - away, 0.0, 1.0));
            }
            return result;
        }

        """;

    /// <summary>Many lines close together would be one bright or dark spot. There each of them is weaker. Needs the target of <see cref="HowDense" />.</summary>
    public const string Density =
        """
        float thinned(sampler2D dense)
        {
            float around = 0.0;
            for (int i = 0; i < 9; i++) {
                around += texture(dense, place + (vec2(i % 3, i / 3) - 1.0) * 10.0 / frame_size).r / 9.0;
            }
            return min(1.0, 0.3 / max(around, 0.001));
        }

        """;

    /// <summary>How much of the surroundings of a pixel are lines, for <see cref="Density" />.</summary>
    /// <param name="ink">The lines, in the last of the four numbers.</param>
    /// <param name="dense">Where to, an eighth as large.</param>
    public static ScreenPass HowDense(ILookTarget ink, ILookTarget dense)
    {
        return new ScreenPass
        {
            Name = "how dense", Into = [dense], Inputs = [ink],
            Shader = """
                     float sum = 0.0;
                     for (int i = 0; i < 16; i++) {
                         sum += texture(input0, place + (vec2(i % 4, i / 4) - 1.5) * 2.0 / frame_size).a;
                     }
                     out_color = vec4(sum > 0.0 ? max(sum / 16.0, 1.0 / 255.0) : 0.0); // Not 0 where there is anything.
                     """
        };
    }

    /// <summary>Draws the faces as numbers into a target.</summary>
    public static ILookTarget DrawSurfaces(this IViewFrame frame)
    {
        var seen = frame.Target("seen", Format.R32G32B32A32Float);
        frame.DrawFaces(new FacePass { Name = "surfaces", Shader = "out_color = surface();", Into = [seen] });
        return seen;
    }
}
