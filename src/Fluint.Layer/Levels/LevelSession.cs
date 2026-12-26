//
// LevelSession.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json.Serialization;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels;

/// <summary>Who is behind a session. Decides defaults only, never permissions.</summary>
public enum LevelUserKind
{
    Person,
    Console,
    Agent
}

/// <summary>The grid one user works on.</summary>
/// <param name="Size">The distance between grid lines in metres.</param>
/// <param name="Snap">Whether positions this user gives are moved to the nearest grid point.</param>
public readonly record struct LevelGrid(float Size, bool Snap)
{
    /// <summary>A quarter of a metre.</summary>
    public const float DefaultSize = 0.25f;

    public Vector3 SnapPoint(Vector3 point)
    {
        return new Vector3(SnapValue(point.X), SnapValue(point.Y), SnapValue(point.Z));
    }

    public float SnapValue(float value)
    {
        return Size > 0 ? (float)(Math.Round((double)value / Size, MidpointRounding.AwayFromZero) * Size) : value;
    }
}

/// <summary>What one user has selected. Immutable; assign a new one to change it.</summary>
/// <remarks>
///     Edit mode is part of it: whoever selects something else has left it, whichever way they did that. See
///     <see cref="SolidElements" /> for how to enter it and what to do in it.
/// </remarks>
/// <param name="Objects">The selected objects.</param>
/// <param name="Faces">In Edit mode: the picked faces of the only object.</param>
/// <param name="Edges">In Edit mode: the picked edges of the only object.</param>
/// <param name="Vertices">In Edit mode: the picked corners of the only object.</param>
public sealed record LevelSelection(ImmutableArray<StableId> Objects, ImmutableArray<int> Faces,
    ImmutableArray<SolidEdge> Edges, ImmutableArray<int> Vertices)
{
    public static LevelSelection Empty
    {
        get;
    } = new([], [], [], []);

    /// <summary>What is picked in Edit mode, or null while whole objects are selected.</summary>
    public ElementKind? Editing
    {
        get;
        init;
    }

    /// <summary>In Edit mode: the picked corners, edges or faces, sorted by their ids.</summary>
    public IEnumerable<SolidElement> Picked => Vertices.Select(SolidElement.Corner).Concat(Edges.Select(SolidElement.Of))
        .Concat(Faces.Select(SolidElement.Face));

    public static LevelSelection Of(params IEnumerable<StableId> objects)
    {
        return Empty with { Objects = [.. objects] };
    }
}

/// <summary>A camera one user left behind in a view, so that it can be shown again.</summary>
/// <param name="Position">Where it is.</param>
/// <param name="Target">What it looks at.</param>
/// <param name="Zoom">Flat views: metres per point (a Retina pixel is half a point). The 3D view: the vertical angle of view in degrees.</param>
public readonly record struct LevelCamera(Vector3 Position, Vector3 Target, float Zoom)
{
    /// <summary>
    ///     The direction that <see cref="Zoom" /> and <see cref="Position" /> are meant for, or null when that is the one of the view that
    ///     has the camera. With it a view that is turned from 3D to the front goes on showing the same place.
    /// </summary>
    /// <remarks>Whoever sends or stores a camera writes this down by name: the numbers of the directions can change.</remarks>
    [JsonIgnore]
    public LevelView? View
    {
        get;
        init;
    }
}

/// <summary>
///     One user's side of an open document: selection, grid, cameras and undo history.
/// </summary>
/// <remarks>
///     None of this is part of the level. It is not saved and not undone. Like
///     the document it is plain data, so it survives when the editor module is replaced. <see cref="History" /> is
///     written by <see cref="ILevelEditor" /> only.
/// </remarks>
public sealed class LevelSession
{
    internal LevelSession(LevelDocument document, string user, LevelUserKind kind)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(user);
        Document = document;
        User = user;
        Kind = kind;

        // A person drags with a mouse and wants the grid. Consoles and agents type numbers, and mean them.
        Grid = new LevelGrid(LevelGrid.DefaultSize, kind == LevelUserKind.Person);
    }

    public LevelDocument Document
    {
        get;
    }

    public string User
    {
        get;
    }

    public LevelUserKind Kind
    {
        get;
    }

    public LevelGrid Grid
    {
        get;
        set;
    }

    public LevelSelection Selection
    {
        get;
        set;
    } = LevelSelection.Empty;

    /// <summary>
    ///     The group, or the thing that has grown, that the user works inside of: a click selects what is directly in it. Or
    ///     <see cref="StableId.None" />. It may be gone by now, so ask <see cref="PathInside" />.
    /// </summary>
    public StableId Inside
    {
        get;
        set;
    }

    /// <summary>The layer new objects are put on, or <see cref="StableId.None" />.</summary>
    public StableId ActiveLayer
    {
        get;
        set;
    }

    /// <summary>The user's cameras, by the <see cref="Map.MapView.Id" /> of the view.</summary>
    public Dictionary<string, LevelCamera> Cameras
    {
        get;
    } = [];

    /// <summary>The look that its 3D views have because the level opens with it, see <see cref="OpeningView" />. Null as soon as the user has chosen one.</summary>
    public string? Look
    {
        get;
        set;
    }

    /// <summary>Whether the user has seen the level already, so that it is not opened with its own view once more.</summary>
    public bool HasSeen
    {
        get;
        set;
    }

    public LevelHistory History
    {
        get;
    } = new();

    /// <summary>Where they point and what they just changed. This one is for the others to see.</summary>
    public LevelWork Work
    {
        get;
    } = new();

    /// <summary>What an edit would make that the user is still writing, or null. Not part of the level, see <see cref="LevelPreview" />.</summary>
    public LevelPreview? Preview
    {
        get;
        set;
    }

    /// <summary>What the user is inside of: the outermost group first, <see cref="Inside" /> last. Empty when that is nothing.</summary>
    public IReadOnlyList<Entity> PathInside()
    {
        var path = new List<Entity>();
        for (Entity? at = Document.Registry.TryGetEntity(Inside, out var found) ? found : null; at is { } group && !path.Contains(group); at = Document.GroupOf(group))
        {
            path.Insert(0, group);
        }

        return path;
    }

    /// <summary>The selected objects that still exist.</summary>
    public IReadOnlyList<Entity> SelectedObjects()
    {
        var objects = new List<Entity>();
        foreach (var id in Selection.Objects)
        {
            if (Document.Registry.TryGetEntity(id, out var entity))
            {
                objects.Add(entity);
            }
        }

        return objects;
    }
}

/// <summary>One entry of an undo history: a name and the recorded changes, nothing that can be executed.</summary>
/// <param name="Label">What the user did, for a menu ("Undo translate").</param>
/// <param name="Changes">
///     The net effect: at most one change per component, from the value before the step to the value after it.
/// </param>
public sealed record LevelUndoStep(string Label, ImmutableArray<Change> Changes);

/// <summary>A transaction that is still open: everything one user did since it began.</summary>
public sealed class LevelTransaction(string label)
{
    public string Label
    {
        get;
    } = label;

    /// <summary>Every change so far, in order.</summary>
    public List<Change> Changes
    {
        get;
    } = [];

    /// <summary>In a shared level: the number of this drag, which its holds carry. Otherwise 0.</summary>
    public long Drag
    {
        get;
        init;
    }

    /// <summary>
    ///     Set when the host of a shared level refused it. The changes are taken back already; all that is left to do
    ///     is to close it.
    /// </summary>
    public string? Refusal
    {
        get;
        set;
    }
}

/// <summary>One user's undo and redo stacks. The newest step is last.</summary>
public sealed class LevelHistory
{
    /// <summary>Older steps are dropped beyond this many.</summary>
    public const int Capacity = 500;

    public List<LevelUndoStep> Undo
    {
        get;
    } = [];

    public List<LevelUndoStep> Redo
    {
        get;
    } = [];

    /// <summary>The open transaction, or null.</summary>
    public LevelTransaction? Transaction
    {
        get;
        set;
    }
}
