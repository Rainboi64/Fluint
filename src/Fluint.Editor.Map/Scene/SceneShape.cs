//
// SceneShape.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Runtime.InteropServices;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Threading;

namespace Fluint.Editor.Map.Scene;

/// <summary>What is in a prefab, in the form that views need and relative to its origin. All copies share it.</summary>
/// <remarks>
///     <para>
///         Most of what there is very much of is boxes. So a part that is one is kept as three numbers and a turn, and the graphics card
///         and <see cref="ScenePicker" /> calculate its corners. Everything else has its triangles and lines. What looks different
///         from both some day, such as a smooth surface, comes as another list here with its own shader in <c>MapShaders</c>.
///     </para>
///     <para>
///         Each list is cut into blocks of the same length with a <see cref="SceneBlock" /> around them, so that a view can leave out
///         the half of a tree that it does not see. That is also the place for a simpler form of a block that is far away.
///     </para>
/// </remarks>
internal sealed class SceneShape
{
    // Small blocks leave out more, large ones are fewer to look at. Measured with 8 to 64.
    public const int BoxesInBlock = 16, TrianglesInBlock = 32, EdgesInBlock = 32;

    public static readonly SceneShape Nothing = new([], [], [], [], [], [], null);

    private readonly LevelPiece[] _pieces;
    private readonly ISolidTriangulator? _triangulator;
    private SceneDetails? _details;

    private SceneShape(LevelPiece[] pieces, SceneBox[] boxes, SceneMesh[] meshes, SceneTriangle[] triangles, SceneEdge[] edges, string[] materials, ISolidTriangulator? triangulator)
    {
        (_pieces, _triangulator, Boxes, Meshes, Triangles, Edges, Materials) = (pieces, triangulator, boxes, meshes, triangles, edges, materials);
        BoxBlocks = BlocksOf(boxes, BoxesInBlock);
        BoxLines = boxes.Length <= BoxesInBlock ? boxes : [.. boxes.OrderByDescending(box => box.SizeClass)];
        BoxLineBlocks = BoxLines == boxes ? BoxBlocks : BlocksOf(BoxLines, BoxesInBlock);
        TriangleBlocks = BlocksOf(Triangles, TrianglesInBlock);
        EdgeBlocks = BlocksOf(Edges, EdgesInBlock);
        LevelBounds? all = null;
        foreach (var block in (SceneBlock[])[.. BoxBlocks, .. TriangleBlocks, .. EdgeBlocks])
        {
            all = LevelBounds.Union(all, new LevelBounds(block.Min, block.Max));
            Longest = Math.Max(Longest, block.Longest);
        }

        Bounds = all ?? default;
    }

    /// <summary>The parts that are boxes, in the order of the parts.</summary>
    public SceneBox[] Boxes { get; }

    /// <summary>
    ///     The same boxes for drawing their lines, large ones first. Far away only the long lines can be seen, and with all sizes mixed
    ///     nearly every block has one.
    /// </summary>
    public SceneBox[] BoxLines { get; }

    /// <summary>All other parts, in the order of the parts.</summary>
    public SceneMesh[] Meshes { get; }

    /// <summary>The faces of <see cref="Meshes" /> for the graphics card.</summary>
    public SceneTriangle[] Triangles { get; }

    /// <summary>Their lines.</summary>
    public SceneEdge[] Edges { get; }

    public SceneBlock[] BoxBlocks { get; }

    public SceneBlock[] BoxLineBlocks { get; }

    public SceneBlock[] TriangleBlocks { get; }

    public SceneBlock[] EdgeBlocks { get; }

    /// <summary>The materials of its faces. The one of a box is a position in here.</summary>
    public string[] Materials { get; }

    /// <summary>Around everything.</summary>
    public LevelBounds Bounds { get; }

    /// <summary>The length of its longest line.</summary>
    public float Longest { get; }

    /// <summary>How many parts it has.</summary>
    public int Parts => _pieces.Length;

    /// <summary>Every corner and face, for the few who need them.</summary>
    public SceneDetails Details => _details ??= SceneDetails.Of(_pieces, _triangulator!);

    /// <summary>The name of a part.</summary>
    public string NameOf(int part)
    {
        return _pieces[part].Name;
    }

    /// <summary>Begins to make one. What is in it takes time: see <see cref="IBackground" />.</summary>
    public static Steps<SceneShape> Begin(ImmutableArray<LevelPiece> pieces, ISolidTriangulator triangulator)
    {
        return new Steps<SceneShape>(Make([.. pieces.Where(piece => !piece.IsHidden)], triangulator));
    }

    private static IEnumerable<SceneShape?> Make(LevelPiece[] pieces, ISolidTriangulator triangulator)
    {
        var pace = new Pace();
        var (boxes, meshes) = (new List<SceneBox>(pieces.Length), new List<SceneMesh>());
        var materials = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < pieces.Length; i++)
        {
            if (SceneBox.TryOf(pieces[i], i, PlaceOf, out var box))
            {
                boxes.Add(box);
                continue;
            }

            var mesh = SceneMesh.Of(pieces[i], i, triangulator);
            meshes.Add(mesh);
            foreach (var face in mesh.Faces)
            {
                PlaceOf(face.Material);
            }

            if (pace.IsOver)
            {
                yield return null;
                pace.Begin();
            }
        }

        // Counted first: these are long lists of large things, and a list that grows would copy them again and again.
        var triangles = new SceneTriangle[meshes.Sum(TrianglesOf)];
        var edges = new SceneEdge[meshes.Sum(mesh => mesh.Edges.Length)];
        var (triangle, edge) = (0, 0);
        foreach (var mesh in meshes)
        {
            Cut(mesh, materials, triangles, ref triangle, edges, ref edge);
            if (pace.IsOver)
            {
                yield return null;
                pace.Begin();
            }
        }

        yield return new SceneShape(pieces, [.. boxes], [.. meshes], triangles, edges, [.. materials.OrderBy(pair => pair.Value).Select(pair => pair.Key)], triangulator);

        int PlaceOf(string material)
        {
            if (!materials.TryGetValue(material, out var place))
            {
                materials.Add(material, place = materials.Count);
            }

            return place;
        }
    }

    /// <summary>The boxes around it at a place: around what is drawn, and with only the middle of the diamonds for entities, which is the size of a prefab.</summary>
    public (LevelBounds Drawn, LevelBounds Core) BoundsAt(Pose pose)
    {
        var (min, max) = (new Vector3(float.PositiveInfinity), new Vector3(float.NegativeInfinity));
        foreach (ref readonly var box in Boxes.AsSpan())
        {
            box.At(pose, out var center, out var x, out var y, out var z);
            var reach = new Vector3(Math.Abs(x.X) + Math.Abs(y.X) + Math.Abs(z.X), Math.Abs(x.Y) + Math.Abs(y.Y) + Math.Abs(z.Y), Math.Abs(x.Z) + Math.Abs(y.Z) + Math.Abs(z.Z));
            (min, max) = (Vector3.Min(min, center - reach), Vector3.Max(max, center + reach));
        }

        var (coreMin, coreMax) = (min, max);
        foreach (var mesh in Meshes)
        {
            foreach (var point in mesh.Points)
            {
                var at = pose.ToWorld(point).ToVector3();
                (min, max) = (Vector3.Min(min, at), Vector3.Max(max, at));
                if (mesh.Middle == null)
                {
                    (coreMin, coreMax) = (Vector3.Min(coreMin, at), Vector3.Max(coreMax, at));
                }
            }

            if (mesh.Middle is { } middle)
            {
                var at = pose.ToWorld(middle).ToVector3();
                (coreMin, coreMax) = (Vector3.Min(coreMin, at), Vector3.Max(coreMax, at));
            }
        }

        return min.X > max.X ? (new LevelBounds(pose.Position, pose.Position), new LevelBounds(pose.Position, pose.Position))
            : (new LevelBounds(min, max), new LevelBounds(coreMin, coreMax));
    }

    private static int TrianglesOf(SceneMesh mesh)
    {
        var corners = 0;
        foreach (var face in mesh.Faces)
        {
            corners += IsTwice(mesh, face) ? face.Triangles.Length * 2 : face.Triangles.Length;
        }

        return corners / 3;
    }

    // What means something to the game has its own material in a finished picture.
    private static bool IsTwice(SceneMesh mesh, SceneFace face)
    {
        return face.IsMarker && mesh.Middle == null;
    }

    private static void Cut(SceneMesh mesh, Dictionary<string, int> materials, SceneTriangle[] triangles, ref int triangle, SceneEdge[] edges, ref int edge)
    {
        for (var i = 0; i < mesh.Edges.Length; i++)
        {
            var (from, to) = mesh.Edges[i];
            edges[edge++] = new SceneEdge(mesh.Points[from], mesh.Points[to], mesh.Middle != null, mesh.SoftEdges?[i]);
        }

        foreach (var face in mesh.Faces)
        {
            var own = materials[face.Material] * SceneBox.Flags;
            Add(face, face.IsMarker ? SceneBox.Marker : own, triangles, ref triangle);
            if (IsTwice(mesh, face))
            {
                Add(face, own + SceneTriangle.Finished, triangles, ref triangle);
            }
        }

        void Add(SceneFace face, float look, SceneTriangle[] triangles, ref int triangle)
        {
            for (var i = 0; i < face.Triangles.Length; i += 3)
            {
                var (a, b, c) = (face.Triangles[i], face.Triangles[i + 1], face.Triangles[i + 2]);
                triangles[triangle++] = new SceneTriangle(mesh.Points[face.Corners[a]], mesh.Points[face.Corners[b]], mesh.Points[face.Corners[c]],
                    face.Normals is { } normals ? new Vector3(PackedNormal.Of(normals[a]), PackedNormal.Of(normals[b]), PackedNormal.Of(normals[c])) : face.Normal, face.Normals == null ? look : look + SceneTriangle.Round,
                    Place(face, a), Place(face, b), Place(face, c), mesh.Part);
            }
        }

        static Vector2 Place(SceneFace face, int corner)
        {
            var (u, v) = face.Skin.At(corner);
            return new Vector2((float)u, (float)v);
        }
    }

    private static SceneBlock[] BlocksOf<T>(T[] items, int length) where T : ISceneItem
    {
        var blocks = new SceneBlock[(items.Length + length - 1) / length];
        for (var i = 0; i < blocks.Length; i++)
        {
            var (min, max, longest, materials) = (new Vector3(float.PositiveInfinity), new Vector3(float.NegativeInfinity), 0f, 0ul);
            foreach (ref readonly var item in items.AsSpan(i * length, Math.Min(length, items.Length - i * length)))
            {
                item.Reach(ref min, ref max, ref longest);
                materials |= SceneBlock.BitOf(item.Material);
            }

            blocks[i] = new SceneBlock(min, max, longest, materials);
        }

        return blocks;
    }
}

/// <summary>The box around some neighbours in a list of a <see cref="SceneShape" />.</summary>
/// <param name="Longest">The length of their longest line. Lines that would be short on the screen are not drawn far away.</param>
/// <param name="Materials">One <see cref="BitOf" /> for each material in it.</param>
internal readonly record struct SceneBlock(Vector3 Min, Vector3 Max, float Longest, ulong Materials)
{
    private const int MostBits = 63;

    /// <summary>The bit that many materials can share.</summary>
    public const ulong LastBit = 1ul << (MostBits - 1);

    /// <summary>The bit for a position in <see cref="SceneShape.Materials" />, or -1 for the diamonds of entities. More than there are bits for share the last one.</summary>
    public static ulong BitOf(int material)
    {
        return 1ul << (material < 0 ? MostBits : Math.Min(material, MostBits - 1));
    }
}

internal interface ISceneItem
{
    /// <summary>The position of its material, or -1.</summary>
    int Material { get; }

    void Reach(ref Vector3 min, ref Vector3 max, ref float longest);
}

/// <summary>A part that is a box, as the graphics card gets it.</summary>
/// <remarks>
///     <see cref="Look" /> is the position of its material times <see cref="Flags" />, plus how an image lies on it: two bits per own axis for
///     the axis of the prefab it is closest to, and <see cref="Own" /> when images go by the box itself and not by the prefab.
/// </remarks>
[StructLayout(LayoutKind.Sequential)]
internal readonly struct SceneBox(Vector3 center, float look, Quaternion rotation, Vector3 size, float part, Vector3 shift) : ISceneItem
{
    public const int Flags = 128, Own = 64;

    /// <summary>The look of the diamond that stands for an entity. It has no material.</summary>
    public const float Marker = -1;

    // Along x, y and z.
    private const int Straight = 0 | (1 << 2) | (2 << 4);

    public int Material => (int)MathF.Floor(Look / Flags);

    public readonly Vector3 Center = center;
    public readonly float Look = look;
    public readonly Quaternion Rotation = rotation;
    public readonly Vector3 Size = size;
    public readonly float Part = part;

    /// <summary>What to add to a place in the prefab, or relative to the middle of the box itself, to get the place in an image.</summary>
    public readonly Vector3 Shift = shift;
    private readonly float _unused = 0;

    /// <summary>A number for its longest side; the next one is for half as much again.</summary>
    public int SizeClass => (int)MathF.Floor(MathF.Log(Math.Max(Size.X, Math.Max(Size.Y, Size.Z)), 1.5f));

    /// <summary>Whether a piece is a plain box: no diamond, nothing cut off, the same material on all sides, and the images on them go on around the corners.</summary>
    public static bool TryOf(LevelPiece piece, int part, Func<string, int> placeOf, out SceneBox box)
    {
        box = default;
        var (size, middle, shift, material) = (default(Vector3), default(Vector3), default(Vector3), "");
        if (piece.Role != null || piece.IsPoint)
        {
            return false; // The faces of what means something to the game have its colour.
        }

        if (piece.Box is { } known)
        {
            (size, middle, material) = (known.Size, new Vector3(0, known.Size.Y / 2, 0), known.Material);
        }
        else if (!IsBox(piece.Solid!, piece.TexturePose, out size, out middle, out shift, out material))
        {
            return false;
        }

        int flags;
        if (piece.TexturePose == piece.Pose)
        {
            flags = AxisOf(piece.Pose, new Vector3(1, 0, 0)) | (AxisOf(piece.Pose, new Vector3(0, 1, 0)) << 2) | (AxisOf(piece.Pose, new Vector3(0, 0, 1)) << 4);
        }
        else if (piece.TexturePose == Pose.Identity)
        {
            flags = Straight | Own;
            shift += middle;
        }
        else
        {
            return false;
        }

        box = new SceneBox(piece.Pose.ToWorld(middle).ToVector3(), placeOf(material) * Flags + flags, piece.Pose.Rotation, size, part, shift);
        return true;

        static int AxisOf(Pose pose, Vector3 normal)
        {
            return LevelAxes.Nearest(pose.DirectionToWorld(normal).ToVector3()) switch
            {
                LevelDirection.East or LevelDirection.West => 0,
                LevelDirection.Up or LevelDirection.Down => 1,
                _ => 2
            };
        }
    }

    private static bool IsBox(Solid solid, Pose images, out Vector3 size, out Vector3 middle, out Vector3 shift, out string material)
    {
        (size, middle, shift, material) = (default, default, default, solid.Faces.Length == 6 ? solid.Faces[0].Material : "");
        if (solid.Vertices.Length != 8 || solid.Faces.Length != 6 || solid.Bounds() is not { } bounds)
        {
            return false;
        }

        (size, middle) = (bounds.Size, bounds.Center);
        if (size.X <= 0 || size.Y <= 0 || size.Z <= 0)
        {
            return false;
        }

        foreach (var vertex in solid.Vertices)
        {
            for (var axis = 0; axis < 3; axis++)
            {
                var at = vertex.Position[axis];
                if (at != bounds.Min[axis] && at != bounds.Max[axis])
                {
                    return false;
                }
            }
        }

        // Six faces with four corners each that look in the six directions: nothing else than a box is left, unless a side is folded.
        var seen = 0;
        Span<float> moved = [float.NaN, float.NaN, float.NaN];
        foreach (var face in solid.Faces)
        {
            if (face.Vertices.Length != 4 || face.Material != material || !(face.Mapping with { Offset = default }).Equals(TextureMapping.Default)
                || !TakeShift(LevelAxes.Nearest(images.DirectionToWorld(solid.Normal(face)).ToVector3()), face.Mapping.Offset, moved))
            {
                return false;
            }

            var normal = solid.Normal(face).ToVector3();
            var side = LevelAxes.Nearest(normal);
            var (axis, isMax) = side switch
            {
                LevelDirection.East => (0, true), LevelDirection.West => (0, false),
                LevelDirection.Up => (1, true), LevelDirection.Down => (1, false),
                LevelDirection.South => (2, true), _ => (2, false)
            };
            var level = isMax ? bounds.Max[axis] : bounds.Min[axis];
            if (Vector3.Dot(normal, side.ToVector()) < 0.99999f || face.Vertices.Any(id => solid.Position(id)[axis] != level))
            {
                return false;
            }

            seen |= 1 << (int)side;
        }

        foreach (ref var axis in moved)
        {
            axis = float.IsNaN(axis) ? 0 : axis; // No side needs it.
        }

        shift = new Vector3(moved[0], moved[1], moved[2]);
        return int.PopCount(seen) == 6;
    }

    // A block that was moved into a prefab has other numbers on every side, but all of them come from one step in space. See TextureMapping.Project.
    private static bool TakeShift(LevelDirection side, Vector2 offset, Span<float> moved)
    {
        return side switch
        {
            LevelDirection.Up => Take(0, offset.X, moved) && Take(2, -offset.Y, moved),
            LevelDirection.Down => Take(0, -offset.X, moved) && Take(2, -offset.Y, moved),
            LevelDirection.East => Take(2, -offset.X, moved) && Take(1, offset.Y, moved),
            LevelDirection.West => Take(2, offset.X, moved) && Take(1, offset.Y, moved),
            LevelDirection.South => Take(0, offset.X, moved) && Take(1, offset.Y, moved),
            _ => Take(0, -offset.X, moved) && Take(1, offset.Y, moved)
        };

        static bool Take(int axis, float value, Span<float> moved)
        {
            if (float.IsNaN(moved[axis]))
            {
                moved[axis] = value;
            }

            return Math.Abs(moved[axis] - value) < 1e-4f;
        }
    }

    /// <summary>Where it is when its shape is at a place: the middle, and from there to the middle of three of its sides.</summary>
    public void At(Pose pose, out Vector3 center, out Vector3 x, out Vector3 y, out Vector3 z)
    {
        var half = Size * 0.5f;
        center = pose.Position + Turned.By(pose.Rotation, Center);
        x = Turned.By(pose.Rotation, Turned.By(Rotation, new Vector3(half.X, 0, 0)));
        y = Turned.By(pose.Rotation, Turned.By(Rotation, new Vector3(0, half.Y, 0)));
        z = Turned.By(pose.Rotation, Turned.By(Rotation, new Vector3(0, 0, half.Z)));
    }

    public void Reach(ref Vector3 min, ref Vector3 max, ref float longest)
    {
        At(Pose.Identity, out var center, out var x, out var y, out var z);
        var reach = new Vector3(Math.Abs(x.X) + Math.Abs(y.X) + Math.Abs(z.X), Math.Abs(x.Y) + Math.Abs(y.Y) + Math.Abs(z.Y), Math.Abs(x.Z) + Math.Abs(y.Z) + Math.Abs(z.Z));
        (min, max) = (Vector3.Min(min, center - reach), Vector3.Max(max, center + reach));
        longest = Math.Max(longest, Math.Max(Size.X, Math.Max(Size.Y, Size.Z)));
    }
}

/// <summary>A triangle of a part that is no box, as the graphics card gets it. The place in the image is in metres.</summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly struct SceneTriangle(Vector3 a, Vector3 b, Vector3 c, Vector3 normal, float look, Vector2 placeA, Vector2 placeB, Vector2 placeC, float part) : ISceneItem
{
    /// <summary>Added to the look of what is only there in a finished picture. How an image lies on it is no flag here, because the place in the image is known.</summary>
    public const float Finished = 1;

    /// <summary>Added to the look of what is a part of something round. In place of its normal it has one for each corner, see <see cref="PackedNormal" />.</summary>
    public const float Round = 2;

    public readonly Vector4 A = new(a, look), B = new(b, placeA.X), C = new(c, placeA.Y), Normal = new(normal, placeB.X), Places = new(placeB.Y, placeC.X, placeC.Y, part);

    public int Material => (int)MathF.Floor(A.W / SceneBox.Flags);

    public void Reach(ref Vector3 min, ref Vector3 max, ref float longest)
    {
        foreach (var corner in (ReadOnlySpan<Vector4>)[A, B, C])
        {
            var at = new Vector3(corner.X, corner.Y, corner.Z);
            (min, max) = (Vector3.Min(min, at), Vector3.Max(max, at));
        }
    }
}

/// <summary>A line of a part that is no box, as the graphics card gets it. That of a mark is in no finished picture.</summary>
/// <remarks>One that is <see cref="Soft" /> has the <see cref="PackedNormal" /> of the faces on both sides, and after its second end <see cref="SoftEdge.Room" />.</remarks>
[StructLayout(LayoutKind.Sequential)]
internal readonly struct SceneEdge(Vector3 from, Vector3 to, bool isMark, SoftEdge? soft = null) : ISceneItem
{
    public const float Mark = 1, Soft = 2;

    public readonly Vector4 From = new(from, soft != null ? Soft : isMark ? Mark : 0), To = new(to, soft?.Room ?? 0), Sides = soft is { } sides ? new(PackedNormal.Of(sides.Left), PackedNormal.Of(sides.Right), 0, 0) : default;

    public int Material => -1;

    public void Reach(ref Vector3 min, ref Vector3 max, ref float longest)
    {
        var (from, to) = (new Vector3(From.X, From.Y, From.Z), new Vector3(To.X, To.Y, To.Z));
        (min, max) = (Vector3.Min(min, Vector3.Min(from, to)), Vector3.Max(max, Vector3.Max(from, to)));
        longest = Math.Max(longest, Vector3.Distance(from, to));
    }
}

/// <summary>A part of any other form, relative to the origin of what it is in.</summary>
/// <param name="Part">Its number.</param>
/// <param name="Points">Its corners.</param>
/// <param name="Edges">Positions in <paramref name="Points" />.</param>
/// <param name="Faces">With corners that are positions in <paramref name="Points" />.</param>
/// <param name="Middle">For the diamond that stands for an entity: where that is.</param>
/// <param name="SoftEdges">See <see cref="SceneObject.SoftEdges" />.</param>
/// <param name="Solid">Its own form, with corners, edges and faces in the same order. Null for that diamond.</param>
/// <param name="Place">Where that is.</param>
internal sealed record SceneMesh(int Part, Vector3[] Points, (int From, int To)[] Edges, SceneFace[] Faces, Vector3? Middle, SoftEdge?[]? SoftEdges, Solid? Solid, Pose Place)
{
    public static SceneMesh Of(LevelPiece piece, int number, ISolidTriangulator triangulator)
    {
        var part = new SceneObject { Id = piece.Id, Entity = default };
        part.Update(piece.IsPoint ? LevelObjectKind.Entity : LevelObjectKind.Solid, piece.Solid, piece.Pose, triangulator);
        var isMarker = piece.Role != null;
        return new SceneMesh(number, part.Points, part.Edges,
            Array.ConvertAll(part.Faces, face => face with { IsMarker = isMarker, Skin = face.Skin with { Pose = piece.TexturePose } }), piece.IsPoint ? piece.Pose.Position : null, part.SoftEdges, piece.IsPoint ? null : piece.Solid, piece.Pose);
    }
}

/// <summary>Turns a direction, in single precision and exactly as the shaders do it.</summary>
internal static class Turned
{
    public static Vector3 By(Quaternion q, Vector3 v)
    {
        if (q.X == 0 && q.Y == 0 && q.Z == 0)
        {
            return v;
        }

        var scale = 2 / (q.X * q.X + q.Y * q.Y + q.Z * q.Z + q.W * q.W);
        var (cx, cy, cz) = (q.Y * v.Z - q.Z * v.Y, q.Z * v.X - q.X * v.Z, q.X * v.Y - q.Y * v.X);
        return new Vector3(
            v.X + (cx * q.W + q.Y * cz - q.Z * cy) * scale,
            v.Y + (cy * q.W + q.Z * cx - q.X * cz) * scale,
            v.Z + (cz * q.W + q.X * cy - q.Y * cx) * scale);
    }

    public static Vector3 Back(Quaternion q, Vector3 v)
    {
        return By(new Quaternion(-q.X, -q.Y, -q.Z, q.W), v);
    }
}
