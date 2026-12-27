//
// MapState.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels.Map;

/// <summary>What the gizmo in the 3D view does with the selection.</summary>
public enum MapGizmo
{
    Move,
    Rotate,
    Resize
}

/// <summary>What a view of the map editor is, apart from its camera, which belongs to the level.</summary>
/// <param name="Direction">Where it looks from.</param>
/// <param name="Look">How it draws the level, or null for what is usual for this direction.</param>
/// <param name="Section">Where it cuts the level open, or null when it shows all of it.</param>
/// <param name="ShowsHidden">Whether a look that draws lines also shows, dashed, those that are behind something. See <see cref="IViewFrame.ShowsHidden" />.</param>
public sealed record MapViewInfo(LevelView Direction, string? Look = null, ViewSection? Section = null, bool ShowsHidden = false);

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

/// <summary>A view goes along with something that moves while the level runs, and the keyboard may belong to that.</summary>
/// <param name="Document">The level.</param>
/// <param name="What">An object, any part of a machine, or what a script has made.</param>
/// <param name="View">The <see cref="MapView.Id" />.</param>
/// <param name="TakesKeys">Whether the keys that the person holds act on it and not on the editor.</param>
public sealed record MapFollow(LevelDocument Document, MotionId What, string View, bool TakesKeys)
{
    /// <summary>Where the camera was before. Null until the editor has begun, which it does when the level runs.</summary>
    public LevelCamera? Before
    {
        get;
        init;
    }

    /// <summary>How the person walked through the view before, which goes on afterwards.</summary>
    public MapWalk? Walk
    {
        get;
        init;
    }

    /// <summary>Whether somebody drives it now. Marks of the selection and handles would only be in the way.</summary>
    public bool Drives => TakesKeys && !IsOver && Before != null;

    /// <summary>The person has ended it. It is only still here to put the camera back when the level stops.</summary>
    public bool IsOver
    {
        get;
        init;
    }

    /// <summary>Where the camera was left when it ended. Whoever has moved it since then wants it where it is.</summary>
    public LevelCamera? Left
    {
        get;
        init;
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

    /// <summary>
    ///     The views that are open, by their <see cref="MapView.Id" />, also those behind another tab. The same direction can be there several
    ///     times.
    /// </summary>
    /// <remarks>
    ///     This is what the layout of the person says, see <see cref="MapViews" />. The editor writes it here on every frame, so to change
    ///     it, change the layout. Without a layout there are four views.
    /// </remarks>
    public Dictionary<string, MapViewInfo> Views
    {
        get;
    } = MapViews.Usual();

    /// <summary>The view that keyboard commands such as the arrow keys refer to: the last one the mouse was in.</summary>
    public string ActiveView
    {
        get;
        set
        {
            field = value;
            if (_used.Count == 0 || _used[^1] != value)
            {
                _used.Remove(value);
                _used.Add(value);
            }
        }
    } = "1";

    // The views in which the mouse was, the last one at the end.
    private readonly List<string> _used = [];

    /// <summary>Which way a view looks. The top for one that is not open.</summary>
    public LevelView DirectionOf(string view)
    {
        return Views.TryGetValue(view, out var info) ? info.Direction : LevelView.Top;
    }

    /// <summary>
    ///     The view that somebody means who has written an id or a direction. Of several with the same direction it is the one that was used
    ///     last, and before any was used the first one on the screen.
    /// </summary>
    /// <returns>The id, or null when no such view is open.</returns>
    public string? FindView(string name)
    {
        if (Views.ContainsKey(name))
        {
            return name;
        }

        if (!LevelViews.TryParse(name, out var direction))
        {
            return null;
        }

        string? found = null;
        var best = (-2, false); // Below one that was never used and is behind another tab.
        foreach (var (id, view) in Views)
        {
            if (view.Direction == direction && (_used.IndexOf(id), Panes.ContainsKey(id)) is var rank && rank.CompareTo(best) > 0)
            {
                (found, best) = (id, rank);
            }
        }

        return found;
    }

    /// <summary>The <see cref="IMapTool.Id" /> of the active tool. In Edit mode it waits, and <see cref="ElementTool" /> is active.</summary>
    public string Tool
    {
        get;
        set;
    } = "select";

    /// <summary>Which tool of each <see cref="ToolGroup" /> was used last, by the id of the group.</summary>
    public Dictionary<string, string> LastTools
    {
        get;
    } = [];

    /// <summary>The object that the tool should begin with, as if it had been pointed at. Whoever chooses the tool writes it, and the tool takes it away.</summary>
    public StableId BeginWith
    {
        get;
        set;
    }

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

    /// <summary>What is wrong with looks that could not be drawn, by their name. Written by the editor.</summary>
    public Dictionary<string, string> LookProblems
    {
        get;
    } = [];

    /// <summary>The session of the person in the level that the views show. Written by the editor.</summary>
    public LevelSession? Seen
    {
        get;
        set;
    }

    /// <summary>The person has chosen a look for a view, so the one that the level came with is over.</summary>
    public void ForgetLookOfLevel(string view)
    {
        if (Seen != null && DirectionOf(view) == LevelView.Perspective)
        {
            Seen.Look = null;
        }
    }

    /// <summary>The name of the look that a view should have. A view shows the materials when there is no such look, or when it does not work.</summary>
    public string LookOf(string view)
    {
        if (Seen?.Look is { } look && DirectionOf(view) == LevelView.Perspective)
        {
            return look;
        }

        return Views.GetValueOrDefault(view)?.Look ?? ViewLooks.DefaultOf(DirectionOf(view));
    }

    public MapGizmo Gizmo
    {
        get;
        set;
    }

    /// <summary>Whether tools catch corners, edges and the like of what is there, see <see cref="IMapContext.Catch" />. The grid is another matter, see <see cref="LevelGrid.Snap" />.</summary>
    public bool CatchesObjects
    {
        get;
        set;
    } = true;

    /// <summary>Whether guides are to be seen. Those that are not do not catch the mouse either. See <see cref="Measuring.Guide" />.</summary>
    public bool ShowsGuides
    {
        get;
        set;
    } = true;

    /// <summary>Whether dimensions are to be seen. See <see cref="Measuring.Dimension" />.</summary>
    public bool ShowsDimensions
    {
        get;
        set;
    } = true;

    /// <summary>In metres per second, for flying through the 3D view.</summary>
    public float FlySpeed
    {
        get;
        set;
    } = 8;

    /// <summary>
    ///     The 3D views that somebody walks through, by their id, and how. The keys for moving belong to the walking there. To begin or end it, write
    ///     here; the editor follows, and where the camera is stays as it is.
    /// </summary>
    public Dictionary<string, MapWalk> Walks
    {
        get;
    } = [];

    /// <summary>What a view goes along with while the level runs, or null. To begin it use <see cref="GoAlong" />, to end it set <see cref="MapFollow.IsOver" />; the editor follows.</summary>
    public MapFollow? Follow
    {
        get;
        set;
    }

    /// <summary>Lets a view go along with something from now on. When the level stops, it is where it was before.</summary>
    /// <param name="document">The level.</param>
    /// <param name="what">What to go along with.</param>
    /// <param name="view">The <see cref="MapView.Id" />.</param>
    /// <param name="takesKeys">Whether the keyboard of the person belongs to it, see <see cref="Machines.ILevelKeys" />.</param>
    public void GoAlong(LevelDocument document, MotionId what, string view, bool takesKeys)
    {
        // From one thing to the next: the way back is still that from the first one, unless the person has looked for another place since then.
        var before = Follow is { } last && last.Document == document && last.View == view
                                        && (!last.IsOver || last.Left == SessionIn(document).Cameras.GetValueOrDefault(view)) ? last : null;
        Follow = new MapFollow(document, what, view, takesKeys) { Before = before?.Before, Walk = before?.Walk };
    }

    /// <summary>How large the person is on foot.</summary>
    public MapWalker Walker
    {
        get;
        set;
    } = new();

    /// <summary>On foot, in metres per second. In the air it is <see cref="FlySpeed" />.</summary>
    public float WalkSpeed
    {
        get;
        set;
    } = 4;

    /// <summary>Whether the last movement of a view came from a touchpad and not from a mouse. Then the pointer stays free while walking.</summary>
    public bool IsOnTouchpad
    {
        get;
        set;
    }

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
    public Dictionary<string, MapPane> Panes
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

    /// <summary>What the views show of the air while the level runs.</summary>
    public AirMarks Air
    {
        get;
        set;
    }

    /// <summary>How the others who work in the level are shown.</summary>
    public MapOthers Others
    {
        get;
    } = new();

    /// <summary>
    ///     A level that the editor shows for a while instead of <see cref="LevelWorkspace.Current" />, to show or try something in. It is not among the open levels: nobody saves it, no
    ///     command and nobody else works in it, and everything that is about the level of the person still is. Null most of the time. See <see cref="Enter" />.
    /// </summary>
    public LevelDocument? Stage
    {
        get;
        private set;
    }

    // How everything was before the stage.
    private Setup? _before;

    /// <summary>Shows a stage, or another one when there is one already, with everything set up as in the beginning: no tool in the hand, the usual shape, nobody walks.</summary>
    /// <param name="stage">Best a <see cref="LevelDocument.Copy" />: nothing in it can then change a file.</param>
    public void Enter(LevelDocument stage)
    {
        ArgumentNullException.ThrowIfNull(stage);
        _before ??= new Setup(Tool, ElementTool, ElementKind, Shape, new(ShapeOptions), new(LastTools), new(Walks), Material, Brush, Gizmo, PendingBlock, LastBlock, CatchesObjects, ShowsGuides, ShowsDimensions,
            ActiveView);
        Stage = stage;
        Use(new Setup("select", "pick", default, "create_box", [], [], [], "", new Brush(), default, null, new LevelBounds(Vector3.Zero, Vector3.One), true, true, true, ActiveView));
    }

    /// <summary>Shows the current level again. Everything is set up as it was before <see cref="Enter" />.</summary>
    public void LeaveStage()
    {
        if (_before is { } before)
        {
            (Stage, _before) = (null, null);
            Use(before);
        }
    }

    private void Use(Setup setup)
    {
        (Tool, ElementTool, ElementKind, Shape, Material, Brush, Gizmo) = (setup.Tool, setup.ElementTool, setup.ElementKind, setup.Shape, setup.Material, setup.Brush, setup.Gizmo);
        (PendingBlock, LastBlock, CatchesObjects, ShowsGuides, ShowsDimensions) = (setup.PendingBlock, setup.LastBlock, setup.CatchesObjects, setup.ShowsGuides, setup.ShowsDimensions);
        ActiveView = setup.ActiveView;
        Fill(ShapeOptions, setup.ShapeOptions);
        Fill(LastTools, setup.LastTools);
        Fill(Walks, setup.Walks);

        static void Fill<T>(Dictionary<string, T> into, Dictionary<string, T> from)
        {
            into.Clear();
            foreach (var (name, value) in from)
            {
                into[name] = value;
            }
        }
    }

    private sealed record Setup(string Tool, string ElementTool, ElementKind ElementKind, string Shape, Dictionary<string, PropertyMap> ShapeOptions, Dictionary<string, string> LastTools,
        Dictionary<string, MapWalk> Walks, string Material, Brush Brush, MapGizmo Gizmo, LevelBounds? PendingBlock, LevelBounds LastBlock, bool CatchesObjects, bool ShowsGuides, bool ShowsDimensions, string ActiveView);

    /// <summary>The session of the person at the screen in a level.</summary>
    public LevelSession SessionIn(LevelDocument document)
    {
        return LevelWorkspace.SessionFor(document, User, LevelUserKind.Person);
    }
}
