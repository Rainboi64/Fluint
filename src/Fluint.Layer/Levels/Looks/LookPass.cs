//
// LookPass.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels.Looks;

/// <summary>How new colours come together with those that are there.</summary>
public enum LookBlend
{
    /// <summary>They replace them.</summary>
    Replace,

    /// <summary>They are laid over them, as strong as their alpha says.</summary>
    Mix,

    /// <summary>Of each channel the larger number stays. Two lines at the same place are then no stronger than one.</summary>
    Most,

    /// <summary>They are added.</summary>
    Add,

    /// <summary>They are added to what is left when it is weakened as much as their alpha says. For glass: it can mirror and be looked through at once.</summary>
    Over
}

/// <summary>What the depth buffer does with a pass.</summary>
public enum LookDepth
{
    /// <summary>Only what is in front is drawn, and hides what comes later.</summary>
    Solid,

    /// <summary>Only what is in front is drawn.</summary>
    InFront,

    /// <summary>Only what is behind something is drawn.</summary>
    Behind,

    /// <summary>Everything is drawn.</summary>
    Any,

    /// <summary>Everything but what is well behind something. For a pass whose shader decides by itself what can be seen, so that it is not asked about all that is hidden anyway.</summary>
    Near
}

/// <summary>Which faces of the level a pass draws.</summary>
public enum LookFaces
{
    All,

    /// <summary>Those that cannot be looked through.</summary>
    Solid,

    /// <summary>Those whose material has a transparency. Nothing is done when the level has none. They come in no particular order.</summary>
    SeeThrough
}

/// <summary>What all passes of a look have in common.</summary>
/// <remarks>
///     <para>
///         <see cref="Shader" /> is the inside of a function in the GLSL that Fluint uses everywhere. It sets <c>out_color</c>, and with more
///         than one target <c>out_color1</c> to <c>out_color3</c>. It runs on every backend. It can use:
///     </para>
///     <list type="table">
///         <item><term><c>vec2 pixel</c></term><description>Where it is, in pixels of the target. The middle of the first pixel is 0.5.</description></item>
///         <item><term><c>input0</c> to <c>input7</c></term><description>The <see cref="Inputs" />, for <c>texture(input0, place)</c> with a <c>place</c> from 0 to 1, or <c>texelFetch</c>.</description></item>
///         <item><term><c>vec2 place</c></term><description><c>pixel</c> as such a place.</description></item>
///         <item><term><c>values[0]</c> to <c>values[7]</c></term><description>The <see cref="Values" />.</description></item>
///         <item><term><c>UP</c></term><description>1 where the first row of a picture is at the bottom, -1 where it is at the top. For something that moves up and down in <c>place</c> only.</description></item>
///         <item><term><c>frame_size, frame_scale, frame_time</c></term><description>Pixels of the view, pixels per point, seconds.</description></item>
///         <item><term><c>frame_round</c></term><description>See <see cref="IViewFrame.Round" />.</description></item>
///         <item><term><c>frame_flat</c></term><description>Whether it is a flat view.</description></item>
///         <item><term><c>frame_near, frame_far</c></term><description>The depths between which the level is.</description></item>
///         <item><term><c>theme_pane, theme_wire, theme_surface, theme_text, theme_accent</c></term><description>Colours of the theme.</description></item>
///         <item><term><c>float light(vec3 normal)</c></term><description>How bright the 3D view makes a face that looks there.</description></item>
///         <item><term><c>float metres(float depth)</c></term><description>How many metres one pixel is at that depth.</description></item>
///         <item><term><c>vec3 world(vec2 pixel, float depth)</c></term><description>The point of the level at a pixel.</description></item>
///         <item><term><c>float depth_of(vec3 point)</c></term><description>How far away a point is.</description></item>
///         <item><term><c>Surface surface_at(input0, ivec2 pixel)</c></term><description>What <c>surface()</c> of a face pass has written: <c>depth, normal, part, whole</c> and <c>point</c>, the point of the level. Where nothing is the depth is <c>nothing</c>.</description></item>
///         <item><term><c>vec3 to_light(vec3 color)</c></term><description>A colour of the screen as an amount of light.</description></item>
///         <item><term><c>vec3 to_screen(vec3 light)</c></term><description>The way back. What is brighter than the screen is pressed together and goes softly over into white, without another hue.</description></item>
///         <item><term><c>vec3 pressed(vec3 light), released(vec3 light)</c></term><description>Light between 0 and 1, and the way back. Write it like that into a <see cref="IViewFrame.SmoothTarget" /> or a <see cref="IViewFrame.Kept" />, or the edges of bright things have steps.</description></item>
///         <item><term><c>vec3 with_grain(vec3 color)</c></term><description>A colour of the screen, half a step brighter or darker in each pixel. For the last pass: soft light then has no bands.</description></item>
///         <item><term><c>float on_surface(input0, float depth)</c></term><description>What <see cref="IViewFrame.OpennessOf" /> has found for this pixel, on what is at that depth.</description></item>
///         <item><term><c>float noise(vec3 at)</c></term><description>Soft noise from -1 to 1 that changes over a distance of about 1.</description></item>
///     </list>
///     <para>And when <see cref="WithLight" /> is set, the light of the level itself. All of it counts in amounts of light, not in the numbers of a screen:</para>
///     <list type="table">
///         <item><term><c>vec3 to_sun, sun_color</c></term><description>The direction to the sun, and its light.</description></item>
///         <item><term><c>float sunlight(vec3 point, vec3 normal)</c></term><description>How much of the sun arrives at a face, from 0 in the shadow to 1. Only shadows, not the slant.</description></item>
///         <item><term><c>float sunlit(input0, vec3 point, vec3 normal, float depth)</c></term><description>The same with soft edges, from what <see cref="IViewFrame.SunlitOf" /> has found.</description></item>
///         <item><term><c>vec3 surroundings(vec3 direction, float softness)</c></term><description>The grey light from all around, 0 as in a mirror, 1 as on plaster.</description></item>
///         <item><term><c>vec3 mirrored_surroundings(vec3 direction, float roughness)</c></term><description>The same for what a face mirrors: there are white panels in it, as around a product that is photographed.</description></item>
///         <item><term><c>Reflected reflect_light(vec3 color, float roughness, float metalness, vec3 point, vec3 normal, vec3 face, float open, float sunny)</c></term><description>What a material makes of all this light, that of the sun and of the lamps with their shadows: <c>normal</c> may be bent by bumps, <c>face</c> is the direction of the face itself, and <c>open</c> and <c>sunny</c>, which can be left out, how much of the surroundings can be seen from there and how much of the sun arrives. It gives back <c>scattered</c>, <c>mirrored</c>, and <c>share</c>, how much of the light is mirrored.</description></item>
///     </list>
/// </remarks>
public abstract record LookPass
{
    /// <summary>For messages, and for tools that show what a graphics card does.</summary>
    public string Name
    {
        get;
        init;
    } = "";

    /// <summary>What to calculate for a pixel.</summary>
    public string? Shader
    {
        get;
        init;
    }

    /// <summary>Functions and constants that <see cref="Shader" /> uses.</summary>
    public string Functions
    {
        get;
        init;
    } = "";

    /// <summary>What to draw into. Nothing given means <see cref="IViewFrame.Picture" />. Several must be equally large.</summary>
    public IReadOnlyList<ILookTarget> Into
    {
        get;
        init;
    } = [];

    /// <summary>Targets that the shader reads, eight at most. None of them can be drawn into at the same time.</summary>
    public IReadOnlyList<ILookTarget> Inputs
    {
        get;
        init;
    } = [];

    /// <summary>Numbers for the shader, eight times four at most.</summary>
    public IReadOnlyList<Vector4> Values
    {
        get;
        init;
    } = [];

    public LookBlend Blend
    {
        get;
        init;
    }

    /// <summary>Whether the shader calculates with the sun, its shadows and the lamps of the level. Shadows are only drawn when some pass of the view wants them.</summary>
    public bool WithLight
    {
        get;
        init;
    }
}

/// <summary>Draws all faces of the level that look towards the viewer.</summary>
/// <remarks>
///     Without a <see cref="LookPass.Shader" /> they come into the picture as in the look <see cref="ViewLooks.Materials" />, whatever else is set here.
///     The shader can also use:
///     <list type="table">
///         <item><term><c>vec3 color</c></term><description>That of the material, with <see cref="WithImages" /> that of its image, without light.</description></item>
///         <item><term><c>vec3 normal</c></term><description>Where the face looks to.</description></item>
///         <item><term><c>float depth</c></term><description>How far away this point is, in metres along the direction of the view.</description></item>
///         <item><term><c>float part, whole</c></term><description>Numbers of the block, and of the copy that it is in. Together they are different for any two blocks.</description></item>
///         <item><term><c>vec3 point</c></term><description>The same as a point of the level.</description></item>
///         <item><term><c>float roughness, metalness, glow, transparency</c></term><description>Of the material, see <see cref="Materials.MaterialSurface" />.</description></item>
///         <item><term><c>vec3 bent_normal</c></term><description><c>normal</c>, with <see cref="WithImages" /> as the bumps of the material have it.</description></item>
///         <item><term><c>vec4 surface()</c></term><description>All of these except the colour, for a target with the format <c>R32G32B32A32Float</c>.</description></item>
///     </list>
///     <para>
///         Without a <see cref="LookPass.Shader" /> it draws the materials in the light of the level. Into a target whose format has numbers above 1, such as
///         <c>R16G16B16A16Float</c>, it draws the light itself, <c>pressed</c>, and a later pass makes a picture of it with <c>to_screen(released(...))</c>. With <see cref="IViewFrame.OpennessOf" /> and <see cref="IViewFrame.SunlitOf" /> as its inputs there, corners are darker and shadows have soft edges.
///     </para>
/// </remarks>
public sealed record FacePass : LookPass
{
    public LookFaces Which
    {
        get;
        init;
    }

    /// <summary>Whether <c>color</c> and <c>bent_normal</c> come from the images. It takes a pass per image.</summary>
    public bool WithImages
    {
        get;
        init;
    }

    public LookDepth Test
    {
        get;
        init;
    } = LookDepth.Solid;

    /// <summary>From <see cref="IViewFrame.DepthTarget" />, or null for that of the picture. When the picture is smooth and what is drawn into is not, null means another one, which all such passes share.</summary>
    public ILookTarget? Depth
    {
        get;
        init;
    }
}

/// <summary>Draws all edges of the level, each as wide as it should be on the screen.</summary>
/// <remarks>
///     Without a <see cref="LookPass.Shader" /> they have the colours of the theme and smooth sides. The shader can also use:
///     <list type="table">
///         <item><term><c>vec3 color</c></term><description>The colour of the line.</description></item>
///         <item><term><c>float strength</c></term><description><see cref="Opacity" />, less where the line fades.</description></item>
///         <item><term><c>float side</c></term><description>Pixels from the middle of the line, negative on one side.</description></item>
///         <item><term><c>vec2 on_line</c></term><description>The pixel of the line that is nearest to this one.</description></item>
///         <item><term><c>vec2 across</c></term><description>The direction in which <c>side</c> grows.</description></item>
///         <item><term><c>float cover(float width)</c></term><description>How much of this pixel a line covers that is so many pixels wide. It has round ends, so with <see cref="LookBlend.Most" /> lines meet without a gap or a knot. One that is thinner than a pixel is weaker instead.</description></item>
///         <item><term><c>float depth, vec3 point</c></term><description>Of the edge itself: how far away, and where in the level.</description></item>
///         <item><term><c>float whole</c></term><description>As for faces. 0 for blocks that are in nothing.</description></item>
///         <item><term><c>bool is_seam</c></term><description>Whether it is no edge but a seam, see <see cref="WithSeams" />. It should be thinner and quieter than an edge.</description></item>
///     </list>
/// </remarks>
public sealed record LinePass : LookPass
{
    public LinePass()
    {
        Blend = LookBlend.Mix;
    }

    public float Opacity
    {
        get;
        init;
    } = 1;

    /// <summary>In parts of the usual width. A shader can draw thinner lines than that, not wider ones.</summary>
    public float Width
    {
        get;
        init;
    } = 1;

    /// <summary>
    ///     Whether there is a line where something round ends at a flat face and where a round edge ends at a round corner, as on technical drawings. A look
    ///     without light needs that, or a rounded block is only an outline. The line fades where there is little room to the next one. Of anything else that is round there is only ever the outline.
    /// </summary>
    public bool WithSeams
    {
        get;
        init;
    }

    public LookDepth Test
    {
        get;
        init;
    } = LookDepth.InFront;

    /// <summary>How lines fade that are far away and short on the screen, or null when they do not. Without that a forest is a grey spot, and slow.</summary>
    public LineFading? Fading
    {
        get;
        init;
    }
}

/// <summary>Which lines are too short to be drawn when they are far away. In a flat view that is, when little is large on the screen.</summary>
/// <param name="Gone">Lines that are shorter than that, in points, are not drawn.</param>
/// <param name="Whole">Longer ones are as strong as any other. In between they fade.</param>
public readonly record struct LineFading(float Gone, float Whole)
{
    /// <summary>For lines that only help to see the faces. Of a far house the walls and doors keep theirs, the leaves of a far tree lose them.</summary>
    public static readonly LineFading Usual = new(5, 40);
}

/// <summary>Calculates every pixel of a target, from what other passes have drawn.</summary>
public sealed record ScreenPass : LookPass
{
    /// <summary>
    ///     Whether the shader follows rays through the level. With <see cref="LookPass.WithLight" /> it can then use <c>Hit meet(vec3 from, vec3 way, float far)</c>, the first
    ///     thing on a way with <c>far</c> (below 0 when there is none), <c>normal</c>, <c>color</c> as light, and <c>is_behind</c> when the ray came out of it, and
    ///     <c>bool sees(vec3 from, vec3 to)</c>, whether nothing is in between. <c>vec4 light_on(hit.thing, hit.face, vec3 point, vec3 normal)</c> is the light that comes to a
    ///     point there from all around, and 1 when it is known. A ray costs far more than reading a target: ask few of them, best in a target smaller than the view.
    /// </summary>
    public bool WithSolids
    {
        get;
        init;
    }
}
