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

        // The nearest thing around a pixel. Next to an outline the empty side takes the same as the full one, so that both move together.
        Surface around(vec2 at)
        {
            Surface result = surface_at(input0, ivec2(at));
            for (int i = 0; i < 8; i++) {
                float angle = float(i) * 0.785398;
                Surface other = surface_at(input0, ivec2(at + vec2(cos(angle), sin(angle)) * frame_scale * 2.5));
                if (other.depth < result.depth) {
                    result = other;
                }
            }
            return result;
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
            return mix(waves(there.point, exp2(whole_size)), waves(there.point, exp2(whole_size + 1.0)), smoothstep(0.0, 1.0, size - whole_size));
        }

        """;

    public void Draw(IViewFrame frame)
    {
        var (seen, colors, ink) = (frame.Target("seen", Format.R32G32B32A32Float), frame.Target("colours"), frame.Target("ink"));
        frame.DrawFaces(new FacePass { Name = "surfaces", Into = [seen, colors], Shader = "out_color = surface(); out_color1 = vec4(color, 1.0);" });
        Vector4[] values = [new Vector4(Strength, 0, 0, 0)];
        frame.DrawLines(new LinePass
        {
            Name = "edges", Into = [ink], Inputs = [seen], Test = LookDepth.Any, Blend = LookBlend.Most, Width = 1.8f, WithSeams = true, Fading = frame.IsInside ? null : LineFading.Usual, Functions = Drawing.OfLines,
            Values = values,
            Shader = """
                     float gap = room(input0);
                     if (gap < -slack()) {
                         discard;
                     }
                     float weight = is_seam ? 0.0 : outline(gap);
                     vec2 width = mix(vec2(0.8, 1.1), vec2(1.1, 1.8), values[0].x);
                     vec2 dark = mix(vec2(0.45, 0.7), vec2(0.7, 1.0), values[0].x);
                     out_color = vec4(cover(mix(width.x, width.y, weight) * (is_seam ? 0.7 : 1.0) * frame_scale) * mix(dark.x, dark.y, weight) * (is_seam ? 0.55 : 1.0) * strength);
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
                     Surface there = around(pixel);
                     if (there.depth >= nothing) {
                         discard;
                     }
                     vec3 waves = waver(there);
                     vec2 one_pixel = frame_scale / frame_size * vec2(1.0, UP);
                     vec4 fill = texture(input1, place - waves.zx * mix(1.0, 2.4, strength) * one_pixel);
                     float first = texture(input2, place + waves.xy * mix(0.6, 2.2, strength) * one_pixel).a;
                     float second = texture(input2, place + waves.yz * mix(1.0, 3.0, strength) * one_pixel).a * max(strength - 0.4, 0.0) * 0.7;
                     // The hand presses more here and less there, and a pencil is not equally black everywhere.
                     float grain = 0.84 + 0.10 * waves.z + 0.16 * noise(there.point / (metres(there.depth) * frame_scale * 2.5));
                     float ink = clamp(max(first, second) * grain, 0.0, 1.0) * thinned(input3);
                     float cover = max(fill.a, ink);
                     if (cover <= 0.0) {
                         discard;
                     }
                     vec3 paint = mix(theme_pane, fill.rgb / max(fill.a, 0.001), 0.85);
                     // On something dark the line is lighter than it, and beside the colours it is on the empty pane, which is dark too.
                     float bright = dot(paint, vec3(0.3, 0.6, 0.1));
                     vec3 pencil = mix(paint + 0.2, paint * mix(0.5, 0.3, strength), smoothstep(0.18, 0.34, bright));
                     pencil = mix(mix(theme_wire, theme_text, 0.6), pencil, fill.a);
                     out_color = vec4(mix(paint, pencil, ink), cover);
                     """
        });
    }
}
