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
    Add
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
    Any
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
///         <item><term><c>frame_flat</c></term><description>Whether it is a flat view.</description></item>
///         <item><term><c>frame_near, frame_far</c></term><description>The depths between which the level is.</description></item>
///         <item><term><c>theme_pane, theme_wire, theme_surface, theme_text, theme_accent</c></term><description>Colours of the theme.</description></item>
///         <item><term><c>float light(vec3 normal)</c></term><description>How bright the 3D view makes a face that looks there.</description></item>
///         <item><term><c>float metres(float depth)</c></term><description>How many metres one pixel is at that depth.</description></item>
///         <item><term><c>vec3 world(vec2 pixel, float depth)</c></term><description>The point of the level at a pixel.</description></item>
///         <item><term><c>float depth_of(vec3 point)</c></term><description>How far away a point is.</description></item>
///         <item><term><c>Surface surface_at(input0, ivec2 pixel)</c></term><description>What <c>surface()</c> of a face pass has written: <c>depth, normal, part, whole</c> and <c>point</c>, the point of the level. Where nothing is the depth is <c>nothing</c>.</description></item>
///         <item><term><c>float noise(vec3 at)</c></term><description>Soft noise from -1 to 1 that changes over a distance of about 1.</description></item>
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
}

/// <summary>Draws all faces of the level that look towards the viewer.</summary>
/// <remarks>
///     Without a <see cref="LookPass.Shader" /> they come into the picture with their images and in the light, whatever else is set here.
///     The shader can also use:
///     <list type="table">
///         <item><term><c>vec3 color</c></term><description>That of the material, with <see cref="WithImages" /> that of its image, without light.</description></item>
///         <item><term><c>vec3 normal</c></term><description>Where the face looks to.</description></item>
///         <item><term><c>float depth</c></term><description>How far away this point is, in metres along the direction of the view.</description></item>
///         <item><term><c>float part, whole</c></term><description>Numbers of the block, and of the copy or living thing that it is in. Together they are different for any two blocks.</description></item>
///         <item><term><c>vec4 surface()</c></term><description>All of these except the colour, for a target with the format <c>R32G32B32A32Float</c>.</description></item>
///     </list>
/// </remarks>
public sealed record FacePass : LookPass
{
    /// <summary>Whether <c>color</c> comes from the images. It takes a pass per image.</summary>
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

    /// <summary>From <see cref="IViewFrame.DepthTarget" />, or null for the depth buffer of the picture.</summary>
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
///         <item><term><c>vec2 across</c></term><description>The direction in which <c>side</c> grows.</description></item>
///         <item><term><c>float cover(float width)</c></term><description>How much of this pixel a line covers that is so many pixels wide.</description></item>
///         <item><term><c>float depth, vec3 point</c></term><description>Of the edge itself: how far away, and where in the level.</description></item>
///         <item><term><c>float whole</c></term><description>As for faces. 0 for blocks that are in nothing.</description></item>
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
public sealed record ScreenPass : LookPass;
