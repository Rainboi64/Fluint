//
// MaterialsLook.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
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
            vec3 light = has_sky ? sky(way, 0.0) + sun_color * 40.0 * disc * smoothstep(-0.002, 0.002, way.y) : to_light(theme_pane);
            if (!has_mist) {
                return light;
            }
            vec2 lit = texture(input0, place).xz;
            // Somebody who stands above the mist sees it end at the horizon. It does not end there like a table, some of it is always higher.
            vec3 far = normalize(vec3(way.x, min(way.y, -0.001), way.z));
            float above = (1.0 - exp(-u_mist.x * u_mist.z * 20.0)) * exp(-max(way.y, 0.0) * 14.0);
            light = mix(light, through_mist(light, u_eye.xyz, u_eye.xyz + far * 60000.0, lit), way.y > 0.0 ? above : 0.0);
            return through_mist(light, u_eye.xyz, u_eye.xyz + way * 60000.0, lit);
        }

        """;

    private const string Asked = "vec2 seen_sky = sky_seen(point, normal, reflect(frame_flat ? u_forward.xyz : normalize(point - u_eye.xyz), bent_normal), 0.0);\n"
                                 + "Shade shade = Shade(1.0, sunlight(point, normal), seen_sky.x, seen_sky.y);\n";

    /// <summary>What a pass without a shader of its own does. Glass comes last, over everything that is behind it.</summary>
    internal static readonly IReadOnlyList<FacePass> Faces = Of("to_screen");

    /// <summary>The same as amounts of light. Pressed together, or one sample in the sun would outshine the three beside it in the shade, and the edge would have steps.</summary>
    internal static readonly IReadOnlyList<FacePass> Lit = Of("pressed");

    /// <summary>The same with <see cref="LitAsFound" /> and rays of the sun in the mist, from the third input.</summary>
    internal static readonly IReadOnlyList<FacePass> LitInMist;

    static MaterialsLook()
    {
        LitInMist = Of("pressed", Found, "on_surface(input2, depth).xy");
    }

    private const string Found = "vec3 found = on_surface(input0, depth);\nShade shade = Shade(found.x, sunlit(input1, point, normal, depth), found.y, found.z);\n";

    /// <summary>The same with what was found out before: the first input says how open each place is, the second how much of the sun reaches it.</summary>
    internal static readonly IReadOnlyList<FacePass> LitAsFound = Of("pressed", Found);

    /// <summary>The same with the light that goes from wall to wall, from the third input.</summary>
    internal static readonly IReadOnlyList<FacePass> LitFromWalls = Of("pressed", Found + "from_walls = walls_beside(input2, point, normal, depth);\nfrom_walls.a *= u_sky.y;\n");

    private static IReadOnlyList<FacePass> Of(string shown, string shade = Asked, string rays = "vec2(0.5)") =>
    [
        new()
        {
            Name = "materials", Which = LookFaces.Solid, WithImages = true, WithLight = true,
            Shader = shade + Reflect + $$"""
                                       vec3 light = seen.scattered + seen.mirrored + base * glow;
                                       if (has_mist && !frame_flat) {
                                           light = through_mist(light, u_eye.xyz, point, {{rays}});
                                       }
                                       out_color = vec4({{shown}}(light), 1.0);
                                       """
        },
        new()
        {
            Name = "materials to look through", Which = LookFaces.SeeThrough, WithImages = true, WithLight = true, Test = LookDepth.InFront, Blend = LookBlend.Over,
            Shader = Asked + Reflect + $$"""
                               float through = transparency * (1.0 - seen.share);
                               vec3 light = (seen.scattered + base * glow) * (1.0 - transparency) + seen.mirrored;
                               // What is behind the glass has its mist already, and loses in the glass what is of the mist before it.
                               if (has_mist && !frame_flat) {
                                   light = light * exp(-mist_between(u_eye.xyz, point)) + through_mist(vec3(0.0), u_eye.xyz, point, {{rays}}) * (1.0 - through);
                               }
                               out_color = vec4({{shown}}(light), 1.0 - through);
                               """
        }
    ];

    public void Draw(IViewFrame frame)
    {
        var light = frame.SmoothTarget("light", Format.R16G16B16A16Float);
        var (sky, mist) = (frame.Lighting.Sky, frame.Lighting.Mist);
        // The sky belongs to the level. Over a group that somebody is inside of there is none, and no plan has one.
        var hasBehind = (sky != null || mist != null) && frame is { IsInside: false, View.IsFlat: false };
        if (frame.Quality == PictureQuality.Quick)
        {
            DrawBehind(null);
            frame.DrawFaces(new FacePass { Into = [light] });
        }
        else
        {
            var surfaces = frame.Target("surfaces", Format.R32G32B32A32Float);
            frame.DrawFaces(new FacePass { Name = "surfaces", Which = LookFaces.Solid, Into = [surfaces], Shader = "out_color = surface();" });
            var rays = mist != null && !frame.View.IsFlat ? frame.LitMistOf(surfaces) : null;
            var walls = rays == null ? frame.LightAroundOf(surfaces) : null;
            var (open, sun) = (frame.OpennessOf(surfaces, walls), frame.SunlitOf(surfaces));
            DrawBehind(rays);
            frame.DrawFaces(new FacePass { Into = [light], Inputs = (rays ?? walls) is { } third ? [open, sun, third] : [open, sun] });
        }

        ILookTarget whole = light, covered = light;
        if (frame is { Quality: not PictureQuality.Quick, IsInside: false })
        {
            // Every round counts as much as each of those before it. How much of a pixel is covered is kept beside the light, because what is not covered shows
            // what is behind the picture.
            var rounds = frame.Quality == PictureQuality.Best ? 64 : 16;
            frame.Refine(rounds);
            (whole, covered) = (frame.Kept("light so far"), frame.Kept("covered so far"));
            frame.DrawScreen(new ScreenPass
            {
                Name = "light of all rounds", Into = [whole, covered], Inputs = [light], Blend = LookBlend.Mix, Values = [new Vector4(rounds, 0, 0, 0)],
                Shader = """
                         vec4 all = texelFetch(input0, ivec2(pixel), 0);
                         float part = 1.0 / min(frame_round + 1.0, values[0].x);
                         out_color = vec4(all.rgb, part);
                         out_color1 = vec4(0.0, 0.0, all.a, part);
                         """
            });
        }

        // Without a sky nothing is brighter or darker than somebody has made it. With one the picture is as bright as an eye would have it, unless somebody has
        // said something else.
        var brightness = frame.Exposure == null && sky != null && !frame.IsInside ? Brightness(frame, whole) : null;
        frame.DrawScreen(new ScreenPass
        {
            Name = "from light to the screen", Inputs = brightness == null ? [whole, covered] : [whole, covered, brightness], Blend = LookBlend.Mix,
            Values = [new Vector4(MathF.Pow(2, frame.Exposure ?? 0), 0, 0, 0)],
            Shader = $$"""
                     vec3 all = texelFetch(input0, ivec2(pixel), 0).rgb;
                     float cover = texelFetch(input1, ivec2(pixel), 0).{{(whole == light ? "a" : "b")}};
                     if (cover <= 0.0) {
                         discard;
                     }
                     out_color = vec4(with_grain(to_screen(released(all / cover) * {{(brightness == null ? "values[0].x" : "texelFetch(input2, ivec2(0), 0).x")}})), cover);
                     """
        });
        // The material itself, but darker than any light would make it, so that nobody takes a cut face for a surface.
        frame.StyleSection(new SectionStyle(new Vector4(0, 0, 0, 1), new Vector4(0, 0, 0, 1), 0.5f, 0, 0.8f));
        return;

        void DrawBehind(ILookTarget? rays)
        {
            if (hasBehind)
            {
                frame.DrawScreen(new ScreenPass
                {
                    Name = "what is behind the level", Into = [light], WithLight = true, Inputs = rays == null ? [] : [rays], Functions = rays == null ? Behind.Replace("texture(input0, place).xz", "vec2(0.5)") : Behind,
                    Shader = "out_color = vec4(pressed(behind()), 1.0);"
                });
            }
        }
    }

    /// <summary>A single pixel that says how bright to make the picture. Darkness is made lighter, but it stays darker than light, as for an eye that has got used to it.</summary>
    private static ILookTarget Brightness(IViewFrame frame, ILookTarget light)
    {
        var (small, one) = (frame.Target("light of a part", Format.R16G16B16A16Float, 1 / 32f), frame.Target("brightness", Format.R16G16B16A16Float, 1e-6f));
        frame.DrawScreen(new ScreenPass
        {
            Name = "light of parts", Into = [small], Inputs = [light],
            Shader = """
                     float all = 0.0;
                     for (int i = 0; i < 16; i++) {
                         vec2 at = (floor(pixel) + (vec2(float(i & 3), float(i >> 2)) + 0.5) / 4.0) / u_target.xy;
                         all += log2(max(dot(released(texture(input0, at).rgb), vec3(0.2126, 0.7152, 0.0722)), 0.0005));
                     }
                     out_color = vec4(all / 16.0, 0.0, 0.0, 1.0);
                     """
        });
        frame.DrawScreen(new ScreenPass
        {
            Name = "brightness", Into = [one], Inputs = [small],
            Shader = """
                     ivec2 size = textureSize(input0, 0);
                     vec2 all = vec2(0.0);
                     for (int y = 0; y < size.y; y++) {
                         for (int x = 0; x < size.x; x++) {
                             // The middle counts more than the border.
                             vec2 away = (vec2(float(x), float(y)) + 0.5) / vec2(size) * 2.0 - 1.0;
                             all += vec2(texelFetch(input0, ivec2(x, y), 0).x, 1.0) * (1.0 - 0.35 * dot(away, away));
                         }
                     }
                     float usual = exp2(all.x / all.y);
                     out_color = vec4(clamp(pow(0.22 / usual, 0.65), 0.4, 12.0), 0.0, 0.0, 1.0);
                     """
        });
        return one;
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
