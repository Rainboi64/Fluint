//
// ILevelViewRenderer.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels;

/// <summary>Where a picture is taken from.</summary>
public enum LevelView
{
    /// <summary>From above, north at the top: a map. Right is east (+X), down is south (+Z).</summary>
    Top,

    /// <summary>From the south, looking north. Right is east (+X), up is +Y.</summary>
    Front,

    /// <summary>From the west, looking east. Right is south (+Z), up is +Y.</summary>
    Side,

    /// <summary>A shaded 3D view, by default from above the south-east corner.</summary>
    Perspective
}

/// <summary>What to draw and how.</summary>
public sealed record LevelViewOptions
{
    public LevelView View
    {
        get;
        init;
    } = LevelView.Perspective;

    /// <summary>In pixels, 64 to 4096.</summary>
    public int Width
    {
        get;
        init;
    } = 1024;

    /// <summary>In pixels, 64 to 4096.</summary>
    public int Height
    {
        get;
        init;
    } = 1024;

    /// <summary>The part of the world to fit into the picture. The whole level when null.</summary>
    public LevelBounds? Focus
    {
        get;
        init;
    }

    /// <summary>
    ///     Cuts the level open: everything on the viewer's side of this coordinate is left out and the cut is drawn
    ///     dark. It is a height (Y) in the top and 3D view, a Z in the front view and an X in the side view. A top
    ///     view with 1.2 is a floor plan.
    /// </summary>
    public float? Section
    {
        get;
        init;
    }

    /// <summary>Which names to write into the picture.</summary>
    public LevelLabels Labels
    {
        get;
        init;
    } = LevelLabels.Outermost;

    /// <summary>For the 3D view: where the camera is and what it looks at. Chosen to fit when null.</summary>
    public Vector3? CameraPosition
    {
        get;
        init;
    }

    public Vector3? CameraTarget
    {
        get;
        init;
    }

    /// <summary>For the 3D view: the vertical angle of view in degrees.</summary>
    public float FieldOfView
    {
        get;
        init;
    } = 50;
}

public enum LevelLabels
{
    None,

    /// <summary>One name per group, and those of objects that are in no group.</summary>
    Outermost,

    /// <summary>The name of every object.</summary>
    All
}

/// <summary>A picture.</summary>
/// <param name="Width">In pixels.</param>
/// <param name="Height">In pixels.</param>
/// <param name="Pixels">Red, green, blue and alpha of every pixel, top row first.</param>
/// <param name="Notes">What could not be shown, for example names there was no room for.</param>
public sealed record LevelImage(int Width, int Height, byte[] Pixels, IReadOnlyList<string> Notes);

/// <summary>
///     Draws a document without a window or graphics card, so that an agent or a test can look at it. The same
///     document and options always give the same picture. Stateless.
/// </summary>
[Initialization(InitializationMethod.Singleton)]
public interface ILevelViewRenderer : IModule
{
    /// <exception cref="LevelEditException">The options make no sense, for example a size of 0.</exception>
    LevelImage Render(LevelDocument document, LevelViewOptions options);

    /// <summary>The picture as the contents of a PNG file.</summary>
    byte[] ToPng(LevelImage image);
}
