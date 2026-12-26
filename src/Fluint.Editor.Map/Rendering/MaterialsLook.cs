//
// MaterialsLook.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using Fluint.Layer.Input;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Rendering;

/// <summary>What a level looks like: its materials in its own light. It is here and not with the other looks so that there always is one.</summary>
/// <remarks>Fluint adds no colour. Without a sun in the level there is a white one, and everything around is grey.</remarks>
[ViewLook(ViewLooks.Materials, "Render", 10, Letter = Key.R, IsFinished = true, Description = "The finished picture: the materials in the light of the level, without grid, marks and handles. It only shows; work on the level in another view.")]
public sealed class MaterialsLook : IViewLook
{
    private const string Reflect = "vec3 base = to_light(color); Reflected seen = reflect_light(base, roughness, metalness, point, bent_normal, normal);";

    /// <summary>Also what a pass without a shader of its own does. Glass comes last, over everything that is behind it.</summary>
    internal static readonly IReadOnlyList<FacePass> Faces =
    [
        new()
        {
            Name = "materials", Which = LookFaces.Solid, WithImages = true, WithLight = true,
            Shader = Reflect + "out_color = vec4(to_screen(seen.scattered + seen.mirrored + base * glow), 1.0);"
        },
        new()
        {
            Name = "materials to look through", Which = LookFaces.SeeThrough, WithImages = true, WithLight = true, Test = LookDepth.InFront, Blend = LookBlend.Over,
            Shader = Reflect + """
                               float through = transparency * (1.0 - seen.share);
                               out_color = vec4(to_screen((seen.scattered + base * glow) * (1.0 - transparency) + seen.mirrored), 1.0 - through);
                               """
        }
    ];

    public void Draw(IViewFrame frame)
    {
        frame.DrawFaces(new FacePass());
        // The material itself, but darker than any light would make it, so that nobody takes a cut face for a surface.
        frame.StyleSection(new SectionStyle(new Vector4(0, 0, 0, 1), new Vector4(0, 0, 0, 1), 0.5f, 0, 0.8f));
    }
}

/// <summary>What <see cref="ViewLooks.Plain" /> is. The scan for modules does not find it, because it is no look that somebody could choose.</summary>
internal static class PlainLook
{
    public static void Draw(IViewFrame frame)
    {
        frame.DrawFaces(new FacePass());
        frame.DrawGround();
        frame.DrawLines(new LinePass { Opacity = frame.IsInside ? 0.8f : 0.32f, Fading = frame.IsInside ? null : LineFading.Usual });
    }
}
