//
// LinesLook.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels.Looks;

namespace Fluint.Levels.Looks;

/// <summary>A clean technical drawing: only what can be seen, outlines wide, inner edges thin, far things faint.</summary>
[ViewLook(ViewLooks.Lines, "Lines", 40, Description = "A clean drawing without faces: strong outlines, thin inner edges, and nothing that is behind something else.")]
public sealed class LinesLook : IViewLook
{
    public void Draw(IViewFrame frame)
    {
        var seen = frame.DrawSurfaces();
        var ink = frame.Target("ink");
        frame.DrawLines(new LinePass
        {
            Name = "edges", Into = [ink], Inputs = [seen], Test = LookDepth.Any, Blend = LookBlend.Most, Width = 1.8f, FadesShort = !frame.IsInside, Functions = Drawing.OfLines,
            Shader = """
                     float a = before(input0, 1.0);
                     float b = before(input0, -1.0);
                     if (max(a, b) < -slack()) {
                         discard;
                     }
                     float weight = outline(max(a, b));
                     float ink = cover(mix(0.9, 1.8, weight) * frame_scale) * mix(0.55, 1.0, weight) * mix(0.4, 1.0, nearness()) * strength;
                     out_color = vec4(mix(color, theme_text, 0.35 * weight) * ink, ink);
                     """
        });
        frame.DrawScreen(new ScreenPass
        {
            Name = "where blocks cut each other", Into = [ink], Inputs = [seen], Blend = LookBlend.Most, Functions = Drawing.OfScreen,
            Shader = """
                     float ink = cut(input0, 0.9 * frame_scale) * 0.5;
                     out_color = vec4(theme_wire * ink, ink);
                     """
        });
        var dense = frame.Target("dense", part: 0.125f);
        frame.DrawScreen(new ScreenPass
        {
            Name = "how dense", Into = [dense], Inputs = [ink],
            Shader = """
                     float sum = 0.0;
                     for (int i = 0; i < 16; i++) {
                         sum += texture(input0, place + (vec2(i % 4, i / 4) - 1.5) * 2.0 / frame_size).a;
                     }
                     out_color = vec4(sum / 16.0);
                     """
        });
        frame.DrawGround();
        frame.DrawScreen(new ScreenPass
        {
            Name = "ink", Inputs = [ink, dense], Blend = LookBlend.Mix,
            Shader = """
                     vec4 ink = texelFetch(input0, ivec2(pixel), 0);
                     if (ink.a <= 0.0) {
                         discard;
                     }
                     // Many lines close together would be one bright spot. There each of them is weaker.
                     float around = 0.0;
                     for (int i = 0; i < 9; i++) {
                         around += texture(input1, place + (vec2(i % 3, i / 3) - 1.0) * 10.0 / frame_size).r / 9.0;
                     }
                     out_color = vec4(ink.rgb / ink.a, ink.a * min(1.0, 0.3 / max(around, 0.001)));
                     """
        });
    }
}
