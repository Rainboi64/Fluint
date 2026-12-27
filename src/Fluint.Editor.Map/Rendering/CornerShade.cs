//
// CornerShade.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Rendering;

/// <summary>A way to find out how much of the light from all around reaches each place that a view shows.</summary>
internal interface IOpenness
{
    /// <summary>Adds the passes for it.</summary>
    /// <param name="frame">The view.</param>
    /// <param name="surfaces">What <c>surface()</c> has written.</param>
    /// <returns>A target with the part of the light, from 0 to 1, the depth that it belongs to, and how much of the sky a matt face and a mirror there see. It can be smaller than the view.</returns>
    ILookTarget Draw(IViewFrame frame, ILookTarget surfaces, ILookTarget? walls);
}

/// <summary>Corners are darker, and what stands on something touches it.</summary>
/// <remarks>
///     Ground-truth ambient occlusion, from Jimenez, Wu, Pesce and Jarabo, "Practical Real-Time Strategies for Accurate Indirect Occlusion" (2016).
///     Through each place go two planes that contain the way to the viewer. In each of them the picture itself says how high the horizon is on both
///     sides, and how much light comes in between follows exactly. Sixteen pixels beside each other look in other directions, and share what they find
///     with those that are on the same face. A quarter of the pixels is enough for that, because it changes slowly.
/// </remarks>
internal sealed class CornerShade : IOpenness
{
    // How far something can be away, in metres, and still take light away. More would make whole rooms grey.
    private const float Reach = 0.7f;

    private const string Horizons =
        """
        float free_between(float horizon, float lean)
        {
            return 0.25 * (cos(lean) + 2.0 * horizon * sin(lean) - cos(2.0 * horizon - lean));
        }

        """;

    private const string Unknown = "bool has_walls(vec2 at)\n{\nreturn false;\n}\n";

    // Where the light from all around is known, the sky is only needed for what a mirror there shows.
    private const string Known =
        """
        bool has_walls(vec2 at)
        {
            if (u_sky.y < 1.0 || u_sky.z > 0.5) {
                return false;
            }
            ivec2 last = textureSize(input1, 0) - 1;
            ivec2 cell = ivec2(floor(at / vec2(textureSize(input0, 0)) * vec2(last + 1) - 0.5));
            float least = 1.0;
            for (int i = 0; i < 4; i++) {
                least = min(least, texelFetch(input1, clamp(cell + ivec2(i & 1, i >> 1), ivec2(0), last), 0).x);
            }
            return least >= 0.0;
        }

        """;

    public ILookTarget Draw(IViewFrame frame, ILookTarget surfaces, ILookTarget? walls)
    {
        var rough = frame.Target("openness of each pixel", Format.R16G16B16A16Float, 0.5f);
        var even = frame.Target("openness", Format.R16G16B16A16Float, 0.5f);
        frame.DrawScreen(new ScreenPass
        {
            Name = "how open it is", Into = [rough], Inputs = walls == null ? [surfaces] : [surfaces, walls], WithLight = true, Functions = Horizons + (walls == null ? Unknown : Known), Values = [new Vector4(Reach, 0, 0, 0)],
            Shader = """
                     const float half_turn = 3.14159265;
                     const int planes = 2;
                     const int steps = 6;
                     vec2 at = floor(pixel) * 2.0 + 0.5;
                     Surface here = surface_at(input0, ivec2(at));
                     if (here.depth >= nothing) {
                         out_color = vec4(1.0, 0.0, 1.0, 1.0);
                         return;
                     }
                     vec3 to_eye = frame_flat ? -u_forward.xyz : normalize(u_eye.xyz - here.point);
                     float far = min(values[0].x / metres(here.depth), frame_size.y * 0.2);
                     ivec2 cell = ivec2(pixel) & 3;
                     float turned = fract(float((cell.x + cell.y * 2) & 3) * 0.25 + float(cell.y) * 0.0625 + frame_round * 0.61803399);
                     float moved = fract(float((cell.y - cell.x) & 3) * 0.25 + 0.125 + frame_round * 0.41421356);
                     float open = 0.0;
                     for (int i = 0; i < planes; i++) {
                         float angle = (float(i) + turned) * half_turn / float(planes);
                         vec2 way = vec2(cos(angle), sin(angle));
                         vec3 along = u_right.xyz * way.x + u_top.xyz * (way.y * UP);
                         vec3 across = normalize(cross(along, to_eye));
                         vec3 upright = here.normal - across * dot(here.normal, across);
                         float size = max(length(upright), 0.0001);
                         float lean = sign(dot(along - to_eye * dot(along, to_eye), upright)) * acos(clamp(dot(upright, to_eye) / size, -1.0, 1.0));
                         float both = 0.0;
                         for (int side = -1; side <= 1; side += 2) {
                             float lowest = cos(lean + float(side) * half_turn * 0.5);
                             float horizon = lowest;
                             for (int j = 0; j < steps; j++) {
                                 float part = (float(j) + moved) / float(steps);
                                 vec2 there = at + way * float(side) * max(part * part * far, float(j) * 2.0 + 2.0);
                                 if (there.x < 0.0 || there.y < 0.0 || there.x >= frame_size.x || there.y >= frame_size.y) {
                                     break;
                                 }
                                 float depth = texelFetch(input0, ivec2(there), 0).x;
                                 if (depth <= 0.0) {
                                     continue;
                                 }
                                 vec3 to = world(floor(there) + 0.5, depth) - here.point;
                                 float squared = max(dot(to, to), 1e-8);
                                 // What is farther away counts less and less, so nothing begins or ends suddenly.
                                 float counts = clamp(1.0 - squared / (values[0].x * values[0].x), 0.0, 1.0);
                                 horizon = max(horizon, mix(lowest, dot(to, to_eye) / sqrt(squared), counts));
                             }
                             float height = float(side) * acos(clamp(horizon, -1.0, 1.0));
                             height = lean + clamp(height - lean, -half_turn * 0.5, half_turn * 0.5);
                             both += free_between(height, lean);
                         }
                         open += size * both;
                     }
                     int each = has_walls(at) ? 4 : 1;
                     vec2 seen = sky_seen(here.point, here.normal, reflect(-to_eye, here.normal), turned, each == 1 ? 0 : (cell.x + cell.y * 2 + int(frame_round)) & 3, each);
                     out_color = vec4(clamp(open / float(planes), 0.0, 1.0), here.depth, seen);
                     """
        });
        frame.DrawScreen(new ScreenPass
        {
            Name = "openness of a face", Into = [even], Inputs = [rough],
            Shader = """
                     vec4 own = texelFetch(input0, ivec2(pixel), 0);
                     ivec2 last = textureSize(input0, 0) - 1;
                     // How the face goes on to both sides, so that a floor seen from the side is one face too.
                     float left = texelFetch(input0, clamp(ivec2(pixel) - ivec2(1, 0), ivec2(0), last), 0).y - own.y;
                     float right = texelFetch(input0, clamp(ivec2(pixel) + ivec2(1, 0), ivec2(0), last), 0).y - own.y;
                     float below = texelFetch(input0, clamp(ivec2(pixel) - ivec2(0, 1), ivec2(0), last), 0).y - own.y;
                     float above = texelFetch(input0, clamp(ivec2(pixel) + ivec2(0, 1), ivec2(0), last), 0).y - own.y;
                     vec2 slope = vec2(abs(left) < abs(right) ? -left : right, abs(below) < abs(above) ? -below : above);
                     float room = metres(own.y) * 4.0 + own.y * 0.002;
                     vec4 all = vec4(0.0);
                     for (int i = 0; i < 16; i++) {
                         ivec2 away = ivec2(i % 4 - 2, i / 4 - 2);
                         vec4 there = texelFetch(input0, clamp(ivec2(pixel) + away, ivec2(0), last), 0);
                         float weight = there.y > 0.0 ? max(1.0 - abs(there.y - own.y - dot(slope, vec2(away))) / room, 0.0) : 0.0;
                         all += vec4(there.xzw, 1.0) * weight;
                     }
                     vec3 found = all.w > 0.0 ? all.xyz / all.w : own.xzw;
                     out_color = vec4(found.x, own.y, found.yz);
                     """
        });
        return even;
    }
}
