//
// LinesLook.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Input;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels.Looks;

namespace Fluint.Levels.Looks;

/// <summary>A clean technical drawing: only what can be seen, outlines wide, inner edges thin, far things faint.</summary>
/// <remarks>
///     Far away there are more edges than pixels, and all of them together would be grey noise. Three things are done about that. Lines that are
///     short on the screen are not drawn. Of a tree or a copy that is far away the lines inside of it fade, and it gets a line around it
///     instead, as somebody who draws would do it. And where lines are still close together, each of them is weaker.
/// </remarks>
[ViewLook(ViewLooks.Lines, "Lines", 40, Letter = Key.N, Description = "A clean drawing without faces: strong outlines, thin inner edges, and nothing that is behind something else.")]
public sealed class LinesLook : IViewLook
{
    private const string Far =
        """
        // 1 where a point of the screen is so many metres that a thing counts as a whole.
        float farness(float depth)
        {
            return smoothstep(0.03, 0.08, metres(depth) * frame_scale);
        }

        """;

    // The distance along the line is that on the screen, so the dashes are equally long everywhere. Of what is so far away that it counts as a whole nothing
    // hidden is shown, because that would be noise.
    private const string Hidden =
        """
        float hidden = 0.0;
        if (seen.visible < 1.0) {
            float along = dot(on_line, vec2(-across.y, across.x)) / frame_scale;
            float dash = clamp((2.5 - abs(mod(along, 8.0) - 4.0)) * frame_scale + 0.5, 0.0, 1.0);
            hidden = (1.0 - seen.visible) * cover((is_seam ? 0.6 : 0.8) * frame_scale) * dash * (is_seam ? 0.24 : 0.42) * mix(0.6, 1.0, nearness(depth)) * strength * (1.0 - far);
        }

        """;

    public void Draw(IViewFrame frame)
    {
        var seen = frame.DrawSurfaces();
        var ink = frame.Target("ink");
        // Which tree or copy is where, with the holes between its leaves closed.
        var wholes = frame.Target("wholes", Format.R32G32Float, 0.25f);
        frame.DrawScreen(new ScreenPass
        {
            Name = "what belongs together", Into = [wholes], Inputs = [seen],
            Shader = """
                     vec2 nearest = vec2(0.0, nothing);
                     for (int i = 0; i < 25; i++) {
                         vec4 there = texelFetch(input0, clamp(ivec2(pixel * 4.0) + (ivec2(i % 5, i / 5) - 2) * 2, ivec2(0), ivec2(frame_size) - 1), 0);
                         if (there.w > 0.0 && there.x < nearest.y) {
                             nearest = there.wx;
                         }
                     }
                     out_color = vec4(nearest.x > 0.0 ? nearest : vec2(0.0), 0.0, 1.0);
                     """
        });
        frame.DrawLines(new LinePass
        {
            Name = "edges", Into = [ink], Inputs = [seen, wholes], Test = frame.ShowsHidden ? LookDepth.Any : LookDepth.Near, Blend = LookBlend.Most, Width = 1.8f, WithSeams = true, Fading = frame.IsInside ? null : new LineFading(4, 14),
            Functions = Drawing.OfLines(frame) + Drawing.Nearness + Far,
            Shader = """
                     // Inside of something that counts as a whole nearly nothing is left of a line, so there it is enough to know whether it is hidden.
                     bool is_inside = false;
                     float far = whole > 0.0 ? farness(depth) : 0.0;
                     if (far > 0.0) {
                         vec2 middle = on_line / 4.0;
                         is_inside = texelFetch(input1, ivec2(middle + across * 1.5), 0).x == whole && texelFetch(input1, ivec2(middle - across * 1.5), 0).x == whole;
                     }
                     Sight seen;
                     if (is_inside && far >= 1.0) {
                         seen = Sight(is_speck ? 1.0 : sight_at(input0, 0.0).x, 0.0, 0.0);
                     } else {
                         seen = sight(input0);
                     }

                     """ + (frame.ShowsHidden ? Hidden : "const float hidden = 0.0;\n") + """
                     float weight = is_seam ? 0.0 : seen.outline * (1.0 - 0.85 * seen.narrow); // Two strong lines would be all that is left of a bar.
                     float ink = cover((is_seam ? 0.6 : mix(0.9, 1.7, weight)) * frame_scale) * (is_seam ? 0.42 : mix(0.6, 1.0, weight)) * mix(0.5, 1.0, nearness(depth)) * strength * seen.visible;
                     ink *= mix(1.0, is_inside ? 0.12 : 0.4, far);
                     out_color = max(vec4(mix(color, theme_text, 0.35 * weight) * ink, ink), vec4(mix(color, theme_text, 0.2) * hidden, hidden));
                     """
        });
        frame.DrawScreen(new ScreenPass
        {
            Name = "where blocks cut each other", Into = [ink], Inputs = [seen], Blend = LookBlend.Most, Functions = Drawing.OfScreen + Far,
            Shader = """
                     float ink = cut(input0, 0.9 * frame_scale);
                     ink = ink > 0.0 ? ink * 0.5 * (1.0 - farness(surface_at(input0, ivec2(pixel)).depth)) : 0.0;
                     out_color = vec4(theme_wire * ink, ink);
                     """
        });
        frame.DrawScreen(new ScreenPass
        {
            Name = "around what is far away", Into = [ink], Inputs = [wholes], Blend = LookBlend.Most, Functions = Drawing.Nearness + Far,
            Shader = """
                     // How much of the surroundings belongs to the same thing. Where that is one half, its border goes through, and it does so smoothly.
                     vec2 at = pixel / 4.0 - 0.5;
                     ivec2 corner = ivec2(floor(at));
                     vec2 t = at - floor(at);
                     vec2 own = texelFetch(input0, corner + ivec2(round(t)), 0).xy;
                     vec4 across = vec4((1.0 - t.x) * (1.0 - t.x) * (1.0 - t.x), 4.0 - 6.0 * t.x * t.x + 3.0 * t.x * t.x * t.x, 0.0, t.x * t.x * t.x) / 6.0;
                     vec4 along = vec4((1.0 - t.y) * (1.0 - t.y) * (1.0 - t.y), 4.0 - 6.0 * t.y * t.y + 3.0 * t.y * t.y * t.y, 0.0, t.y * t.y * t.y) / 6.0;
                     across.z = 1.0 - across.x - across.y - across.w;
                     along.z = 1.0 - along.x - along.y - along.w;
                     float same = 0.0;
                     float depth = own.x > 0.0 ? own.y : nothing;
                     for (int i = 0; i < 16; i++) {
                         vec2 there = texelFetch(input0, clamp(corner + ivec2(i % 4, i / 4) - 1, ivec2(0), textureSize(input0, 0) - 1), 0).xy;
                         same += there.x == own.x ? across[i % 4] * along[i / 4] : 0.0;
                         depth = there.x > 0.0 ? min(depth, there.y) : depth;
                     }
                     if (depth >= nothing) {
                         discard;
                     }
                     float ink = clamp(0.55 * frame_scale + 0.5 - (same - 0.5) * 7.0, 0.0, 1.0) * farness(depth) * mix(0.45, 0.85, nearness(depth));
                     out_color = vec4(mix(theme_wire, theme_text, 0.35) * ink, ink);
                     """
        });
        var dense = frame.Target("dense", part: 0.125f);
        frame.DrawScreen(Drawing.HowDense(ink, dense));
        frame.DrawGround();
        frame.DrawScreen(new ScreenPass
        {
            Name = "ink", Inputs = [ink, dense], Blend = LookBlend.Mix, Functions = Drawing.Density,
            Shader = """
                     vec4 ink = texelFetch(input0, ivec2(pixel), 0);
                     if (ink.a <= 0.0) {
                         discard;
                     }
                     out_color = vec4(ink.rgb / ink.a, ink.a * thinned(input1));
                     """
        });
    }
}
