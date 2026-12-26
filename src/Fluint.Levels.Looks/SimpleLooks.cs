//
// SimpleLooks.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Input;
using Fluint.Layer.Levels.Looks;

namespace Fluint.Levels.Looks;

/// <summary>The colours of the materials without their images.</summary>
[ViewLook("colours", "Colours", 20, Letter = Key.C, Description = "The colours of the materials without their images, in the light.")]
public sealed class ColoursLook : IViewLook
{
    public void Draw(IViewFrame frame)
    {
        frame.DrawFaces(new FacePass { Name = "colours", Shader = "out_color = vec4(color * light(normal), 1.0);" });
        frame.DrawGround();
        frame.DrawEdges();
    }
}

/// <summary>Everything as if it were made of the same clay.</summary>
[ViewLook("solid", "Solid", 30, Letter = Key.O, Description = "Everything in one grey, in the light, so that only the shape counts.")]
public sealed class SolidLook : IViewLook
{
    public void Draw(IViewFrame frame)
    {
        frame.DrawFaces(new FacePass { Name = "solid", Shader = "out_color = vec4(theme_surface * light(normal), 1.0);" });
        frame.DrawGround();
        frame.DrawEdges();
    }
}

/// <summary>All lines, also those behind something. It draws no faces at all, so nothing is cheaper.</summary>
[ViewLook("wireframe", "Wireframe", 50, Letter = Key.W, Description = "All edges, also those that are behind something.")]
public sealed class WireframeLook : IViewLook
{
    public void Draw(IViewFrame frame)
    {
        frame.DrawLines(new LinePass { Test = LookDepth.Any, Opacity = frame.IsInside ? 1 : 0.85f, WithSeams = true, Fading = frame.IsInside ? null : new LineFading(1, 5) });
    }
}

/// <summary>Faces like coloured glass.</summary>
[ViewLook("xray", "X-ray", 60, Letter = Key.X, Description = "Faces that one can see through, and pick what is behind them.")]
public sealed class XrayLook : IViewLook
{
    public void Draw(IViewFrame frame)
    {
        frame.DrawFaces(new FacePass
        {
            Name = "see-through", Test = LookDepth.Any, Blend = LookBlend.Mix,
            // A face seen from the side is longer to look through.
            Shader = "out_color = vec4(mix(color, theme_text, 0.2) * light(normal), mix(0.3, 0.12, abs(dot(normal, normalize(u_forward.xyz)))));"
        });
        frame.DrawLines(new LinePass { Test = LookDepth.Any, Opacity = 0.5f, WithSeams = true, Fading = frame.IsInside ? null : LineFading.Usual });
    }
}

internal static class Edges
{
    /// <summary>The edges that can be seen, a little weaker than the faces they belong to.</summary>
    public static void DrawEdges(this IViewFrame frame)
    {
        frame.DrawLines(new LinePass { Opacity = frame.IsInside ? 0.8f : 0.32f, Fading = frame.IsInside ? null : LineFading.Usual });
    }
}
