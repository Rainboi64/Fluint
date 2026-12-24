//
// MapState.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using Fluint.Layer.Levels.Looks;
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

/// <summary>Something that was done on the side of the person at the screen by somebody else, such as an agent.</summary>
/// <param name="Session">The person's session in the level it was done in.</param>
/// <param name="Text">For the line at the bottom, with who did it.</param>
/// <param name="Before">The selection to go back to, or null when the newest undo step is what there is to take back.</param>
public sealed record MapNote(LevelSession Session, string Text, LevelSelection? Before);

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

    /// <summary>The view that has the space of all views for a while, or null when they are where the workspace has them.</summary>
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

    /// <summary>The <see cref="IMapTool.Id" /> of the active tool. In Edit mode it waits, and <see cref="ElementTool" /> is active.</summary>
    public string Tool
    {
        get;
        set;
    } = "select";

    /// <summary>The <see cref="IMapTool.Id" /> of the tool that is active in Edit mode.</summary>
    public string ElementTool
    {
        get;
        set;
    } = "pick";

    /// <summary>What Edit mode begins with: what was picked last time.</summary>
    public ElementKind ElementKind
    {
        get;
        set;
    }

    /// <summary>The last thing a command did for the person. The line at the bottom shows each new one, with a button to take it back.</summary>
    public MapNote? Note
    {
        get;
        set;
    }

    /// <summary>What was chosen for how views draw the level: the name of an <see cref="IViewLook" /> by <see cref="MapView.NameOf" />. The others have their default.</summary>
    /// <remarks>The editor keeps it for this person, not in the level.</remarks>
    public Dictionary<string, string> Looks
    {
        get;
    } = [];

    /// <summary>What is wrong with looks that could not be drawn, by their name. Written by the editor.</summary>
    public Dictionary<string, string> LookProblems
    {
        get;
    } = [];

    /// <summary>The name of the look that a view should have. A view shows the materials when there is no such look, or when it does not work.</summary>
    public string LookOf(LevelView view)
    {
        return Looks.GetValueOrDefault(MapView.NameOf(view)) ?? ViewLooks.DefaultOf(view);
    }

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

    /// <summary>What the next stroke of the brush is painted with.</summary>
    public Brush Brush
    {
        get;
        set;
    } = new();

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

    /// <summary>
    ///     Where the person was before they opened a prefab, newest last, for the way back. Some may be closed by now.
    /// </summary>
    public List<LevelDocument> CameFrom
    {
        get;
    } = [];

    /// <summary>How the others who work in the level are shown.</summary>
    public MapOthers Others
    {
        get;
    } = new();

    /// <summary>The session of the person at the screen in a level.</summary>
    public LevelSession SessionIn(LevelDocument document)
    {
        return LevelWorkspace.SessionFor(document, User, LevelUserKind.Person);
    }
}
