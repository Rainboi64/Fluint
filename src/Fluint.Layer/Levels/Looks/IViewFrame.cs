//
// IViewFrame.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels.Lights;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;

namespace Fluint.Layer.Levels.Looks;

/// <summary>One picture of one view, for an <see cref="IViewLook" /> to draw.</summary>
/// <remarks>
///     The passes are carried out in the order in which they are asked for, after the look has returned. Which shapes the view sees, how
///     they come to the graphics card and that thousands of the same are drawn at once is not the business of a look.
/// </remarks>
public interface IViewFrame
{
    /// <summary>The camera, and whether it is one of the flat views.</summary>
    MapView View
    {
        get;
    }

    /// <summary>In pixels.</summary>
    Vector2 Size
    {
        get;
    }

    /// <summary>Pixels per point: 2 on a sharp screen. Something that should look equally thick everywhere is multiplied with it.</summary>
    float Scale
    {
        get;
    }

    /// <summary>Whether this is not the whole level but only the group or block that the person is inside of, drawn over the faded rest. Its lines can be stronger.</summary>
    bool IsInside
    {
        get;
    }

    /// <summary>
    ///     Whether the person wants to see in this view, thin and dashed, also the lines that are behind something. Only looks that draw lines and
    ///     leave those out can do something with it; it is off unless somebody has asked for it.
    /// </summary>
    bool ShowsHidden => false;

    /// <summary>Whether the level is made of so many pieces that drawing all of them once more takes noticeable time. A look can then do with fewer passes over the faces.</summary>
    bool IsCrowded => false;

    /// <summary>The light and the air that the level has.</summary>
    LevelLighting Lighting => LevelLighting.Default;

    /// <summary>How much brighter somebody wants the picture, in steps that are each twice as bright as the one before, or null when nobody has said anything.</summary>
    float? Exposure => null;

    /// <summary>How much this look may ask of the graphics card.</summary>
    PictureQuality Quality => PictureQuality.Balanced;

    /// <summary>
    ///     How often this same picture has been drawn before, see <see cref="Refine" />. The first time it is 0. Shaders have it as <c>frame_round</c>. In each
    ///     round everything is a different part of a pixel beside its place, so edges that are mixed with those of the rounds before become smoother.
    /// </summary>
    int Round => 0;

    /// <summary>
    ///     Asks to draw the picture so many times in all while nothing changes, in one frame after the other. Mix each round with those before in a target from
    ///     <see cref="Kept" />, so that the picture gets better and does not flicker. When it is done the view costs nothing again.
    /// </summary>
    void Refine(int rounds);

    /// <summary>A target like that of <see cref="Target" />, but it keeps from one <see cref="Round" /> to the next what is in it. In round 0 it is empty.</summary>
    ILookTarget Kept(string name, Format format = Format.R16G16B16A16Float);

    /// <summary>Seconds that go on. A view whose look has asked for them is drawn all the time, so only ask when something really moves.</summary>
    float Time
    {
        get;
    }

    /// <summary>What the person will see. It has the colour of the pane in the 3D view and is transparent, with the grid behind it, in a flat one.</summary>
    ILookTarget Picture
    {
        get;
    }

    /// <summary>A colour of the theme.</summary>
    Vector4 ColorOf(ThemeColor color);

    /// <summary>
    ///     A picture of its own, to be drawn into by one pass and read by the next. It is empty, all zeros, at the beginning of every
    ///     <see cref="IViewLook.Draw" />.
    /// </summary>
    /// <param name="name">The same name is the same target.</param>
    /// <param name="format">What it can hold.</param>
    /// <param name="part">How large it is compared to the view: 0.25 is a quarter as wide and as high.</param>
    ILookTarget Target(string name, Format format = Format.R8G8B8A8UNorm, float part = 1);

    /// <summary>
    ///     The same, but the edges of the faces that are drawn into it are smooth: whoever reads it gets the average of several places in every
    ///     pixel. So it is for colours and not for numbers such as depths. Faces drawn into it use the depth buffer of <see cref="Picture" />, which is
    ///     always smooth as well when faces are drawn into it. It cannot be drawn into together with one that is not smooth.
    /// </summary>
    ILookTarget SmoothTarget(string name, Format format = Format.R8G8B8A8UNorm);

    /// <summary>
    ///     How much of the light from all around reaches each place: 1 on an open floor, less in corners and where something stands on something. Give it to a
    ///     <see cref="FacePass" /> without a shader as its first input, or read it in a shader of your own with <c>on_surface(input0, depth)</c>.
    /// </summary>
    /// <param name="surfaces">A target as large as the view in which <c>surface()</c> of a face pass has written.</param>
    /// <param name="walls">What <see cref="LightAroundOf" /> has given, when there is that. Where it is known less has to be asked about the sky, so it is quicker.</param>
    ILookTarget OpennessOf(ILookTarget surfaces, ILookTarget? walls = null);

    /// <summary>
    ///     How much of the sun reaches each place: 0 in the shadow and 1 outside of it, with an edge that is sharp near what throws the shadow and soft far away.
    ///     Give it to a <see cref="FacePass" /> without a shader as its second input, or read it in a face pass with light of your own with <c>sunlit(input0, point, normal, depth)</c>.
    /// </summary>
    /// <param name="surfaces">See <see cref="OpennessOf" />.</param>
    ILookTarget SunlitOf(ILookTarget surfaces);

    /// <summary>
    ///     The light that comes to each place from all around, from wall to wall: that of the sky through windows, and that of sun and lamps by way of other faces. It
    ///     is found little by little while the view stands still. Give it to a <see cref="FacePass" /> without a shader as its third input. Null where nobody follows it:
    ///     in a level that is cut open, and in a crowd of things, where it would take too long. The light of the sky is still there without it.
    /// </summary>
    /// <param name="surfaces">See <see cref="OpennessOf" />.</param>
    ILookTarget? LightAroundOf(ILookTarget surfaces);

    /// <summary>
    ///     How much of the mist between the viewer and each place is in the sun, from 0 to 1. It is what makes rays. Give it to a <see cref="FacePass" /> without a
    ///     shader as its third input, or read it in a shader of your own with <c>on_surface(input0, depth).xy</c> for <c>through_mist</c>. Only ask when the level has mist.
    /// </summary>
    /// <param name="surfaces">See <see cref="OpennessOf" />.</param>
    ILookTarget LitMistOf(ILookTarget surfaces);

    /// <summary>A depth buffer of its own for <see cref="FacePass.Depth" />, as large as the view. That of <see cref="Picture" /> also decides what of the selection is behind something.</summary>
    ILookTarget DepthTarget(string name);

    /// <summary>Makes a target empty again.</summary>
    void Clear(ILookTarget target);

    /// <summary>Draws all faces of the level.</summary>
    void DrawFaces(FacePass pass);

    /// <summary>Draws all edges of the level.</summary>
    void DrawLines(LinePass pass);

    /// <summary>Calculates every pixel of a target.</summary>
    void DrawScreen(ScreenPass pass);

    /// <summary>Draws the grid on the ground of the 3D view now. Otherwise it comes when the look is done. Nothing happens in a flat view and in a finished picture.</summary>
    void DrawGround();

    /// <summary>
    ///     How cut faces look when the view cuts the level open, see <see cref="ViewSection" />. The editor draws them over the picture in every look. A
    ///     look only says something when the usual ones, on the colour of the pane, do not go with it.
    /// </summary>
    void StyleSection(SectionStyle style)
    {
    }
}

/// <summary>What cut faces look like. See <see cref="IViewFrame.StyleSection" />.</summary>
/// <param name="Paper">The colour of a cut face without a material.</param>
/// <param name="Ink">The colour of its outline and of its hatching.</param>
/// <param name="Material">How much of the colour of the material is in it: 0 is only the paper, 1 only the material.</param>
/// <param name="Hatch">How strong the hatching is, which is another one for every material: 0 is none.</param>
/// <param name="Outline">How wide the line around it is, compared with a usual edge.</param>
public readonly record struct SectionStyle(Vector4 Paper, Vector4 Ink, float Material = 0.16f, float Hatch = 0.42f, float Outline = 1.4f);

/// <summary>Something a pass can draw into, and others read. It belongs to the view.</summary>
public interface ILookTarget
{
    string Name
    {
        get;
    }
}
