//
// SceneObject.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Scene;

/// <summary>A face with its corners in the world, ready for drawing and hitting.</summary>
/// <param name="Normal">The direction its visible side looks in.</param>
/// <param name="Corners">Positions in <see cref="SceneObject.Points" />.</param>
/// <param name="Triangles">Positions in <paramref name="Corners" />, three per triangle.</param>
/// <param name="Material">The name of its material.</param>
/// <param name="IsMarker">Whether it is a side of the diamond that stands for an entity.</param>
public sealed record SceneFace(Vector3 Normal, int[] Corners, int[] Triangles, string Material, bool IsMarker = false)
{
    /// <summary>How an image would lie on it.</summary>
    public SceneSkin Skin
    {
        get;
        init;
    }
}

/// <summary>What the place in an image is calculated from. Only faces that show one need it, so it is done when somebody asks.</summary>
/// <param name="Solid">The block the face belongs to.</param>
/// <param name="Face">Its position in the faces of the block.</param>
/// <param name="Pose">Where the block is as far as images are concerned, see <see cref="LevelPiece.TexturePose" />.</param>
public readonly record struct SceneSkin(Solid? Solid, int Face, Pose Pose)
{
    /// <summary>What <see cref="TextureMapping.Project" /> says for a corner of the face.</summary>
    public (double U, double V) At(int corner)
    {
        if (Solid == null)
        {
            return default;
        }

        var face = Solid.Faces[Face];
        return face.Mapping.Project(Solid.Position(face.Vertices[corner]), Solid.Normal(face), Pose);
    }
}

/// <summary>
///     One object of the level in the form that views need: corners in world space, each line once, faces cut into
///     triangles. Calculated again only when the object itself changes.
/// </summary>
public sealed class SceneObject
{
    // A light or a spawn point has no size. It is shown as a diamond of this radius.
    private const float MarkerRadius = 0.2f;

    private static readonly (int, int)[] MarkerEdges =
        [(0, 2), (2, 1), (1, 3), (3, 0), (0, 4), (4, 1), (1, 5), (5, 0), (2, 4), (4, 3), (3, 5), (5, 2)];

    private static readonly int[][] MarkerFaces =
        [[0, 2, 4], [2, 1, 4], [1, 3, 4], [3, 0, 4], [2, 0, 5], [1, 2, 5], [3, 1, 5], [0, 3, 5]];

    private SceneShape? _copied;
    private Pose _pose;
    private Solid? _solid;

    public required StableId Id
    {
        get;
        init;
    }

    public required Entity Entity
    {
        get;
        init;
    }

    public LevelObjectKind Kind
    {
        get;
        private set;
    }

    public string Name
    {
        get;
        internal set;
    } = "";

    /// <summary>Its shape, or null when it is no block. <see cref="Points" />, <see cref="Edges" /> and <see cref="Faces" /> are in the order of its own lists.</summary>
    public Solid? Solid => _solid;

    /// <summary>The entity class, or null.</summary>
    public string? Class
    {
        get;
        internal set;
    }

    /// <summary>The group it is directly in, or <see cref="StableId.None" />.</summary>
    public StableId Group
    {
        get;
        internal set;
    }

    /// <summary>The outermost group it is in, or itself.</summary>
    public StableId Root
    {
        get;
        internal set;
    }

    public StableId Layer
    {
        get;
        internal set;
    }

    /// <summary>Whether it is hidden, by itself or through a group or layer.</summary>
    public bool IsHidden
    {
        get;
        internal set;
    }

    /// <summary>Whether it carries the mark itself, which is what an "eye" in a list shows.</summary>
    public bool IsMarkedHidden
    {
        get;
        internal set;
    }

    /// <summary>Goes up when what is drawn changes. Compare it to know whether to copy the geometry again.</summary>
    public int Version
    {
        get;
        internal set;
    }

    public Vector3[] Points
    {
        get;
        private set;
    } = [];

    public (int From, int To)[] Edges
    {
        get;
        private set;
    } = [];

    public SceneFace[] Faces
    {
        get;
        private set;
    } = [];

    /// <summary>Around what is drawn. For a marker that is more than the point the entity is at.</summary>
    public LevelBounds DrawnBounds
    {
        get;
        private set;
    }

    /// <summary>The same as <see cref="LevelDocument.BoundsOf" /> for a solid, an entity or a copy of a prefab.</summary>
    public LevelBounds Bounds
    {
        get;
        private set;
    }

    /// <summary>For a piece of something living that was changed by hand: which one. Empty for everything else.</summary>
    public PieceName Piece
    {
        get;
        internal set;
    }

    /// <summary>The names of the pieces it consists of, each with the first of its <see cref="Points" />. Empty for a block.</summary>
    internal IReadOnlyList<(int First, string Name)> Parts => _copied?.Parts ?? [];

    /// <summary>Whether it can be seen and hit, unlike a group or a layer.</summary>
    public bool HasGeometry => Points.Length > 0;

    /// <summary>For something that has grown: the name of the piece that one of its <see cref="Points" /> belongs to.</summary>
    internal string? PieceAt(int point)
    {
        if (Kind is not (LevelObjectKind.Living or LevelObjectKind.Piece) || _copied is not { Parts.Length: > 0 } shape)
        {
            return null;
        }

        var place = Array.BinarySearch(shape.Parts, (point, ""), Comparer<(int First, string)>.Create((a, b) => a.First.CompareTo(b.First)));
        return shape.Parts[place >= 0 ? place : ~place - 1].Name;
    }

    /// <summary>Takes over the object's shape and place. Does nothing when both are the same as before.</summary>
    internal bool Update(LevelObjectKind kind, Solid? solid, Pose pose, ISolidTriangulator triangulator)
    {
        // Solids never change after they were created, so the same reference means the same shape.
        if (Version > 0 && kind == Kind && ReferenceEquals(solid, _solid) && pose == _pose)
        {
            return false;
        }

        var sameShape = Version > 0 && ReferenceEquals(solid, _solid) && kind == Kind;
        (Kind, _pose) = (kind, pose);
        Version++;
        if (solid != null)
        {
            Place(solid, pose, sameShape, triangulator);
        }
        else if (kind == LevelObjectKind.Entity)
        {
            PlaceMarker(pose.Position);
        }
        else
        {
            (Points, Edges, Faces) = ([], [], []);
        }

        (_solid, _copied) = (solid, null);
        return true;
    }

    /// <summary>The same for a copy of a prefab, and for something that has grown.</summary>
    /// <param name="shape">What is in the prefab. The same object means the same content. Null when that is not ready: then it stays what it was.</param>
    /// <param name="pose">Where the copy is.</param>
    /// <param name="kind">Which of them it is.</param>
    internal bool UpdateCopy(SceneShape? shape, Pose pose, LevelObjectKind kind)
    {
        shape ??= _copied ?? SceneShape.Nothing;
        if (ReferenceEquals(shape, _copied) && pose == _pose && kind == Kind)
        {
            return false;
        }

        (Kind, _pose, _copied, _solid) = (kind, pose, shape, null);
        Version++;
        Points = Array.ConvertAll(shape.Points, point => pose.ToWorld(point).ToVector3());
        // Which corners belong together is the same in all copies, and those lists are shared.
        Edges = shape.Edges;
        Faces = pose.Rotation == Quaternion.Identity ? shape.Faces : Array.ConvertAll(shape.Faces, face => face with { Normal = pose.DirectionToWorld(face.Normal).ToVector3() });
        DrawnBounds = LevelBounds.Around(Points) ?? new LevelBounds(pose.Position, pose.Position);
        Bounds = shape.Core == shape.Points ? DrawnBounds
            : LevelBounds.Around(shape.Core.Select(point => pose.ToWorld(point).ToVector3())) ?? DrawnBounds;
        return true;
    }

    private void Place(Solid solid, Pose pose, bool sameShape, ISolidTriangulator triangulator)
    {
        Points = new Vector3[solid.Vertices.Length];
        for (var i = 0; i < Points.Length; i++)
        {
            Points[i] = pose.ToWorld(solid.Vertices[i].Position).ToVector3();
        }

        Bounds = DrawnBounds = LevelBounds.Around(Points) ?? new LevelBounds(pose.Position, pose.Position);
        if (sameShape)
        {
            // Only moved or turned: which corners belong together stays, and that is the expensive part.
            Faces = Faces.Select((face, i) => face with { Normal = Normal(solid, i, pose), Skin = new SceneSkin(solid, i, pose) }).ToArray();
            return;
        }

        var index = new Dictionary<int, int>(solid.Vertices.Length);
        for (var i = 0; i < solid.Vertices.Length; i++)
        {
            index.Add(solid.Vertices[i].Id, i);
        }

        Edges = solid.Topology.Edges.Select(edge => (index[edge.A], index[edge.B])).ToArray();
        Faces = solid.Faces.Select((face, i) => new SceneFace(Normal(solid, i, pose),
            face.Vertices.Select(id => index[id]).ToArray(), triangulator.Triangulate(solid, face), face.Material) { Skin = new SceneSkin(solid, i, pose) }).ToArray();
    }

    private static Vector3 Normal(Solid solid, int face, Pose pose)
    {
        return pose.DirectionToWorld(solid.Normal(solid.Faces[face])).ToVector3();
    }

    private void PlaceMarker(Vector3 center)
    {
        Points = new Vector3[6];
        for (var i = 0; i < 6; i++)
        {
            Points[i] = center + ((LevelAxis)(i / 2)).ToVector() * (i % 2 == 0 ? MarkerRadius : -MarkerRadius);
        }

        Edges = MarkerEdges;
        Faces = MarkerFaces.Select(corners => new SceneFace(Vector3.Normalize(Vector3.Cross(
            Points[corners[1]] - Points[corners[0]], Points[corners[2]] - Points[corners[0]])), corners, [0, 1, 2], "")).ToArray();
        Bounds = new LevelBounds(center, center);
        DrawnBounds = LevelBounds.Around(Points)!.Value;
    }
}
