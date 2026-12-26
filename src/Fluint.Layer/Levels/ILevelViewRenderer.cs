//
// ILevelViewRenderer.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Threading;

namespace Fluint.Layer.Levels;

/// <summary>Where a picture is taken from.</summary>
public enum LevelView
{
    /// <summary>From above, north at the top: a map. Right is east (+X), down is south (+Z).</summary>
    Top,

    /// <summary>From below, south at the top. Right is east (+X), down is north (-Z).</summary>
    Bottom,

    /// <summary>From the south, looking north. Right is east (+X), up is +Y.</summary>
    Front,

    /// <summary>From the north, looking south. Right is west (-X), up is +Y.</summary>
    Back,

    /// <summary>From the west, looking east. Right is south (+Z), up is +Y.</summary>
    [AlsoNamed("side")]
    Left,

    /// <summary>From the east, looking west. Right is north (-Z), up is +Y.</summary>
    Right,

    /// <summary>A shaded 3D view, by default from above the south-east corner.</summary>
    [AlsoNamed("3d")]
    Perspective
}

/// <summary>What is true for every direction, in one place.</summary>
public static class LevelViews
{
    public static IReadOnlyList<LevelView> All
    {
        get;
    } = Enum.GetValues<LevelView>();

    // Asked for on every frame, so without looking at the enum again.
    private static readonly string[] Names = [.. All.Select(view => view == LevelView.Perspective ? "3d" : view.ToString().ToLowerInvariant())];

    private static readonly Dictionary<string, LevelView> ByName = Named();

    /// <summary>What a direction is called in commands, layouts and messages: <c>top</c>, <c>left</c>, <c>3d</c>.</summary>
    public static string NameOf(LevelView view)
    {
        return Names[(int)view];
    }

    /// <summary>The direction with a name. <c>perspective</c> and <c>side</c>, which <see cref="LevelView.Left" /> was called before, are names too.</summary>
    public static bool TryParse(string? name, out LevelView view)
    {
        view = default;
        return name != null && ByName.TryGetValue(name, out view);
    }

    private static Dictionary<string, LevelView> Named()
    {
        var all = new Dictionary<string, LevelView>(StringComparer.OrdinalIgnoreCase);
        foreach (var view in All)
        {
            foreach (var name in AlsoNamedAttribute.Of(view).Append(view.ToString()).Append(NameOf(view)))
            {
                all[name] = view;
            }
        }

        return all;
    }

    /// <summary>The directions in the world that are to the right and up in the picture, and the one the viewer looks in. For the flat views.</summary>
    public static (Vector3 Right, Vector3 Up, Vector3 Forward) Axes(LevelView view)
    {
        var (x, y, z) = (Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);
        return view switch
        {
            LevelView.Top => (x, -z, -y),
            LevelView.Bottom => (x, z, y),
            LevelView.Front => (x, y, -z),
            LevelView.Back => (-x, y, z),
            LevelView.Left => (z, y, x),
            LevelView.Right => (-z, y, -x),
            _ => throw new ArgumentException("The 3D view looks where its camera looks.", nameof(view))
        };
    }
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
    ///     dark. It is a height (Y) from above, from below and in the 3D view, a Z from the front and the back, and an X from the sides. A top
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

    /// <summary>The same in small pieces, for <see cref="IBackground" />.</summary>
    Steps<byte[]> BeginPng(LevelImage image)
    {
        return new Steps<byte[]>(() => ToPng(image));
    }
}
