//
// LightAround.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels.Looks;

namespace Fluint.Editor.Map.Rendering;

/// <summary>Finds for each place that a view shows the light that comes to it from all around, from wall to wall.</summary>
internal interface ILightAround
{
    /// <summary>Adds the passes for it.</summary>
    /// <param name="frame">The view.</param>
    /// <param name="surfaces">What <c>surface()</c> has written.</param>
    /// <returns>A target for <c>walls_beside</c>: the light in red, blue and alpha, and in green the depth that it belongs to. Red is below 0 where nothing is known.</returns>
    ILookTarget Draw(IViewFrame frame, ILookTarget surfaces);
}

/// <summary>Reads it from the places on the faces, see <see cref="FaceLight" />. A short ray into the face says which one it is.</summary>
internal sealed class LightAround : ILightAround
{
    public const string Found = "light from walls";

    public ILookTarget Draw(IViewFrame frame, ILookTarget surfaces)
    {
        var found = frame.Target(Found, Format.R16G16B16A16Float, 1 / 3f);
        frame.DrawScreen(new ScreenPass
        {
            Name = "light from walls", Into = [found], Inputs = [surfaces], WithLight = true, WithSolids = true,
            Shader = """
                     // Another one of the pixels that belong to it in every round, so that all of them together are as fine as the picture.
                     vec2 one = vec2(textureSize(input0, 0)) / u_target.xy;
                     vec2 which = frame_round < 0.5 ? vec2(0.5) : fract(vec2(0.75487767, 0.56984029) * frame_round + 0.5);
                     Surface here = surface_at(input0, ivec2((floor(pixel) + which) * one));
                     out_color = vec4(-1.0, 0.0, 0.0, 0.0);
                     if (here.depth >= nothing || u_sky.y <= 0.0) {
                         return;
                     }
                     float room = 0.02 + here.depth * 0.001;
                     Hit hit = meet(here.point + here.normal * room, -here.normal, room * 2.5);
                     vec4 light = hit.far >= 0.0 && !hit.is_behind ? light_on(hit.thing, hit.face, here.point, here.normal) : vec4(0.0);
                     out_color = vec4(light.a > 0.0 ? light.r : -1.0, here.depth, light.gb);
                     """
        });
        return found;
    }
}
