//
// MapState.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels.Map;

/// <summary>What the gizmo in the 3D view does with the selection.</summary>
public enum MapGizmo
{
    Move,
    Rotate,
    Resize
}

/// <summary>Where a view was last drawn, in points from the window's top-left corner.</summary>
public readonly record struct MapPane(Vector2 Position, Vector2 Size)
{
    public bool Contains(Vector2 point)
    {
        return point.X >= Position.X && point.Y >= Position.Y
                                     && point.X < Position.X + Size.X && point.Y < Position.Y + Size.Y;
    }
}

/// <summary>
///     How the map editor is set up at this moment: which views are shown, which tool is chosen, what is about to be
///     built.
/// </summary>
/// <remarks>
///     Plain data that the <see cref="LevelWorkspace" /> holds, for two reasons. The editor module can be replaced while
///     the program runs, and the new one finds everything where the old one left it. And a command controls the editor by
///     writing here: the screen reads it again on every frame. Use it from the main thread.
/// </remarks>
public sealed class MapState
{
    /// <summary>Whether a map editor is on screen. Without one, the rest of this has no effect.</summary>
    public bool IsOpen
    {
        get;
        set;
    }

    /// <summary>The person at the screen: the user name of their <see cref="LevelSession" />.</summary>
    public string User
    {
        get;
        set;
    } = Environment.UserName is { Length: > 0 } name ? name : "you";

    /// <summary>The view that fills the whole area, or null when all four are shown.</summary>
    public LevelView? Maximised
    {
        get;
        set;
    }

    /// <summary>The view that keyboard commands such as the arrow keys refer to: the last one the mouse was in.</summary>
    public LevelView ActiveView
    {
        get;
        set;
    } = LevelView.Top;

    /// <summary>How much of the width the left column of views has, 0 to 1.</summary>
    public float SplitX
    {
        get;
        set;
    } = 0.5f;

    /// <summary>How much of the height the upper row of views has, 0 to 1.</summary>
    public float SplitY
    {
        get;
        set;
    } = 0.5f;

    /// <summary>The <see cref="IMapTool.Id" /> of the active tool.</summary>
    public string Tool
    {
        get;
        set;
    } = "select";

    public MapGizmo Gizmo
    {
        get;
        set;
    }

    /// <summary>In metres per second, for flying through the 3D view.</summary>
    public float FlySpeed
    {
        get;
        set;
    } = 8;

    /// <summary>The operation that the block tool builds with, for example <c>create_box</c>.</summary>
    public string Shape
    {
        get;
        set;
    } = "create_box";

    /// <summary>What was chosen for a shape's own parameters, by operation name. Missing ones have their default.</summary>
    public Dictionary<string, PropertyMap> ShapeOptions
    {
        get;
    } = [];

    /// <summary>The material new blocks get. The empty string means none.</summary>
    public string Material
    {
        get;
        set;
    } = "";

    /// <summary>The box that is drawn but not built yet, or null.</summary>
    public LevelBounds? PendingBlock
    {
        get;
        set;
    }

    /// <summary>The last box that was built. The next one is as deep as this one.</summary>
    public LevelBounds LastBlock
    {
        get;
        set;
    } = new(Vector3.Zero, Vector3.One);

    /// <summary>How long the map editor's own part of a frame takes on average, in milliseconds.</summary>
    public double FrameTime
    {
        get;
        set;
    }

    /// <summary>The views that were drawn in the last frame.</summary>
    public Dictionary<LevelView, MapPane> Panes
    {
        get;
    } = [];

    /// <summary>The session of the person at the screen in a level.</summary>
    public LevelSession SessionIn(LevelDocument document)
    {
        return LevelWorkspace.SessionFor(document, User, LevelUserKind.Person);
    }
}
