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

    /// <summary>Where the surface looks at each of its corners, when it is a part of something round. Null when that is the same everywhere.</summary>
    public Vector3[]? Normals
    {
        get;
        init;
    }

    /// <summary>The same face of something that is turned.</summary>
    internal SceneFace TurnedBy(Pose pose)
    {
        return this with
        {
            Normal = pose.DirectionToWorld(Normal).ToVector3(),
            Normals = Normals == null ? null : Array.ConvertAll(Normals, normal => pose.DirectionToWorld(normal).ToVector3())
        };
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

    // Out of the diamond of something that looks somewhere, such as a sun.
    private static readonly Vector3[] ArrowPoints = [new(0, 0, -MarkerRadius), new(0, 0, -1.4f), new(0.12f, 0, -1.1f), new(-0.12f, 0, -1.1f), new(0, 0.12f, -1.1f), new(0, -0.12f, -1.1f)];
    private static readonly (int, int)[] ArrowEdges = [(6, 7), (7, 8), (7, 9), (7, 10), (7, 11)];

    private static readonly (int, int)[] MarkerEdges =
        [(0, 2), (2, 1), (1, 3), (3, 0), (0, 4), (4, 1), (1, 5), (5, 0), (2, 4), (4, 3), (3, 5), (5, 2)];

    private static readonly int[][] MarkerFaces =
        [[0, 2, 4], [2, 1, 4], [1, 3, 4], [3, 0, 4], [2, 0, 5], [1, 2, 5], [3, 1, 5], [0, 3, 5]];

    private LevelBounds? _bounds;
    private SceneShape? _copied;
    private (int From, int To)[] _edges = [];
    private SceneFace[]? _faces = [];
    private Vector3[]? _points = [];
    private string[]? _materials;
    private Pose _pose;
    private bool _hasDirection;
    private Solid? _solid;
    private SolidShading? _shading;
    private (Vector3 Left, Vector3 Right)?[]? _softEdges;
    private long _surfaceShown = -1;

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

    /// <summary>Whether it is only a mark for whoever works on the level: a light or another point, or an area that only the game knows about.</summary>
    public bool IsMark => Kind == LevelObjectKind.Entity || IsUnseen;

    /// <summary>See <see cref="EntityForm.IsUnseen" />.</summary>
    internal bool IsUnseen
    {
        get;
        set;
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

    /// <summary>Its corners. Those of a copy or of something living are calculated when somebody asks, which can take a while; see <see cref="Shape" />.</summary>
    public Vector3[] Points => _points ??= Surface is { } surface ? Border(surface) : Array.ConvertAll(_copied!.Details.Points, point => _pose.ToWorld(point).ToVector3());

    // Which corners belong together is the same in all copies, and those lists are shared.
    public (int From, int To)[] Edges => _copied?.Details.Edges ?? _edges;

    public SceneFace[] Faces => _faces ??= _pose.Rotation == Quaternion.Identity ? _copied!.Details.Faces
        : Array.ConvertAll(_copied!.Details.Faces, face => face.TurnedBy(_pose));

    /// <summary>
    ///     For each of the <see cref="Edges" /> where something round goes on: where the faces beside it look. Such an edge is only seen when it is the outline.
    ///     Null for every other edge, and null altogether when there is nothing round.
    /// </summary>
    internal (Vector3 Left, Vector3 Right)?[]? SoftEdges => _copied == null ? _softEdges : _copied.Details.SoftEdges is not { } soft ? null
        : Array.ConvertAll(soft, sides => sides is var (left, right) ? (_pose.DirectionToWorld(left).ToVector3(), _pose.DirectionToWorld(right).ToVector3()) : default((Vector3, Vector3)?));

    /// <summary>For the ground over a grid: its form now. Its <see cref="Points" /> and <see cref="Edges" /> are only its border, and it has no <see cref="Faces" />.</summary>
    public HeightField? Surface
    {
        get;
        private set;
    }

    /// <summary>The material of <see cref="Surface" />.</summary>
    public string SurfaceMaterial
    {
        get;
        private set;
    } = "";

    /// <summary>What it is made of when it is a copy, living or a part of a machine that runs, or null. All that look the same have the same object.</summary>
    internal SceneShape? Shape => _copied;

    /// <summary>Where <see cref="Shape" /> is.</summary>
    internal Pose Pose => _pose;

    /// <summary>The materials of its faces, each once.</summary>
    public IReadOnlyList<string> Materials => _copied?.Materials ?? (Surface != null ? [SurfaceMaterial] : _materials ??= [.. Faces.Select(face => face.Material).Distinct()]);

    /// <summary>Around what is drawn. For a marker that is more than the point the entity is at.</summary>
    public LevelBounds DrawnBounds
    {
        get;
        private set;
    }

    /// <summary>The same as <see cref="LevelDocument.BoundsOf" /> for a solid, an entity or a copy of a prefab. For a part of a machine that runs: where it is now.</summary>
    public LevelBounds Bounds
    {
        get => _bounds ??= _copied!.BoundsAt(_pose).Core;
        private set => _bounds = value;
    }

    /// <summary>For a piece of something living that was changed by hand: which one. Empty for everything else.</summary>
    public PieceName Piece
    {
        get;
        internal set;
    }

    /// <summary>The names of the pieces it consists of, each with the first of its <see cref="Points" />. Empty for a block.</summary>
    internal IReadOnlyList<(int First, string Name)> Parts => _copied?.Details.Parts ?? [];

    /// <summary>Whether it can be seen and hit, unlike a group or a layer.</summary>
    public bool HasGeometry => Surface != null || _copied?.Parts > 0 || (_copied == null && _points?.Length > 0);

    /// <summary>For something that has grown: the name of a part of its <see cref="Shape" />, which is a piece or something in one.</summary>
    internal string? PieceAt(int part)
    {
        return Kind is LevelObjectKind.Living or LevelObjectKind.Piece ? _copied?.NameOf(part) : null;
    }

    /// <summary>Takes over the object's shape and place. Does nothing when both are the same as before.</summary>
    internal bool Update(LevelObjectKind kind, Solid? solid, Pose pose, ISolidTriangulator triangulator, bool hasDirection = false)
    {
        // Solids never change after they were created, so the same reference means the same shape.
        if (Version > 0 && kind == Kind && ReferenceEquals(solid, _solid) && pose == _pose && hasDirection == _hasDirection && !ReferenceEquals(_copied, SceneShape.Nothing))
        {
            return false;
        }

        var sameShape = Version > 0 && _copied == null && ReferenceEquals(solid, _solid) && kind == Kind;
        (Kind, _pose, _hasDirection) = (kind, pose, hasDirection);
        Version++;
        _copied = null;
        _materials = sameShape ? _materials : null;
        _softEdges = null;
        _shading = sameShape ? _shading : null;
        if (solid != null)
        {
            Place(solid, pose, sameShape, triangulator);
        }
        else if (kind == LevelObjectKind.Entity)
        {
            PlaceMarker(pose, hasDirection);
        }
        else
        {
            (_points, _edges, _faces) = ([], [], []);
        }

        _solid = solid;
        return true;
    }

    /// <summary>The same for the ground over a grid.</summary>
    /// <param name="surface">Its form, or null when its value is not there.</param>
    /// <param name="material">What it looks like.</param>
    internal void UpdateSurface(HeightField? surface, string material)
    {
        if (surface == null)
        {
            (Surface, SurfaceMaterial) = (null, material);
            Update(LevelObjectKind.Surface, null, Pose.Identity, null!);
            return;
        }

        if (!ReferenceEquals(surface, Surface) || material != SurfaceMaterial)
        {
            (Kind, Surface, SurfaceMaterial, _solid, _copied, _surfaceShown) = (LevelObjectKind.Surface, surface, material, null, null, -1);
            _faces = [];
        }

        FollowSurface();
    }

    /// <summary>Notices that the ground has another form than before.</summary>
    internal void FollowSurface()
    {
        if (Surface is not { } surface || surface.Field.Version == _surfaceShown)
        {
            return;
        }

        _surfaceShown = surface.Field.Version;
        Version++;
        _points = null;
        if (_edges.Length != Sides(surface).Total)
        {
            _edges = [.. Enumerable.Range(0, Sides(surface).Total).Select(i => (i, (i + 1) % Sides(surface).Total))];
        }

        Bounds = DrawnBounds = surface.Bounds;
    }

    private static (int East, int South, int Total) Sides(HeightField surface)
    {
        return (surface.East, surface.South, 2 * (surface.East + surface.South));
    }

    // Once around it, from corner to corner.
    private static Vector3[] Border(HeightField surface)
    {
        var (east, south, total) = Sides(surface);
        var points = new Vector3[total];
        for (var i = 0; i < total; i++)
        {
            points[i] = i < east ? surface.CornerAt(i, 0) : i < east + south ? surface.CornerAt(east, i - east)
                : i < 2 * east + south ? surface.CornerAt(2 * east + south - i, south) : surface.CornerAt(0, total - i);
        }

        return points;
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
        (_points, _faces) = (null, null);
        (DrawnBounds, Bounds) = shape.BoundsAt(pose);
        return true;
    }

    /// <summary>The same for a part of a machine that runs. It is drawn like a copy, so that moving it sends only its place to the graphics card.</summary>
    /// <param name="shape">The object at the origin, with the corners and faces of <paramref name="solid" /> in the same order.</param>
    /// <param name="solid">Its own shape when it is a block.</param>
    /// <param name="pose">Where it is now.</param>
    /// <param name="kind">What it is.</param>
    internal void UpdateMoving(SceneShape shape, Solid? solid, Pose pose, LevelObjectKind kind)
    {
        if (!ReferenceEquals(shape, _copied) || !ReferenceEquals(solid, _solid) || kind != Kind || pose != _pose)
        {
            (Kind, _copied, _solid) = (kind, shape, solid);
            Put(pose);
        }
    }

    /// <summary>Puts what has a <see cref="Shape" /> somewhere else. This happens for every picture, so nothing is calculated that nobody may ask for.</summary>
    internal void MoveTo(Pose pose)
    {
        if (pose != _pose)
        {
            Put(pose);
        }
    }

    private void Put(Pose pose)
    {
        _pose = pose;
        Version++;
        (_points, _faces, _bounds) = (null, null, null);

        // Around its box, which can be a little more than around itself.
        var (center, half) = (_copied!.Bounds.Center, _copied.Bounds.Size * 0.5f);
        var middle = pose.Position + Turned.By(pose.Rotation, center);
        var (x, y, z) = (Turned.By(pose.Rotation, new Vector3(half.X, 0, 0)), Turned.By(pose.Rotation, new Vector3(0, half.Y, 0)), Turned.By(pose.Rotation, new Vector3(0, 0, half.Z)));
        var reach = new Vector3(Math.Abs(x.X) + Math.Abs(y.X) + Math.Abs(z.X), Math.Abs(x.Y) + Math.Abs(y.Y) + Math.Abs(z.Y), Math.Abs(x.Z) + Math.Abs(y.Z) + Math.Abs(z.Z));
        DrawnBounds = new LevelBounds(middle - reach, middle + reach);
    }

    private void Place(Solid solid, Pose pose, bool sameShape, ISolidTriangulator triangulator)
    {
        var points = _points = new Vector3[solid.Vertices.Length];
        for (var i = 0; i < points.Length; i++)
        {
            points[i] = pose.ToWorld(solid.Vertices[i].Position).ToVector3();
        }

        Bounds = DrawnBounds = LevelBounds.Around(points) ?? new LevelBounds(pose.Position, pose.Position);
        if (sameShape)
        {
            // Only moved or turned: which corners belong together stays, and that is the expensive part.
            _faces = Faces.Select((face, i) => face with { Normal = Normal(solid, i, pose), Normals = NormalsOf(solid, i, pose), Skin = new SceneSkin(solid, i, pose) }).ToArray();
            _softEdges = SoftEdgesOf(solid, pose);
            return;
        }

        var index = new Dictionary<int, int>(solid.Vertices.Length);
        for (var i = 0; i < solid.Vertices.Length; i++)
        {
            index.Add(solid.Vertices[i].Id, i);
        }

        _shading = SolidShading.Of(solid);
        _softEdges = SoftEdgesOf(solid, pose);
        _edges = solid.Topology.Edges.Select(edge => (index[edge.A], index[edge.B])).ToArray();
        _faces = solid.Faces.Select((face, i) => new SceneFace(Normal(solid, i, pose),
            face.Vertices.Select(id => index[id]).ToArray(), triangulator.Triangulate(solid, face), face.Material) { Normals = NormalsOf(solid, i, pose), Skin = new SceneSkin(solid, i, pose) }).ToArray();
    }

    private Vector3[]? NormalsOf(Solid solid, int face, Pose pose)
    {
        return _shading?.NormalsOf(solid.Faces[face]) is { } normals ? [.. normals.Select(normal => pose.DirectionToWorld(normal).ToVector3())] : null;
    }

    private (Vector3 Left, Vector3 Right)?[]? SoftEdgesOf(Solid solid, Pose pose)
    {
        if (_shading == null)
        {
            return null;
        }

        var normals = solid.Faces.ToDictionary(face => face.Id, face => pose.DirectionToWorld(solid.Normal(face)).ToVector3());
        var sides = new Dictionary<SolidEdge, (Vector3, Vector3)>();
        foreach (var half in solid.Topology.HalfEdges)
        {
            if (half.Twin >= 0 && new SolidEdge(half.From, half.To) is var edge && _shading.IsSoft(edge))
            {
                sides[edge] = (normals[half.FaceId], normals[solid.Topology.HalfEdges[half.Twin].FaceId]);
            }
        }

        return [.. solid.Topology.Edges.Select(edge => sides.TryGetValue(edge, out var found) ? found : default((Vector3, Vector3)?))];
    }

    private static Vector3 Normal(Solid solid, int face, Pose pose)
    {
        return pose.DirectionToWorld(solid.Normal(solid.Faces[face])).ToVector3();
    }

    private void PlaceMarker(Pose pose, bool hasDirection)
    {
        var center = pose.Position;
        var points = new Vector3[6];
        for (var i = 0; i < 6; i++)
        {
            points[i] = center + ((LevelAxis)(i / 2)).ToVector() * (i % 2 == 0 ? MarkerRadius : -MarkerRadius);
        }

        (_points, _edges) = hasDirection ? ([.. points, .. ArrowPoints.Select(point => pose.ToWorld(point).ToVector3())], [.. MarkerEdges, .. ArrowEdges]) : (points, MarkerEdges);
        _faces = MarkerFaces.Select(corners => new SceneFace(Vector3.Normalize(Vector3.Cross(
            points[corners[1]] - points[corners[0]], points[corners[2]] - points[corners[0]])), corners, [0, 1, 2], "")).ToArray();
        Bounds = new LevelBounds(center, center);
        DrawnBounds = LevelBounds.Around(_points)!.Value;
    }
}
