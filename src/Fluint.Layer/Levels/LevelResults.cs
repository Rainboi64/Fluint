//
// LevelResults.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.Collections.Immutable;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels;

/// <summary>What can be wrong with a solid.</summary>
public enum SolidProblemKind
{
    /// <summary>There is a hole in the surface: edges with a face on one side only.</summary>
    Open,

    /// <summary>More than two faces meet in one edge.</summary>
    NonManifold,

    /// <summary>Neighbouring faces look to opposite sides.</summary>
    InconsistentWinding,

    /// <summary>The faces look inwards on a solid that is meant to be seen from outside, or the reverse.</summary>
    InsideOut,

    /// <summary>A face has no area, or two of its corners are in the same place.</summary>
    Degenerate,

    /// <summary>The outline of a face crosses itself.</summary>
    SelfCrossing
}

/// <summary>One problem, with the elements it concerns.</summary>
public sealed record SolidProblem(SolidProblemKind Kind, string Message)
{
    public ImmutableArray<int>? Faces
    {
        get;
        init;
    }

    public ImmutableArray<SolidEdge>? Edges
    {
        get;
        init;
    }
}

/// <summary>What the validation found out about a solid.</summary>
/// <param name="IsClosed">Every edge has exactly two faces that agree about the outside. Only then is there a volume.</param>
/// <param name="IsManifold">No edge has more than two faces.</param>
/// <param name="IsPlanar">
///     Every face is flat. A bent face is not a problem: it stays one face and is drawn with a crease. Some calculations
///     need to know.
/// </param>
/// <param name="IsConvex">
///     Closed, in one piece and without dents. Not a problem by itself, but brush formats such as Quake's
///     <c>.map</c> can only store convex solids.
/// </param>
/// <param name="Volume">In cubic metres, or null for a solid that is not closed.</param>
/// <param name="Problems">Empty for a sound solid.</param>
public sealed record SolidReport(bool IsClosed, bool IsManifold, bool IsPlanar, bool IsConvex, double? Volume,
    ImmutableArray<SolidProblem> Problems)
{
    public bool IsSound => Problems.IsEmpty;
}

/// <summary>What there is to know about one object without its geometry. Lengths are metres, angles degrees.</summary>
public sealed record LevelObjectInfo
{
    public required StableId Id
    {
        get;
        init;
    }

    public required string Name
    {
        get;
        init;
    }

    public required LevelObjectKind Kind
    {
        get;
        init;
    }

    /// <summary>The name of the group it is in.</summary>
    public string? Group
    {
        get;
        init;
    }

    public string? Layer
    {
        get;
        init;
    }

    /// <summary>True when it, its group or its layer is hidden; left out otherwise.</summary>
    public bool? Hidden
    {
        get;
        init;
    }

    public Vector3? Position
    {
        get;
        init;
    }

    /// <summary>Degrees about X, Y and Z; left out when it is not turned.</summary>
    public Vector3? Rotation
    {
        get;
        init;
    }

    /// <summary>The box around it in the world.</summary>
    public LevelBounds? Bounds
    {
        get;
        init;
    }

    /// <summary>For a group: the names of what is directly in it.</summary>
    public IReadOnlyList<string>? Members
    {
        get;
        init;
    }

    /// <summary>For a repeat: how often it shows what is in it, and where.</summary>
    public RepeatInfo? Repeat
    {
        get;
        init;
    }

    /// <summary>For a copy: the prefab it is linked to.</summary>
    public string? Prefab
    {
        get;
        init;
    }

    /// <summary>For a copy: how many times as large as the prefab it is, when it is not the same.</summary>
    public Vector3? Size
    {
        get;
        init;
    }

    /// <summary>For a copy: the names of what is in it, or the first of them. They cannot be edited here.</summary>
    public IReadOnlyList<string>? Parts
    {
        get;
        init;
    }

    /// <summary>For something that a script has grown.</summary>
    public LivingInfo? Living
    {
        get;
        init;
    }

    /// <summary>For a piece of a living object that was changed by hand: which one. <see cref="Group" /> is the living object.</summary>
    public string? Piece
    {
        get;
        init;
    }

    /// <summary>For such a piece: what became of it, or null when it is simply different.</summary>
    public string? PieceState
    {
        get;
        init;
    }

    /// <summary>For a copy: why its prefab cannot be shown, or not all of it. For something living: why it could not grow.</summary>
    public string? PrefabProblem
    {
        get;
        init;
    }

    /// <summary>For a surface: the value of the level that says how high it is.</summary>
    public string? Height
    {
        get;
        init;
    }

    public IReadOnlyList<string>? Materials
    {
        get;
        init;
    }

    public int? FaceCount
    {
        get;
        init;
    }

    public int? VertexCount
    {
        get;
        init;
    }

    public double? Volume
    {
        get;
        init;
    }

    public bool? Convex
    {
        get;
        init;
    }

    /// <summary>The entity class, when it has one.</summary>
    public string? Class
    {
        get;
        init;
    }

    public PropertyMap? Properties
    {
        get;
        init;
    }

    /// <summary>The faces and vertices, only when asked for.</summary>
    public IReadOnlyList<LevelFaceInfo>? Faces
    {
        get;
        init;
    }

    /// <summary>World positions by vertex id, only when asked for.</summary>
    public IReadOnlyDictionary<int, Vector3>? Vertices
    {
        get;
        init;
    }

    public IReadOnlyList<SolidProblem>? Problems
    {
        get;
        init;
    }
}

/// <summary>One face, in world space.</summary>
/// <param name="Id">The face's id, valid for as long as the face exists.</param>
/// <param name="Side">The direction it looks in most; the word <c>FaceSelector</c> accepts.</param>
/// <param name="Normal">The exact direction it looks in.</param>
/// <param name="Center">The average of its corners.</param>
/// <param name="Area">In square metres.</param>
/// <param name="Vertices">The ids of its corners, counter-clockwise seen from the front.</param>
/// <param name="Material">Its material's name.</param>
/// <param name="Mapping">How the texture lies on it.</param>
public sealed record LevelFaceInfo(int Id, LevelDirection Side, Vector3 Normal, Vector3 Center, double Area,
    IReadOnlyList<int> Vertices, string Material, TextureMapping Mapping);

/// <summary>A level as text: what an agent reads to know what is there.</summary>
public sealed record LevelDescription
{
    /// <summary>A reminder of the convention, so that the text can be understood on its own.</summary>
    public string Axes
    {
        get;
        init;
    } = "metres; x east, y up, z south; right-handed";

    public LevelBounds? Bounds
    {
        get;
        init;
    }

    public required IReadOnlyList<LevelObjectInfo> Objects
    {
        get;
        init;
    }

    /// <summary>How many faces use each material.</summary>
    public required IReadOnlyDictionary<string, int> Materials
    {
        get;
        init;
    }

    /// <summary>The names of the objects that have problems; the details are with each object.</summary>
    public required IReadOnlyList<string> ObjectsWithProblems
    {
        get;
        init;
    }
}

/// <summary>A deleted object.</summary>
public sealed record LevelObjectName(StableId Id, string Name);

/// <summary>Why something was not done.</summary>
/// <param name="Code">A fixed word for programs.</param>
/// <param name="Message">What was wrong.</param>
/// <param name="Hint">What would be valid.</param>
public sealed record LevelError(string Code, string Message, string? Hint)
{
    public static LevelError From(LevelEditException exception)
    {
        return new LevelError(exception.Code, exception.Message, exception.Hint);
    }
}

/// <summary>
///     What an edit did. It holds the new state of everything that changed, so nobody has to ask again.
/// </summary>
public sealed record EditResult
{
    public required bool Ok
    {
        get;
        init;
    }

    /// <summary>What was asked for: the operation's name, <c>batch</c>, <c>undo</c> …</summary>
    public required string Operation
    {
        get;
        init;
    }

    /// <summary>The name of the undo step that was made, taken back or done again. Null when there is none.</summary>
    public string? Label
    {
        get;
        init;
    }

    public IReadOnlyList<LevelObjectInfo> Created
    {
        get;
        init;
    } = [];

    public IReadOnlyList<LevelObjectInfo> Changed
    {
        get;
        init;
    } = [];

    public IReadOnlyList<LevelObjectName> Deleted
    {
        get;
        init;
    } = [];

    /// <summary>Things that worked but may surprise: values that were snapped, changes of others that undo kept.</summary>
    public IReadOnlyList<string> Warnings
    {
        get;
        init;
    } = [];

    /// <summary>Set when <see cref="Ok" /> is false. Nothing was changed then.</summary>
    public LevelError? Error
    {
        get;
        init;
    }

    /// <summary>In a batch that failed: which step, counted from 0.</summary>
    public int? FailedStep
    {
        get;
        init;
    }

    /// <summary>True while the user has a transaction open, so this is not final yet.</summary>
    public bool InTransaction
    {
        get;
        init;
    }
}

/// <summary>A living object: its recipe and how far it is.</summary>
/// <param name="Script">The file.</param>
/// <param name="Seed">Decides what is left to chance.</param>
/// <param name="Settings">Those that are not left at the defaults of the script.</param>
/// <param name="From">What it grows from.</param>
/// <param name="Pieces">How many there are now.</param>
/// <param name="Growing">How far it is, from 0 to 1, or null when it is grown.</param>
/// <param name="Lost">What was changed by hand and does not grow any more.</param>
public sealed record LivingInfo(string Script, int Seed, PropertyMap Settings, GrownFrom From, int Pieces, double? Growing, IReadOnlyList<string>? Lost)
{
    /// <summary>The names of what it grows on, or null when it stands by itself.</summary>
    public IReadOnlyList<string>? On
    {
        get;
        init;
    }
}
