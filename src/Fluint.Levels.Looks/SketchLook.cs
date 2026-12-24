//
// SketchLook.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels.Looks;

namespace Fluint.Levels.Looks;

/// <summary>As if drawn by hand: lines that waver, and flat colours that do not quite keep to them.</summary>
/// <remarks>
///     What makes it waver is noise that moves the place where a pixel looks up lines and colours. The noise belongs to the points of the
///     level and not to the screen, so the lines stay the same when the camera stands still and go along with the walls when it moves. Its
///     waves always have about the same length on the screen: from far away they are longer ones in the level, and between two lengths one goes
///     over into the other.
/// </remarks>
[ViewLook(ViewLooks.Spatial, "Sketch", 15, Description = "Drawn by hand: lines that waver and flat colours, without light and shadow.")]
public sealed class SketchLook : IViewLook
{
    private const string Hand =
        """
        // The nearest thing around a pixel. Next to an outline the empty side takes the same as the full one, so that both move together.
        Surface around(vec2 at)
        {
            Surface result = surface_at(input0, ivec2(at));
            for (int i = 0; i < 16; i++) {
                float angle = float(i) * 0.785398;
                Surface other = surface_at(input0, ivec2(at + vec2(cos(angle), sin(angle)) * frame_scale * (i < 8 ? 2.5 : 5.0)));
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
            float size = log2(metres(there.depth) * frame_scale * 34.0);
            float whole_size = floor(size);
            return mix(waves(there.point, exp2(whole_size)), waves(there.point, exp2(whole_size + 1.0)), smoothstep(0.0, 1.0, size - whole_size));
        }

        """;

    public void Draw(IViewFrame frame)
    {
        var (seen, colors, ink) = (frame.Target("seen", Format.R32G32B32A32Float), frame.Target("colours"), frame.Target("ink"));
        frame.DrawFaces(new FacePass { Name = "surfaces", Into = [seen, colors], Shader = "out_color = surface(); out_color1 = vec4(color, 1.0);" });
        frame.DrawLines(new LinePass
        {
            Name = "edges", Into = [ink], Inputs = [seen], Test = LookDepth.Any, Blend = LookBlend.Most, Width = 1.8f, Fading = frame.IsInside ? null : LineFading.Usual, Functions = Drawing.OfLines,
            Shader = """
                     float gap = room(input0);
                     if (gap < -slack()) {
                         discard;
                     }
                     out_color = vec4(cover(mix(1.0, 1.8, outline(gap)) * frame_scale) * mix(0.7, 1.0, outline(gap)) * strength);
                     """
        });
        frame.DrawScreen(new ScreenPass
        {
            Name = "where blocks cut each other", Into = [ink], Inputs = [seen], Blend = LookBlend.Most, Functions = Drawing.OfScreen,
            Shader = "out_color = vec4(cut(input0, frame_scale) * 0.7);"
        });
        frame.DrawGround();
        frame.DrawScreen(new ScreenPass
        {
            Name = "by hand", Inputs = [seen, colors, ink], Blend = LookBlend.Mix, Functions = Hand,
            Shader = """
                     Surface there = around(pixel);
                     if (there.depth >= nothing) {
                         discard;
                     }
                     vec3 waves = waver(there);
                     vec2 one_pixel = frame_scale / frame_size * vec2(1.0, UP);
                     vec4 fill = texture(input1, place - waves.zx * 2.6 * one_pixel);
                     float first = texture(input2, place + waves.xy * 2.4 * one_pixel).a;
                     float second = texture(input2, place + waves.yz * 3.2 * one_pixel).a;
                     // A pencil is not equally black everywhere.
                     float grain = 0.82 + 0.18 * noise(there.point / (metres(there.depth) * frame_scale * 2.5));
                     float ink = clamp(max(first, second * 0.45) * grain, 0.0, 1.0);
                     float cover = max(fill.a, ink);
                     if (cover <= 0.0) {
                         discard;
                     }
                     vec3 paint = mix(theme_pane, fill.rgb / max(fill.a, 0.001), 0.85);
                     vec3 pencil = theme_pane * 0.35;
                     // Beside the colours the pencil is on the empty pane, which is as dark as it.
                     pencil = mix(theme_text * 0.8, pencil, fill.a);
                     out_color = vec4(mix(paint, pencil, ink), cover);
                     """
        });
    }
}
