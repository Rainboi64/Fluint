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
    public const string OfLines =
        """
        // What can be seen of an edge: how much of it, and how far behind it the next thing is, from 0 for a corner between two faces that both can be
        // seen to 1 for a line with nothing near behind it. Both change slowly from pixel to pixel, so nothing flickers or breaks into dashes.
        struct Sight {
            float visible;
            float outline;
        };

        // Four pixels around a place, as in a soft picture. Faces are not exact, and a line on a face is not behind it.
        vec2 sight_at(sampler2D seen, vec2 at)
        {
            float one = metres(depth);
            float slack = one * 0.8 + 0.0005 + abs(depth) * 0.00002;
            ivec2 corner = ivec2(floor(at - 0.5));
            vec2 t = at - 0.5 - vec2(corner);
            vec2 result = vec2(0.0);
            for (int i = 0; i < 4; i++) {
                ivec2 away = ivec2(i % 2, i / 2);
                Surface there = surface_at(seen, corner + away);
                float gap = dot(there.normal, point - there.point);
                float weight = (away.x == 1 ? t.x : 1.0 - t.x) * (away.y == 1 ? t.y : 1.0 - t.y);
                result += weight * vec2(smoothstep(-2.0 * slack, -slack, gap), smoothstep(1.5, 14.0, gap / one / frame_scale));
            }
            return result;
        }

        // An edge right behind an outline is hidden at its own place, although one of its sides may look past the outline.
        Sight sight(sampler2D seen)
        {
            vec2 left = sight_at(seen, on_line + across * 1.3);
            vec2 right = sight_at(seen, on_line - across * 1.3);
            float result = max(left.y, right.y);
            if (result > 0.0) {
                // Something narrow has an outline on both sides, and two strong ones would be all that is left of it.
                float narrow = min(max(left.y, sight_at(seen, on_line + across * 3.5 * frame_scale).y), max(right.y, sight_at(seen, on_line - across * 3.5 * frame_scale).y));
                result *= 1.0 - 0.85 * narrow;
            }
            return Sight(sight_at(seen, on_line).x * max(left.x, right.x), result);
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
                     out_color = vec4(sum / 16.0);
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
