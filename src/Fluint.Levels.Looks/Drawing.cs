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
        // How far the edge is in front of what is seen on one side of it, in metres. Negative: that side hides it.
        float before(sampler2D seen, float direction)
        {
            Surface there = surface_at(seen, ivec2(floor(pixel + across * (direction * 1.3 - side))));
            return dot(there.normal, point - there.point);
        }

        // Faces are not exact, and a line on a face is not behind it.
        float slack()
        {
            return metres(depth) * 0.3 + 0.0005 + abs(depth) * 0.00002;
        }

        // How far the edge is in front of what is on the side where more room is, and negative when it cannot be seen. An edge right behind an
        // outline is hidden in its own pixel, although one of its sides may look past the outline.
        float room(sampler2D seen)
        {
            float middle = before(seen, 0.0);
            return middle < -slack() ? middle : max(before(seen, 1.0), before(seen, -1.0));
        }

        // 1 for a line with nothing near behind it, 0 for a corner between two faces that both can be seen.
        float outline(float gap)
        {
            return smoothstep(2.0, 24.0, gap / metres(depth) / frame_scale);
        }

        // How much of a corner is left between two sides of the same block that nearly look the same way. Nobody draws lines on a round pillar, although its
        // roundness is made of flat sides here: up to 24 degrees between two of them count as round. The places are written as in before(), so that they are
        // read only once.
        float sharpness(sampler2D seen)
        {
            Surface one = surface_at(seen, ivec2(floor(pixel + across * (1.0 * 1.3 - side))));
            Surface other = surface_at(seen, ivec2(floor(pixel + across * (-1.0 * 1.3 - side))));
            bool is_same = one.depth < nothing && other.depth < nothing && one.part == other.part && one.whole == other.whole;
            float turned = dot(one.normal, other.normal);
            return is_same && turned > 0.9135 && turned < 0.9999 ? 0.0 : 1.0;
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
            for (int i = 0; i < 4 && own.depth < nothing; i++) {
                Surface other = surface_at(seen, here + ivec2(i == 0 ? 1 : i == 1 ? -1 : 0, i == 2 ? 1 : i == 3 ? -1 : 0));
                if (other.depth >= nothing || (other.part == own.part && other.whole == own.whole) || dot(other.normal, own.normal) > 0.9999) {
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
