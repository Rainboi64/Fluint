//
// MaterialsLook.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using Fluint.Layer.Levels.Looks;

namespace Fluint.Editor.Map.Rendering;

/// <summary>What a level looks like: its materials in its own light. It is here and not with the other looks because a view shows it when its own look is missing or broken.</summary>
/// <remarks>Fluint adds no colour. Without a sun in the level there is a white one, and everything around is grey.</remarks>
[ViewLook(ViewLooks.Materials, "Materials", 10, Description = "What the materials look like in the light of the level: metal mirrors, glass lets through, the sun throws shadows.")]
public sealed class MaterialsLook : IViewLook
{
    private const string Reflect = "vec3 base = to_light(color); Reflected seen = reflect_light(base, roughness, metalness, point, bent_normal, sunlight(point, normal));";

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
        frame.DrawGround();
        frame.DrawLines(new LinePass { Opacity = frame.IsInside ? 0.8f : 0.32f, Fading = frame.IsInside ? null : LineFading.Usual });
    }
}
