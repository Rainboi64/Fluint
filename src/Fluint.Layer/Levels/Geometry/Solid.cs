//
// Solid.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json.Serialization;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels.Geometry;

/// <summary>Which side of a solid's surface is meant to be seen.</summary>
public enum SolidOrientation
{
    /// <summary>The faces look away from the enclosed space, as on a crate or a wall. The normal case.</summary>
    Outward,

    /// <summary>The faces look into the enclosed space: a sealed room or a sky box seen from inside.</summary>
    Inward
}

/// <summary>A corner of a solid. The id stays the same for as long as the corner exists.</summary>
public readonly record struct SolidVertex(int Id, Vector3 Position)
{
    public bool Equals(SolidVertex other)
    {
        return Id == other.Id && Exact.Same(Position, other.Position);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Id, Exact.Hash(Position));
    }
}

/// <summary>
///     A polygon of a solid, with any number of corners (an <i>n-gon</i>). It is usually flat, but may be bent.
/// </summary>
/// <param name="Id">Stays the same for as long as the face exists, also when it is moved or resized.</param>
/// <param name="Vertices">
///     The ids of the corners, counter-clockwise when looking at the side that is meant to be seen. This order
///     (the <i>winding</i>) is the only thing that decides where the front of a face is. A face with a hole, such as
///     the side of a wall around a window, is written as one outline that walks to the hole, around it and back
///     along the same line (a <i>bridge</i>), so a corner can be listed twice. <see cref="Solid.Loops" /> takes it
///     apart again.
/// </param>
/// <param name="Material">The material's name. The empty string means "not chosen yet".</param>
/// <param name="Mapping">How the texture lies on the face.</param>
public sealed record SolidFace(int Id, ImmutableArray<int> Vertices, string Material, TextureMapping Mapping)
{
    /// <summary>
    ///     0 for a flat face, which nearly all are. Otherwise the face is a small part of something round: 31 marks, one per bit, and
    ///     neighbours that share a mark are shaded as one surface, see <see cref="SolidShading" />. (<i>Smoothing groups</i>.)
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Smooth
    {
        get;
        init;
    }

    public bool Equals(SolidFace? other)
    {
        return ReferenceEquals(this, other)
               || (other is not null && Id == other.Id && Smooth == other.Smooth && Material == other.Material && Mapping == other.Mapping
                   && Vertices.AsSpan().SequenceEqual(other.Vertices.AsSpan()));
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Id);
        hash.Add(Material);
        foreach (var vertex in Vertices)
        {
            hash.Add(vertex);
        }

        return hash.ToHashCode();
    }
}

/// <summary>
///     The shape of a block: an editable polygon mesh. It never changes after it was created (it is
///     <i>immutable</i>); an edit builds a new one.
/// </summary>
/// <remarks>
///     <para>
///         <b>Why immutable.</b> Undo keeps the value from before and after every edit. With a mutable mesh both
///         would be the same object and undo would silently restore nothing. It also makes a snapshot of a whole
///         document free of copies and safe to read from another thread.
///     </para>
///     <para>
///         <b>Why ids, not positions in a list.</b> Vertices and faces are named by numbers that are handed out
///         once and never reused in the same solid. A selection, an undo step or an agent that remembers "face 4"
///         still means the same face after other faces were added or removed. Edges have no id of their own: an
///         edge is the pair of vertices it joins, <see cref="SolidEdge" />.
///     </para>
///     <para>
///         <b>Not necessarily convex, closed or even sensible.</b> Halfway through an edit a mesh may have holes.
///         The constructor only refuses what could not be drawn at all (a face that names a missing vertex).
///         Everything else is reported by <see cref="ILevelQueries.Validate(Solid)" />.
///     </para>
///     <para>
///         Coordinates are relative to the object's <see cref="Pose" />. Neighbour queries (which faces share this
///         edge?) are answered by <see cref="Topology" />, which is calculated from this data when first needed.
///     </para>
/// </remarks>
public sealed class Solid : IEquatable<Solid>
{
    /// <summary>Points closer than this, in metres, count as the same point.</summary>
    public const double Tolerance = 1e-4;

    private readonly Dictionary<int, int> _faceIndex;
    private readonly Dictionary<int, int> _vertexIndex;
    private SolidTopology? _topology;

    /// <param name="vertices">In any order; they are kept sorted by id.</param>
    /// <param name="faces">In any order; they are kept sorted by id.</param>
    /// <param name="orientation">Which side the author wants seen. It does not change the winding.</param>
    /// <param name="nextVertexId">The id the next new vertex gets. Raised when it is not above every id in use.</param>
    /// <param name="nextFaceId">The id the next new face gets. Raised when it is not above every id in use.</param>
    /// <exception cref="ArgumentException">An id is repeated or negative, or a face names a missing vertex.</exception>
    public Solid(IEnumerable<SolidVertex> vertices, IEnumerable<SolidFace> faces,
        SolidOrientation orientation = SolidOrientation.Outward, int nextVertexId = 0, int nextFaceId = 0)
    {
        Vertices = [.. vertices.OrderBy(vertex => vertex.Id)];
        Faces = [.. faces.OrderBy(face => face.Id)];
        Orientation = orientation;

        _vertexIndex = new Dictionary<int, int>(Vertices.Length);
        for (var i = 0; i < Vertices.Length; i++)
        {
            var vertex = Vertices[i];
            var p = vertex.Position;
            if (vertex.Id < 0 || !_vertexIndex.TryAdd(vertex.Id, i))
            {
                throw new ArgumentException($"Vertex id {vertex.Id} is negative or used twice.", nameof(vertices));
            }

            if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z))
            {
                throw new ArgumentException($"Vertex {vertex.Id} is at {p}, which is not a place.", nameof(vertices));
            }
        }

        _faceIndex = new Dictionary<int, int>(Faces.Length);
        for (var i = 0; i < Faces.Length; i++)
        {
            var face = Faces[i];
            if (face.Id < 0 || !_faceIndex.TryAdd(face.Id, i))
            {
                throw new ArgumentException($"Face id {face.Id} is negative or used twice.", nameof(faces));
            }

            if (face.Vertices.IsDefault || face.Vertices.Length < 3)
            {
                throw new ArgumentException($"Face {face.Id} has fewer than three corners.", nameof(faces));
            }

            for (var corner = 0; corner < face.Vertices.Length; corner++)
            {
                if (!_vertexIndex.ContainsKey(face.Vertices[corner]))
                {
                    throw new ArgumentException(
                        $"Face {face.Id} uses vertex {face.Vertices[corner]}, which does not exist.", nameof(faces));
                }

                if (face.Vertices[corner] == face.Vertices[(corner + 1) % face.Vertices.Length])
                {
                    throw new ArgumentException(
                        $"Face {face.Id} lists vertex {face.Vertices[corner]} twice in a row.", nameof(faces));
                }
            }
        }

        NextVertexId = Math.Max(nextVertexId, Vertices.IsEmpty ? 0 : Vertices[^1].Id + 1);
        NextFaceId = Math.Max(nextFaceId, Faces.IsEmpty ? 0 : Faces[^1].Id + 1);
    }

    /// <summary>Sorted by id.</summary>
    public ImmutableArray<SolidVertex> Vertices
    {
        get;
    }

    /// <summary>Sorted by id.</summary>
    public ImmutableArray<SolidFace> Faces
    {
        get;
    }

    /// <summary>
    ///     Which side the author wants seen. Stated, never guessed: a mesh that faces inwards may be a mistake or
    ///     a room seen from inside, and only the author knows. Validation compares it with the real winding.
    /// </summary>
    public SolidOrientation Orientation
    {
        get;
    }

    public int NextVertexId
    {
        get;
    }

    public int NextFaceId
    {
        get;
    }

    /// <summary>Who is next to whom, calculated on first use.</summary>
    public SolidTopology Topology => _topology ??= new SolidTopology(this);

    /// <summary>Kept for <see cref="SolidShading.Of" />, which is the way to ask.</summary>
    internal SolidShading? Shading
    {
        get;
        set;
    }

    public bool HasVertex(int id)
    {
        return _vertexIndex.ContainsKey(id);
    }

    public Vector3 Position(int vertexId)
    {
        return _vertexIndex.TryGetValue(vertexId, out var index)
            ? Vertices[index].Position
            : throw new ArgumentException($"The solid has no vertex {vertexId}.", nameof(vertexId));
    }

    public bool TryGetFace(int id, out SolidFace face)
    {
        var found = _faceIndex.TryGetValue(id, out var index);
        face = found ? Faces[index] : null!;
        return found;
    }

    public SolidFace Face(int id)
    {
        return TryGetFace(id, out var face)
            ? face
            : throw new ArgumentException($"The solid has no face {id}.", nameof(id));
    }

    /// <summary>The corner positions of a face, in winding order.</summary>
    public Double3[] Corners(SolidFace face)
    {
        var corners = new Double3[face.Vertices.Length];
        for (var i = 0; i < corners.Length; i++)
        {
            corners[i] = Position(face.Vertices[i]);
        }

        return corners;
    }

    /// <summary>
    ///     The outlines of a face without the bridges between them: the outer one first, counter-clockwise, then
    ///     the holes, clockwise. The area is on the left of all of them. Nearly every face has just one.
    /// </summary>
    public ImmutableArray<ImmutableArray<int>> Loops(SolidFace face)
    {
        var loops = SeparateLoops(face.Vertices);
        if (loops.Length < 2)
        {
            return loops.IsEmpty ? [face.Vertices] : loops;
        }

        var normal = Normal(face);
        return
        [
            .. loops.OrderByDescending(loop =>
                Double3.Dot(PolygonMath.AreaVector([.. loop.Select(id => (Double3)Position(id))]), normal))
        ];
    }

    /// <summary>
    ///     Takes a walk that passes some corners twice apart into simple outlines. Lines walked there and back are
    ///     left out.
    /// </summary>
    public static ImmutableArray<ImmutableArray<int>> SeparateLoops(IReadOnlyList<int> outline)
    {
        ArgumentNullException.ThrowIfNull(outline);
        var loops = ImmutableArray.CreateBuilder<ImmutableArray<int>>();
        var walk = new List<int>();
        foreach (var vertex in outline)
        {
            // Back at a corner: what was walked since then is an outline of its own.
            var seen = walk.IndexOf(vertex);
            if (seen >= 0)
            {
                Add(walk.GetRange(seen, walk.Count - seen));
                walk.RemoveRange(seen, walk.Count - seen);
            }

            walk.Add(vertex);
        }

        Add(walk);
        return loops.ToImmutable();

        void Add(List<int> loop)
        {
            if (loop.Count >= 3)
            {
                loops.Add([.. loop]);
            }
        }
    }

    /// <summary>
    ///     Whether a point, relative to the solid's origin, is inside. For a point on the surface either answer may
    ///     come. Only meaningful when the solid is closed.
    /// </summary>
    /// <remarks>
    ///     Adds up how much of the view from the point each face covers, with a sign for its side (its <i>solid
    ///     angle</i>). From inside that is the whole view, from outside it cancels to nothing. Unlike counting what a
    ///     ray hits, this has no trouble with rays that pass through an edge.
    /// </remarks>
    public bool Contains(Double3 point)
    {
        return Math.Abs(ViewCovered(point, Faces)) > 0.5;
    }

    /// <summary>The part of the view from a point that faces cover: 1 is all around; negative from behind.</summary>
    public double ViewCovered(Double3 point, IEnumerable<SolidFace> faces)
    {
        var sum = 0.0;
        foreach (var face in faces)
        {
            var corners = Corners(face);
            for (var i = 1; i < corners.Length - 1; i++)
            {
                // Van Oosterom and Strackee's formula for the solid angle of a triangle.
                var (a, b, c) = (corners[0] - point, corners[i] - point, corners[i + 1] - point);
                var (la, lb, lc) = (a.Length, b.Length, c.Length);
                var above = Double3.Dot(a, Double3.Cross(b, c));
                var below = la * lb * lc + Double3.Dot(a, b) * lc + Double3.Dot(b, c) * la + Double3.Dot(c, a) * lb;
                sum += Math.Atan2(above, below);
            }
        }

        return sum / (2 * Math.PI);
    }

    /// <summary>The direction the visible side of a face looks in. Zero for a face without area.</summary>
    public Double3 Normal(SolidFace face)
    {
        return PolygonMath.AreaVector(Corners(face)).Normalized();
    }

    /// <summary>The middle of a face: where it would balance on a needle. Holes are left out. Null for a face without area.</summary>
    public Double3? Center(SolidFace face)
    {
        // The bridges to holes are walked in both directions, so holes are left out by themselves.
        var (corners, normal) = (Corners(face), Normal(face));
        var (area, sum) = (0.0, Double3.Zero);
        for (var i = 1; i + 1 < corners.Length; i++)
        {
            var part = Double3.Dot(Double3.Cross(corners[i] - corners[0], corners[i + 1] - corners[0]), normal);
            area += part;
            sum += (corners[0] + corners[i] + corners[i + 1]) * (part / 3);
        }

        return Math.Abs(area) < 1e-9 ? null : sum / area;
    }

    /// <summary>The box around all vertices, or null when there are none.</summary>
    public LevelBounds? Bounds()
    {
        return LevelBounds.Around(Vertices.Select(vertex => vertex.Position));
    }

    /// <summary>When it is nothing but a box along its own axes: that box. Otherwise null.</summary>
    public LevelBounds? AsBox()
    {
        if (Vertices.Length != 8 || Bounds() is not { } box)
        {
            return null;
        }

        var corners = new HashSet<Vector3>(box.Corners());
        return Vertices.All(vertex => corners.Remove(vertex.Position)) ? box : null;
    }

    /// <summary>
    ///     The enclosed volume in cubic metres: positive when the faces look outwards, negative when they look
    ///     inwards. Only meaningful when the solid is closed.
    /// </summary>
    /// <remarks>
    ///     Every triangle and a fixed point span a tetrahedron. Added up with their signs, the parts outside the
    ///     solid cancel out. (This is the divergence theorem, or "shoelace formula" one dimension up.)
    /// </remarks>
    public double SignedVolume()
    {
        if (Vertices.IsEmpty)
        {
            return 0;
        }

        Double3 origin = Vertices[0].Position;
        var six = 0.0;
        foreach (var face in Faces)
        {
            var corners = Corners(face);
            six += Double3.Dot(corners[0] - origin, PolygonMath.AreaVector(corners)) * 2;
        }

        return six / 6;
    }

    /// <summary>The same solid with other vertex positions; faces, ids and materials stay.</summary>
    public Solid WithPositions(Func<SolidVertex, Vector3> position)
    {
        return new Solid(Vertices.Select(vertex => vertex with { Position = position(vertex) }), Faces, Orientation,
            NextVertexId, NextFaceId);
    }

    /// <summary>
    ///     The same solid after every point went through a function from world space to world space. A texture that is fixed to the
    ///     object is stretched with it.
    /// </summary>
    /// <param name="pose">Where the solid is.</param>
    /// <param name="map">For example a stretch. It also moves the pose; the rotation stays.</param>
    /// <param name="mirrors">Whether the function mirrors. The faces must then be turned around.</param>
    public (Solid Solid, Pose Pose) Map(Pose pose, Func<Double3, Double3> map, bool mirrors)
    {
        var moved = pose with { Position = map(pose.Position).ToVector3() };
        var result = WithPositions(vertex => MapLocal(vertex.Position).ToVector3());
        result = mirrors ? result.Reversed(Orientation) : result;
        if (!mirrors && result.Vertices.Zip(Vertices).All(pair => (pair.First.Position - pair.Second.Position).Length() < 1e-5f))
        {
            return (result, moved); // Only moved.
        }

        return (result.WithFaces(face =>
        {
            Double3 corner = Position(face.Vertices[0]);
            var (normal, newNormal) = (Normal(Face(face.Id)), result.Normal(face));
            return face.Mapping.Space == TextureSpace.World || normal == Double3.Zero || newNormal == Double3.Zero ? face
                : face with { Mapping = face.Mapping.LyingAs(face.Mapping, corner, normal, pose, MapLocal, newNormal, moved) };
        }), moved);

        Double3 MapLocal(Double3 point)
        {
            return moved.ToLocal(map(pose.ToWorld(point)));
        }
    }

    /// <summary>The same shape with other face properties. The function returns the face to use instead.</summary>
    public Solid WithFaces(Func<SolidFace, SolidFace> change)
    {
        return new Solid(Vertices, Faces.Select(change), Orientation, NextVertexId, NextFaceId);
    }

    /// <summary>
    ///     The same shape seen from the other side: every face is reversed and <see cref="Orientation" /> with it.
    /// </summary>
    public Solid Flipped()
    {
        return Reversed(Orientation == SolidOrientation.Outward ? SolidOrientation.Inward : SolidOrientation.Outward);
    }

    /// <summary>Every face reversed, with the orientation given. Needed after mirroring, which turns faces around.</summary>
    public Solid Reversed(SolidOrientation orientation)
    {
        // The first corner stays first, so that nothing that starts at corner 0 moves.
        return new Solid(Vertices,
            Faces.Select(face => face with { Vertices = [face.Vertices[0], .. face.Vertices.Skip(1).Reverse()] }),
            orientation, NextVertexId, NextFaceId);
    }

    public bool Equals(Solid? other)
    {
        return ReferenceEquals(this, other)
               || (other is not null && Orientation == other.Orientation && NextVertexId == other.NextVertexId
                   && NextFaceId == other.NextFaceId && Vertices.AsSpan().SequenceEqual(other.Vertices.AsSpan())
                   && Faces.AsSpan().SequenceEqual(other.Faces.AsSpan()));
    }

    public override bool Equals(object? obj)
    {
        return Equals(obj as Solid);
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Orientation);
        hash.Add(Faces.Length);
        foreach (var vertex in Vertices)
        {
            hash.Add(vertex);
        }

        return hash.ToHashCode();
    }

    public override string ToString()
    {
        return $"Solid({Vertices.Length} vertices, {Faces.Length} faces)";
    }
}

/// <summary>
///     Puts a solid together: add vertices, add faces, <see cref="Build" />. Also the way to change one:
///     start from an existing solid, change it, build.
/// </summary>
/// <example>
///     A tetrahedron. Each face lists its corners counter-clockwise as seen from outside.
///     <code>
///     var builder = new SolidBuilder { Material = "stone" };
///     var a = builder.AddVertex(new Vector3(0, 0, 0));
///     var b = builder.AddVertex(new Vector3(1, 0, 0));
///     var c = builder.AddVertex(new Vector3(0, 0, -1));
///     var d = builder.AddVertex(new Vector3(0, 1, 0));
///     builder.AddFace(a, c, b);   // the bottom, seen from below
///     builder.AddFace(a, b, d);
///     builder.AddFace(b, c, d);
///     builder.AddFace(c, a, d);
///     Solid solid = builder.Build();
///     </code>
/// </example>
public sealed class SolidBuilder
{
    private readonly SortedDictionary<int, SolidFace> _faces = [];
    private readonly SortedDictionary<int, Vector3> _vertices = [];
    private int _nextFace;
    private int _nextVertex;

    public SolidBuilder()
    {
    }

    /// <summary>Starts with everything in <paramref name="solid" />, under the same ids.</summary>
    public SolidBuilder(Solid solid)
    {
        ArgumentNullException.ThrowIfNull(solid);
        foreach (var vertex in solid.Vertices)
        {
            _vertices.Add(vertex.Id, vertex.Position);
        }

        foreach (var face in solid.Faces)
        {
            _faces.Add(face.Id, face);
        }

        _nextVertex = solid.NextVertexId;
        _nextFace = solid.NextFaceId;
        Orientation = solid.Orientation;
    }

    public SolidOrientation Orientation
    {
        get;
        set;
    }

    /// <summary>The material given to faces added without one.</summary>
    public string Material
    {
        get;
        set;
    } = "";

    /// <summary>The faces so far, by id.</summary>
    public IReadOnlyDictionary<int, SolidFace> Faces => _faces;

    /// <summary>Adds a corner and returns its id.</summary>
    public int AddVertex(Vector3 position)
    {
        _vertices.Add(_nextVertex, position);
        return _nextVertex++;
    }

    public int AddVertex(Double3 position)
    {
        return AddVertex(position.ToVector3());
    }

    public Vector3 GetPosition(int vertexId)
    {
        return _vertices[vertexId];
    }

    public void MoveVertex(int vertexId, Vector3 position)
    {
        if (!_vertices.ContainsKey(vertexId))
        {
            throw new ArgumentException($"There is no vertex {vertexId}.", nameof(vertexId));
        }

        _vertices[vertexId] = position;
    }

    /// <summary>Adds a face through these corners, counter-clockwise seen from the visible side, and returns its id.</summary>
    public int AddFace(params ReadOnlySpan<int> vertices)
    {
        return AddFace(vertices, Material, TextureMapping.Default);
    }

    public int AddFace(ReadOnlySpan<int> vertices, string material, TextureMapping mapping)
    {
        _faces.Add(_nextFace, new SolidFace(_nextFace, [.. vertices], material, mapping));
        return _nextFace++;
    }

    /// <summary>Adds a face that is a part of another one: it has the same material and image, and is round where that is.</summary>
    public int AddFace(ReadOnlySpan<int> vertices, SolidFace like)
    {
        _faces.Add(_nextFace, like with { Id = _nextFace, Vertices = [.. vertices] });
        return _nextFace++;
    }

    /// <summary>Replaces a face, or puts one back under its old id.</summary>
    public void SetFace(SolidFace face)
    {
        _faces[face.Id] = face;
        _nextFace = Math.Max(_nextFace, face.Id + 1);
    }

    public bool RemoveFace(int faceId)
    {
        return _faces.Remove(faceId);
    }

    /// <summary>Creates the solid. Vertices that no face uses are left out.</summary>
    public Solid Build()
    {
        var used = _faces.Values.SelectMany(face => face.Vertices).ToHashSet();
        return new Solid(_vertices.Where(pair => used.Contains(pair.Key)).Select(pair => new SolidVertex(pair.Key, pair.Value)),
            _faces.Values, Orientation, _nextVertex, _nextFace);
    }
}
