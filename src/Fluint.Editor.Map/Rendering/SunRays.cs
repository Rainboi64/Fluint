//
// SunRays.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels.Looks;

namespace Fluint.Editor.Map.Rendering;

/// <summary>A way to find out how much of the mist between the viewer and each place is in the sun.</summary>
internal interface ILitMist
{
    /// <summary>Adds the passes for it.</summary>
    /// <param name="frame">The view.</param>
    /// <param name="surfaces">What <c>surface()</c> has written.</param>
    /// <returns>A target with that part, from 0 to 1, the depth that it belongs to, and how much of the mist sees the sky.</returns>
    ILookTarget Draw(IViewFrame frame, ILookTarget surfaces);
}

/// <summary>Rays of sun through a window or between trees.</summary>
/// <remarks>
///     Along the way to each place the shadows of the sun are asked in some places, more of them where the mist is thick. A sixteenth of the pixels is enough,
///     because light in mist has no edges: pixels beside each other ask in other places and share what they find. How much mist there is needs no steps at all,
///     that is calculated exactly for every pixel (Quílez, "Better Fog", 2010).
/// </remarks>
internal sealed class SunRays : ILitMist
{
    public ILookTarget Draw(IViewFrame frame, ILookTarget surfaces)
    {
        var rough = frame.Target("sun in the mist of each pixel", Format.R16G16B16A16Float, 0.25f);
        var even = frame.Target("sun in the mist", Format.R16G16B16A16Float, 0.25f);
        frame.DrawScreen(new ScreenPass
        {
            Name = "rays of the sun", Into = [rough], Inputs = [surfaces], WithLight = true,
            Shader = """
                     const int steps = 20;
                     vec2 at = floor(pixel) * 4.0 + 1.5;
                     Surface here = surface_at(input0, ivec2(at));
                     bool is_sky = here.depth >= nothing;
                     vec3 way = normalize(world(at, 1.0) - u_eye.xyz);
                     vec3 from = frame_flat ? world(at, 0.0) : u_eye.xyz;
                     way = frame_flat ? u_forward.xyz : way;
                     // Behind three times as far as one can see there is nothing to be seen.
                     float far = min(is_sky ? 1e9 : length(here.point - from), 3.0 / u_mist.x);
                     ivec2 cell = ivec2(pixel) & 3;
                     float moved = fract((float((cell.x + cell.y * 2) & 3) * 4.0 + float(cell.y)) / 16.0 + frame_round * 0.61803399);
                     vec3 all = vec3(0.0);
                     for (int i = 0; i < steps; i++) {
                         float part = (float(i) + moved) / float(steps);
                         vec3 there = from + way * far * part;
                         float weight = mist_at(there.y) * exp(-mist_between(from, there));
                         // One look at the sky from each, every time in another direction.
                         float sees = has_sky && u_sky_form.w > 0.0 ? sees_sky(i & 15, sky_way(i & 15), there, vec3(0.0), vec2(0.0)) : 1.0;
                         all += vec3(is_sunny(there), sees, 1.0) * max(weight, 1e-6);
                     }
                     out_color = vec4(all.x / all.z, is_sky ? 60000.0 : here.depth, all.y / all.z, 1.0);
                     """
        });
        frame.DrawScreen(new ScreenPass
        {
            Name = "rays without grain", Into = [even], Inputs = [rough],
            Shader = """
                     vec4 own = texelFetch(input0, ivec2(pixel), 0);
                     ivec2 last = textureSize(input0, 0) - 1;
                     vec3 all = vec3(0.0);
                     for (int i = 0; i < 16; i++) {
                         vec4 there = texelFetch(input0, clamp(ivec2(pixel) + ivec2(i % 4 - 2, i / 4 - 2), ivec2(0), last), 0);
                         all += vec3(there.xz, 1.0) * max(1.0 - abs(there.y - own.y) / (own.y * 0.3 + 0.1), 0.0);
                     }
                     out_color = vec4(all.z > 0.0 ? all.x / all.z : own.x, own.y, all.z > 0.0 ? all.y / all.z : own.z, 1.0);
                     """
        });
        return even;
    }
}
