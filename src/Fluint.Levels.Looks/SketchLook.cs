//
// SketchLook.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Input;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Looks;

/// <summary>As if drawn by hand: lines that waver, and flat colours that do not quite keep to them.</summary>
/// <remarks>
///     What makes it waver is noise that moves the place where a pixel looks up lines and colours. The noise belongs to the points of the
///     level and not to the screen, so the lines stay the same when the camera stands still and go along with the walls when it moves. Its
///     waves always have about the same length on the screen: from far away they are longer ones in the level, and between two lengths one goes
///     over into the other.
///     <para>
///         People build in this look all day, so it is a quiet one: a line is a darker tone of the colour under it and not black, and where
///         many are close together each of them is weaker. How much of a hand there is in it is one number, <see cref="Strength" />.
///     </para>
/// </remarks>
[ViewLook(ViewLooks.Spatial, "Sketch", 15, Letter = Key.S, Description = "For building: flat colours and quiet lines as if drawn by hand, without light and shadow.")]
public sealed class SketchLook : IViewLook
{
    /// <summary>From 0, almost a clean drawing, to 1, a quick one with a soft pencil.</summary>
    private const float Strength = 0.5f;

    private const string Hand =
        """
        #define strength values[0].x
        #define is_crowded (values[0].y > 0.5)

        // The nearest thing around a pixel. Next to an outline the empty side takes the same as the full one, so that both move together. What is closer on
        // the screen is asked first: beside the foot of a bar the bar counts, and not the floor in front of it.
        Surface around(vec2 at, out ivec2 nearest)
        {
            ivec2 last = ivec2(frame_size) - 1;
            nearest = ivec2(at);
            float depth = texelFetch(input0, nearest, 0).x;
            bool is_empty = depth <= 0.0;
            // The last eight are as far away as a line that wavers can be from its place, the others are for what is narrower than that.
            for (int i = is_crowded ? 8 : 0; i < 16; i++) {
                if (is_empty && depth > 0.0 && (i == 4 || i == 8)) {
                    break;
                }
                int one = i < 8 ? (i % 4) * 2 + 1 : i - 8 + (i - 8) / 4;
                vec2 away = (vec2(float(one % 3), float(one / 3)) - 1.0) * (i < 4 ? 1.0 : i < 8 ? 2.0 : one % 2 == 0 ? 2.5 : 3.5);
                ivec2 there = clamp(ivec2(at + away * frame_scale), ivec2(0), last);
                float other = texelFetch(input0, there, 0).x;
                if (other > 0.0 && (other < depth || depth <= 0.0)) {
                    depth = other;
                    nearest = there;
                }
            }
            return surface_at(input0, nearest);
        }

        vec3 waves(vec3 point, float length_in_metres)
        {
            vec3 at = point / length_in_metres;
            return vec3(noise(at + 3.7), noise(at.yzx + 41.3), noise(at.zxy + 87.1));
        }

        vec3 waver(Surface there)
        {
            float size = log2(metres(there.depth) * frame_scale * mix(120.0, 40.0, strength));
            float whole_size = floor(size);
            if (is_crowded) {
                return waves(there.point, exp2(whole_size));
            }
            return mix(waves(there.point, exp2(whole_size)), waves(there.point, exp2(whole_size + 1.0)), smoothstep(0.0, 1.0, size - whole_size));
        }

        """;

    public void Draw(IViewFrame frame)
    {
        var (seen, colors, ink) = (frame.Target("seen", Format.R32G32B32A32Float), frame.IsCrowded ? frame.Target("colours") : frame.SmoothTarget("colours"), frame.Target("ink"));
        if (frame.IsCrowded)
        {
            // Everything goes only once to the graphics card. The colours then have steps, but lines are over nearly all of them.
            frame.DrawFaces(new FacePass { Name = "surfaces", Into = [seen, colors], Shader = "out_color = surface(); out_color1 = vec4(color, 1.0);" });
        }
        else
        {
            frame.DrawFaces(new FacePass { Name = "colours", Into = [colors], Shader = "out_color = vec4(color, 1.0);" });
            frame.DrawFaces(new FacePass { Name = "surfaces", Into = [seen], Shader = "out_color = surface();" });
        }

        Vector4[] values = [new Vector4(Strength, frame.IsCrowded ? 1 : 0, 0, 0)];
        frame.DrawLines(new LinePass
        {
            Name = "edges", Into = [ink], Inputs = [seen], Test = LookDepth.Near, Blend = LookBlend.Most, Width = 1.8f, WithSeams = true, Fading = frame.IsInside ? null : LineFading.Usual, Functions = Drawing.OfLines(frame),
            Values = values,
            Shader = """
                     Sight seen = sight(input0);
                     float weight = is_seam ? 0.0 : seen.outline;
                     vec2 width = mix(vec2(0.8, 1.1), vec2(1.1, 1.8), values[0].x);
                     vec2 dark = mix(vec2(0.45, 0.7), vec2(0.7, 1.0), values[0].x);
                     out_color = vec4(cover(mix(width.x, width.y, weight * (1.0 - 0.85 * seen.narrow)) * (is_seam ? 0.7 : 1.0) * frame_scale) * mix(dark.x, dark.y, weight) * (is_seam ? 0.55 : 1.0) * strength * seen.visible);
                     """
        });
        frame.DrawScreen(new ScreenPass
        {
            Name = "where blocks cut each other", Into = [ink], Inputs = [seen], Blend = LookBlend.Most, Functions = Drawing.OfScreen, Values = values,
            Shader = "out_color = vec4(cut(input0, frame_scale) * mix(0.45, 0.7, values[0].x));"
        });
        var dense = frame.Target("dense", part: 0.125f);
        frame.DrawScreen(Drawing.HowDense(ink, dense));
        frame.DrawGround();
        frame.DrawScreen(new ScreenPass
        {
            Name = "by hand", Inputs = [seen, colors, ink, dense], Blend = LookBlend.Mix, Functions = Hand + Drawing.Density, Values = values,
            Shader = """
                     // Most of a view is the middle of a face. No line is near there, so nothing wavers.
                     if (texture(input3, place).r <= 0.0) {
                         vec4 even = texelFetch(input1, ivec2(pixel), 0);
                         if (even.a <= 0.0) {
                             discard;
                         }
                         out_color = vec4(mix(theme_pane, even.rgb / even.a, 0.85), even.a);
                         return;
                     }
                     ivec2 nearest;
                     Surface there = around(pixel, nearest);
                     if (there.depth >= nothing) {
                         discard;
                     }
                     vec3 waves = waver(there);
                     vec2 one_pixel = frame_scale / frame_size * vec2(1.0, UP);
                     vec4 fill = texture(input1, place - waves.zx * mix(0.8, 1.8, strength) * one_pixel);
                     float first = texture(input2, place + waves.xy * mix(0.6, 2.2, strength) * one_pixel).a;
                     float second = texture(input2, place + waves.yz * mix(1.0, 3.0, strength) * one_pixel).a * max(strength - 0.4, 0.0) * 0.7;
                     // The hand presses more here and less there, and a pencil is not equally black everywhere.
                     float grain = 0.84 + 0.10 * waves.z + 0.16 * noise(there.point / (metres(there.depth) * frame_scale * 2.5));
                     float ink = clamp(max(first, second) * grain, 0.0, 1.0) * thinned(input3);
                     float cover = max(fill.a, ink);
                     if (cover <= 0.0) {
                         discard;
                     }
                     // The colour of a line is that of what it belongs to, also where it is beside it. Otherwise it would change along the way.
                     // Something narrower than a pixel can miss the one that it was found at, then the pixels around it know.
                     vec4 near = texelFetch(input1, nearest, 0);
                     for (int i = 0; i < 4 && near.a < 0.5; i++) {
                         near += texture(input1, (vec2(nearest) + 0.5 + vec2(ivec2(i % 2, i / 2) * 2 - 1)) / frame_size);
                     }
                     vec3 own = mix(theme_pane, near.a > 0.0 ? near.rgb / near.a : theme_wire, 0.85);
                     vec3 paint = mix(own, mix(theme_pane, fill.rgb / max(fill.a, 0.001), 0.85), fill.a);
                     float bright = dot(own, vec3(0.3, 0.6, 0.1));
                     vec3 pencil = mix(own + 0.2, own * mix(0.5, 0.3, strength), smoothstep(0.18, 0.34, bright));
                     out_color = vec4(mix(paint, pencil, ink), cover);
                     """
        });
    }
}
