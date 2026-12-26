//
// BlueprintLook.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Input;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;

namespace Fluint.Levels.Looks;

/// <summary>The edges of what can be seen and of what is behind it, layer by layer, as on the paper that plans used to be copied to.</summary>
[ViewLook("blueprint", "Blueprint", 70, Letter = Key.B, HasClearMarks = true, Description = "For mechanisms: edges that can be seen and edges that cannot, the weaker the more is in front of them, and clear marks for joints.")]
public sealed class BlueprintLook : IViewLook
{
    private const string Color = "vec3 paper() { return mix(theme_pane, theme_accent, 0.2) * vec3(0.55, 0.85, 1.35); }\n";

    public void Draw(IViewFrame frame)
    {
        // The same paper as below, a little lighter.
        var (pane, accent, text) = (frame.ColorOf(ThemeColor.Pane), frame.ColorOf(ThemeColor.Accent), frame.ColorOf(ThemeColor.Text));
        var paper = Vector4.Lerp(pane, accent, 0.2f);
        frame.StyleSection(new SectionStyle(new Vector4(paper.X * 0.55f + 0.04f, paper.Y * 0.85f + 0.06f, paper.Z * 1.35f + 0.09f, 1), Vector4.Lerp(text, accent, 0.15f), 0.06f));
        // Each layer is what would be seen if all layers before it were taken away.
        ILookTarget[] layers = [frame.DrawSurfaces(), frame.Target("second", Format.R32G32Float), frame.Target("third", Format.R32G32Float), frame.Target("fourth", Format.R32G32Float)];
        var depth = frame.DepthTarget("behind");
        for (var i = 1; i < layers.Length; i++)
        {
            frame.Clear(depth);
            frame.DrawFaces(new FacePass
            {
                Name = "what is behind", Into = [layers[i]], Inputs = [layers[i - 1]], Depth = depth,
                Shader = """
                         float before = texelFetch(input0, ivec2(pixel), 0).x;
                         if (before <= 0.0 || depth <= before + 0.001 + before * 0.00002) {
                             discard;
                         }
                         out_color = surface();
                         """
            });
        }

        if (!frame.IsInside)
        {
            frame.DrawScreen(new ScreenPass
            {
                Name = "paper", Inputs = layers, Blend = LookBlend.Mix, Functions = Color,
                Shader = """
                         vec3 color = paper();
                         float glass = 1.0;
                         glass *= texelFetch(input3, ivec2(pixel), 0).x > 0.0 ? 0.95 : 1.0;
                         glass *= texelFetch(input2, ivec2(pixel), 0).x > 0.0 ? 0.95 : 1.0;
                         glass *= texelFetch(input1, ivec2(pixel), 0).x > 0.0 ? 0.94 : 1.0;
                         Surface front = surface_at(input0, ivec2(pixel));
                         glass *= front.depth < nothing ? mix(1.0, 0.86, light(front.normal)) : 1.0;
                         out_color = vec4(color + theme_text * vec3(0.5, 0.7, 1.0) * (1.0 - glass) * 0.55, frame_flat ? mix(0.95, 0.55, glass) : 1.0);
                         """
            });
        }

        frame.DrawGround();
        var ink = frame.Target("ink");
        frame.DrawLines(new LinePass
        {
            Name = "edges", Into = [ink], Inputs = layers, Test = LookDepth.Any, Blend = LookBlend.Most, Width = 1.6f, WithSeams = true, Fading = frame.IsInside ? null : LineFading.Usual, Functions = Drawing.OfLines(frame),
            Shader = """
                     Sight front = sight(input0);
                     float ink = cover((is_seam ? 0.7 : mix(1.0, 1.6, front.outline * (1.0 - 0.85 * front.narrow))) * frame_scale) * front.visible;
                     if (front.visible < 1.0) {
                         // Behind which layer it is. Most lines show in the second, and then nobody has to ask the others.
                         float behind = 0.42;
                         float second = sight_at(input1, 0.0).x;
                         if (second < 1.0) {
                             float third = sight_at(input2, 0.0).x;
                             float deeper = third < 1.0 ? mix(0.09, 0.16, sight_at(input3, 0.0).x) : 0.0;
                             behind = mix(mix(deeper, 0.26, third), 0.42, second);
                         }
                         ink = max(ink, cover((is_seam ? 0.7 : 0.9) * frame_scale) * behind * (1.0 - front.visible));
                     }
                     ink *= (is_seam ? 0.45 : 1.0) * strength;
                     out_color = vec4(ink);
                     """
        });
        frame.DrawScreen(new ScreenPass
        {
            Name = "where blocks cut each other", Into = [ink], Inputs = [layers[0]], Blend = LookBlend.Most, Functions = Drawing.OfScreen,
            Shader = "out_color = vec4(cut(input0, frame_scale));"
        });
        frame.DrawScreen(new ScreenPass
        {
            Name = "ink", Inputs = [ink], Blend = LookBlend.Mix,
            Shader = "out_color = vec4(mix(theme_text, theme_accent, 0.15), texelFetch(input0, ivec2(pixel), 0).a);"
        });
    }
}
