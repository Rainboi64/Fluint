//
// IViewFrame.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using Fluint.Layer.Graphics.API;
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
}

/// <summary>Something a pass can draw into, and others read. It belongs to the view.</summary>
public interface ILookTarget
{
    string Name
    {
        get;
    }
}
