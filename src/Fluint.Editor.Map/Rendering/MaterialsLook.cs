//
// MaterialsLook.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Input;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Rendering;

/// <summary>What a level looks like: its materials in its own light. It is here and not with the other looks so that there always is one.</summary>
/// <remarks>Fluint adds no colour. Without a sun in the level there is a white one, and everything around is grey.</remarks>
[ViewLook(ViewLooks.Materials, "Render", 10, Letter = Key.R, IsFinished = true, Description = "The finished picture: the materials in the light of the level, without grid and marks. Only what is selected or pointed at is marked in it.")]
public sealed class MaterialsLook : IViewLook
{
    private const string Reflect = "vec3 base = to_light(color); Reflected seen = reflect_light(base, roughness, metalness, point, bent_normal, normal, shade);\n";

    // The sky behind everything, and the sun in it. Its light would be thousands of times that of white paper. It only has to be white.
    private const string Behind =
        """
        vec3 behind()
        {
            vec3 way = normalize(world(pixel, 1.0) - u_eye.xyz);
            float width = max(u_shades.w, 0.001);
            float away = length(cross(way, to_sun)) / width;
            float one = 2.0 * u_top.w / u_size.y / width;
            float disc = dot(way, to_sun) > 0.0 ? 1.0 - smoothstep(1.0 - one, 1.0 + one, away) : 0.0;
            return sky(way, 0.0) + sun_color * 40.0 * disc * smoothstep(-0.002, 0.002, way.y);
        }

        """;

    private const string Asked = "vec2 seen_sky = sky_seen(point, normal, reflect(frame_flat ? u_forward.xyz : normalize(point - u_eye.xyz), bent_normal), 0.0);\n"
                                 + "Shade shade = Shade(1.0, sunlight(point, normal), seen_sky.x, seen_sky.y);\n";

    /// <summary>What a pass without a shader of its own does. Glass comes last, over everything that is behind it.</summary>
    internal static readonly IReadOnlyList<FacePass> Faces = Of("to_screen");

    /// <summary>The same as amounts of light. Pressed together, or one sample in the sun would outshine the three beside it in the shade, and the edge would have steps.</summary>
    internal static readonly IReadOnlyList<FacePass> Lit = Of("pressed");

    /// <summary>The same with what was found out before: the first input says how open each place is, the second how much of the sun reaches it.</summary>
    internal static readonly IReadOnlyList<FacePass> LitAsFound = Of("pressed", "vec3 found = on_surface(input0, depth);\nShade shade = Shade(found.x, sunlit(input1, point, normal, depth), found.y, found.z);\n");

    private static IReadOnlyList<FacePass> Of(string shown, string shade = Asked) =>
    [
        new()
        {
            Name = "materials", Which = LookFaces.Solid, WithImages = true, WithLight = true,
            Shader = shade + Reflect + $"out_color = vec4({shown}(seen.scattered + seen.mirrored + base * glow), 1.0);"
        },
        new()
        {
            Name = "materials to look through", Which = LookFaces.SeeThrough, WithImages = true, WithLight = true, Test = LookDepth.InFront, Blend = LookBlend.Over,
            Shader = Asked + Reflect + $"""
                               float through = transparency * (1.0 - seen.share);
                               out_color = vec4({shown}((seen.scattered + base * glow) * (1.0 - transparency) + seen.mirrored), 1.0 - through);
                               """
        }
    ];

    public void Draw(IViewFrame frame)
    {
        var light = frame.SmoothTarget("light", Format.R16G16B16A16Float);
        if (frame.Quality == PictureQuality.Quick)
        {
            frame.DrawFaces(new FacePass { Into = [light] });
        }
        else
        {
            var surfaces = frame.Target("surfaces", Format.R32G32B32A32Float);
            frame.DrawFaces(new FacePass { Name = "surfaces", Which = LookFaces.Solid, Into = [surfaces], Shader = "out_color = surface();" });
            frame.DrawFaces(new FacePass { Into = [light], Inputs = [frame.OpennessOf(surfaces), frame.SunlitOf(surfaces)] });
        }

        ILookTarget whole = light, covered = light;
        if (frame is { Quality: not PictureQuality.Quick, IsInside: false })
        {
            // Every round counts as much as each of those before it. How much of a pixel is covered is kept beside the light, because what is not covered shows
            // what is behind the picture.
            frame.Refine(frame.Quality == PictureQuality.Best ? 64 : 16);
            (whole, covered) = (frame.Kept("light so far"), frame.Kept("covered so far"));
            frame.DrawScreen(new ScreenPass
            {
                Name = "light of all rounds", Into = [whole, covered], Inputs = [light], Blend = LookBlend.Mix,
                Shader = """
                         vec4 all = texelFetch(input0, ivec2(pixel), 0);
                         float part = 1.0 / (frame_round + 1.0);
                         out_color = vec4(all.rgb, part);
                         out_color1 = vec4(0.0, 0.0, all.a, part);
                         """
            });
        }

        frame.DrawScreen(new ScreenPass
        {
            Name = "from light to the screen", Inputs = [whole, covered], Blend = LookBlend.Mix, WithLight = true, Functions = Behind,
            Shader = $$"""
                     vec3 all = texelFetch(input0, ivec2(pixel), 0).rgb;
                     float cover = texelFetch(input1, ivec2(pixel), 0).{{(whole == light ? "a" : "b")}};
                     if (has_sky && !frame_flat && cover < 1.0) {
                         all += pressed(behind()) * (1.0 - cover);
                         cover = 1.0;
                     }
                     if (cover <= 0.0) {
                         discard;
                     }
                     out_color = vec4(with_grain(to_screen(released(all / cover))), cover);
                     """
        });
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
