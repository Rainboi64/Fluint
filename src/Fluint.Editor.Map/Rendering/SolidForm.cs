//
// SolidForm.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Rendering;

/// <summary>What light needs to know about a material: what colour comes back from it, whether it goes through, and whether what glows is a lamp that lets its own light out.</summary>
internal readonly record struct SolidLook(Vector3 Color, bool IsGlowing = false, bool IsSeeThrough = false)
{
    /// <summary>As one number: 8 bits each, and below 0 when it glows.</summary>
    public float Packed
    {
        get
        {
            var number = (Byte(Color.X) * 65536) + (Byte(Color.Y) * 256) + Byte(Color.Z);
            return IsGlowing ? -number - 1 : number;

            static int Byte(float part)
            {
                return (int)MathF.Round(Math.Clamp(part, 0, 1) * 255);
            }
        }
    }
}

/// <summary>One solid, or all that is in a prefab, so that a ray can meet it and so that its faces have places that know their light. Copies share it.</summary>
/// <remarks>
///     It is a row of numbers, four and four, that <see cref="SolidShaders" /> reads. First how many places there are, where faces and places begin, and how far above them rays begin. Then
///     the boxes and triangles, and over them a <see cref="BoxTree" />. After that the faces, each with a net of places, and the places themselves.
///     <para>
///         A net lies along the longest side of its face and ends at its borders. What would be outside of the face is moved to the nearest point on it.
///         Faces that are smaller than the distance between places have no net. They share places with others beside them that look into nearly the same
///         direction, so something round has few of them, and its light goes on from one face to the next.
///     </para>
/// </remarks>
internal sealed class SolidForm
{
    /// <summary>What a number in the tree leads to. The shader counts the same way.</summary>
    public const int Inner = 1, Box = 2, Copy = 3, Triangle = 5;

    /// <summary>How deep the tree of a form may be, see <see cref="BoxTree" />.</summary>
    public const int Levels = 18;

    /// <summary>How far above a face its rays begin, in metres.</summary>
    public const float Lift = 0.004f;

    // Such a number is exact in a texture. A side of a net with more places is not smoothed.
    private const int MostInNet = 2000;

    // Ground can have millions of cells. So many of them are enough for light.
    private const int MostGround = 128;

    // Of small boxes that are so many it does not matter which light reaches which, as with leaves. All that are in a cell of such a size share it, one light for each direction.
    private const int Many = 48;
    private const float SmallThing = 0.4f, Crowd = 1.5f;

    // Two places are one when they are nearer than this part of the distance between places, at nearly the same height above their faces, and look into nearly the same direction.
    private const float Together = 0.05f, SameHeight = 0.4f, SameWay = 0.8f;

    private readonly List<Vector4> _numbers = [default];
    private List<Flat> _faces = [];

    // So many of the numbers say what it is like. The others are about its places.
    private int _solid;

    // Which numbers have the colour of which material, and what those were like.
    private List<(int At, string Material)> _colored = [];
    private Dictionary<string, SolidLook> _looks = [];
    private bool _isMixed;

    private SolidForm()
    {
    }

    /// <summary>The numbers. Whatever leads to somewhere in them counts from the first.</summary>
    public Vector4[] Numbers
    {
        get;
        private set;
    } = [];

    /// <summary>The number at the top of its tree, and what it is. <c>(0, 0)</c> when nothing is in it.</summary>
    public (int At, int Kind) Root
    {
        get;
        private set;
    }

    public TreeBox Around
    {
        get;
        private set;
    } = TreeBox.None;

    /// <summary>How many places on its faces know their light.</summary>
    public int Places
    {
        get;
        private set;
    }

    /// <summary>How far they are apart, in metres.</summary>
    public float Spacing
    {
        get;
        private init;
    }

    /// <param name="item">A block, ground or a copy. For a copy its own place does not count, for anything else it is in the numbers.</param>
    /// <param name="lookOf">What a material is like.</param>
    /// <param name="spacing">How far places are apart, in metres.</param>
    public static SolidForm Of(SceneObject item, Func<string, SolidLook> lookOf, float spacing)
    {
        var form = new SolidForm { Spacing = spacing };
        var boxes = form.Collect(item, Look);
        var tree = new BoxTree(Levels);
        tree.Build([.. boxes.Select(box => box.Around)]);
        if (boxes.Count > 0)
        {
            var first = form._numbers.Count;
            for (var i = 0; i < tree.Places; i++)
            {
                var (left, right) = tree.Below(i);
                form._numbers.AddRange(NodeOf(tree, left, right, Place));
            }

            (form.Root, form.Around) = (Place(tree.Root), tree.BoxOf(tree.Root));

            (int, int) Place(int node)
            {
                return node < 0 ? (boxes[~node].At, boxes[~node].Kind) : (first + (node * 4), Inner);
            }
        }

        form.Lay(spacing);
        return form;

        SolidLook Look(string material)
        {
            return form._looks.TryGetValue(material, out var look) ? look : form._looks[material] = lookOf(material);
        }
    }

    /// <summary>The same one with its places further apart or nearer to each other. That is not possible any more after <see cref="Finish" />.</summary>
    public SolidForm With(float spacing)
    {
        var form = new SolidForm { Spacing = spacing, Root = Root, Around = Around, _faces = _faces, _colored = _colored, _looks = new Dictionary<string, SolidLook>(_looks), _isMixed = _isMixed };
        form._numbers.Clear();
        form._numbers.AddRange(Numbers.AsSpan(0, _solid));
        form.Lay(spacing);
        return form;
    }

    /// <summary>Forgets what only <see cref="With" /> needs.</summary>
    public SolidForm Finish()
    {
        _faces = [];
        return this;
    }

    /// <summary>Whether its materials still look as they did when it was made.</summary>
    public bool LooksAsBefore(Func<string, SolidLook> lookOf)
    {
        return _looks.All(known => lookOf(known.Key) == known.Value);
    }

    /// <summary>Gives it other colours. Its shape and its places stay.</summary>
    /// <returns>False when it has to be made anew, because something can be seen through now or no longer.</returns>
    public bool Recolor(Func<string, SolidLook> lookOf)
    {
        if (_isMixed || _looks.Any(known => lookOf(known.Key).IsSeeThrough != known.Value.IsSeeThrough))
        {
            return false;
        }

        foreach (var material in _looks.Keys.ToList())
        {
            _looks[material] = lookOf(material);
        }

        foreach (var (at, material) in _colored)
        {
            Numbers[at].W = _looks[material].Packed;
        }

        return true;
    }

    /// <summary>What is inside of a tree: both boxes below it, each with where it leads to and what is there.</summary>
    public static Vector4[] NodeOf(BoxTree tree, int left, int right, Func<int, (int At, int Kind)> placeOf)
    {
        var (a, b, c, d) = (tree.BoxOf(left), tree.BoxOf(right), placeOf(left), placeOf(right));
        return [new Vector4(a.Min, c.At), new Vector4(a.Max, c.Kind), new Vector4(b.Min, d.At), new Vector4(b.Max, d.Kind)];
    }

    // What a ray can meet, and the faces of all that. Marks and what one can see through are not in it.
    private List<(TreeBox Around, int At, int Kind)> Collect(SceneObject item, Func<string, SolidLook> lookOf)
    {
        var found = new List<(TreeBox, int, int)>();
        if (item.Shape is { } shape)
        {
            var looks = Array.ConvertAll(shape.Materials, material => lookOf(material));
            var small = shape.Boxes.Length < Many ? null : Crowds(shape.Boxes);
            for (var i = 0; i < shape.Boxes.Length; i++)
            {
                var look = looks[shape.Boxes[i].Material];
                if (!look.IsSeeThrough)
                {
                    AddBox(shape.Boxes[i], shape.Materials[shape.Boxes[i].Material], small?[i] ?? -1);
                }
            }

            foreach (var mesh in shape.Meshes)
            {
                AddFaces(mesh.Faces, mesh.Points);
            }
        }
        else if (item.Ground is { } ground)
        {
            AddGround(ground, item.GroundMaterial);
        }
        else
        {
            AddFaces(item.Faces, item.Points);
        }

        return found;

        void AddFaces(SceneFace[] faces, Vector3[] points)
        {
            if (BoxOf(faces, points, lookOf) is var (middle, x, y, z))
            {
                // Several materials that look the same now need not do so later.
                _isMixed |= faces.Any(face => face.Material != faces[0].Material);
                if (!lookOf(faces[0].Material).IsSeeThrough)
                {
                    AddBoxOf(middle, x, y, z, faces[0].Material, -1);
                }

                return;
            }

            foreach (var face in faces)
            {
                if (face.IsMarker || lookOf(face.Material).IsSeeThrough)
                {
                    continue;
                }

                var corners = Array.ConvertAll(face.Corners, corner => points[corner]);
                if (corners.Length == 4 && IsParallel(corners))
                {
                    AddTriangle(corners[0], corners[1], corners[3], face.Normal, face.Material, true);
                }

                for (var i = 0; i < face.Triangles.Length && !(corners.Length == 4 && IsParallel(corners)); i += 3)
                {
                    AddTriangle(corners[face.Triangles[i]], corners[face.Triangles[i + 1]], corners[face.Triangles[i + 2]], face.Normal, face.Material);
                }

                _faces.Add(new Flat(face.Normal, corners, face.Normals, face.Triangles));
            }
        }

        // Or all of the parallelogram that has these three corners.
        void AddTriangle(Vector3 a, Vector3 b, Vector3 c, Vector3 normal, string material, bool isDouble = false)
        {
            var cross = Vector3.Cross(b - a, c - a);
            if (cross.LengthSquared() < 1e-14f)
            {
                return;
            }

            // The side that a ray meets follows from the order of the corners.
            (b, c) = Vector3.Dot(cross, normal) < 0 ? (c, b) : (b, c);
            var last = isDouble ? b + c - a : a;
            found.Add((new TreeBox(Vector3.Min(Vector3.Min(a, last), Vector3.Min(b, c)), Vector3.Max(Vector3.Max(a, last), Vector3.Max(b, c))), _numbers.Count, Triangle));
            _colored.Add((_numbers.Count, material));
            _numbers.AddRange([new Vector4(a, lookOf(material).Packed), new Vector4(b - a, _faces.Count), new Vector4(c - a, isDouble ? 1 : 0)]);
        }

        void AddBox(in SceneBox box, string material, int crowd)
        {
            box.At(Pose.Identity, out var middle, out var x, out var y, out var z);
            AddBoxOf(middle, x, y, z, material, crowd);
        }

        void AddBoxOf(Vector3 middle, Vector3 x, Vector3 y, Vector3 z, string material, int crowd)
        {
            var reach = Vector3.Abs(x) + Vector3.Abs(y) + Vector3.Abs(z);
            found.Add((new TreeBox(middle - reach, middle + reach), _numbers.Count, Box));
            _colored.Add((_numbers.Count, material));
            _numbers.AddRange([new Vector4(middle, lookOf(material).Packed), new Vector4(Vector3.Normalize(x), x.Length()), new Vector4(Vector3.Normalize(y), y.Length()), new Vector4(Vector3.Normalize(z), z.Length()), new Vector4(crowd >= 0 ? -1 - crowd : _faces.Count, 0, 0, 0)]);
            if (crowd >= 0)
            {
                return;
            }

            // To both sides along x, then y, then z. The shader counts the same way.
            foreach (var (to, a, b) in ((Vector3, Vector3, Vector3)[])[(x, y, z), (y, z, x), (z, x, y)])
            {
                for (var side = -1; side <= 1; side += 2)
                {
                    var on = middle + to * side;
                    _faces.Add(new Flat(Vector3.Normalize(to) * side, [on - a - b, on + a - b, on + a + b, on - a + b], null, [0, 1, 2, 0, 2, 3]));
                }
            }
        }

        void AddGround(HeightField ground, string material)
        {
            // The last corner is always one of them, so the border stays where it is.
            var step = Math.Max((int)MathF.Ceiling(Math.Max(ground.East, ground.South) / (float)MostGround), 1);
            var (east, south) = (Marks(ground.East), Marks(ground.South));
            var off = step == 1 ? 0 : Off();
            for (var i = 0; i + 1 < south.Count; i++)
            {
                for (var j = 0; j + 1 < east.Count; j++)
                {
                    var (a, b, c, d) = (ground.CornerAt(east[j], south[i]), ground.CornerAt(east[j + 1], south[i]), ground.CornerAt(east[j], south[i + 1]), ground.CornerAt(east[j + 1], south[i + 1]));
                    AddTriangle(a, c, d, Vector3.UnitY, material);
                    AddTriangle(a, d, b, Vector3.UnitY, material);
                }
            }

            _faces.Add(new Flat(Vector3.UnitY, [ground.CornerAt(0, 0), ground.CornerAt(ground.East, ground.South)], null, []) { Ground = ground, Off = off });

            List<int> Marks(int last)
            {
                var marks = new List<int>();
                for (var i = 0; i < last; i += step)
                {
                    marks.Add(i);
                }

                marks.Add(last);
                return marks;
            }

            // How much higher than the ground the simpler one is at most. Rays begin above that.
            float Off()
            {
                var most = 0f;
                for (var i = 0; i + 1 < south.Count; i++)
                {
                    for (var j = 0; j + 1 < east.Count; j++)
                    {
                        var high = Math.Max(Math.Max(ground.HeightOf(east[j], south[i]), ground.HeightOf(east[j + 1], south[i])), Math.Max(ground.HeightOf(east[j], south[i + 1]), ground.HeightOf(east[j + 1], south[i + 1])));
                        for (var k = south[i]; k <= south[i + 1]; k++)
                        {
                            for (var l = east[j]; l <= east[j + 1]; l++)
                            {
                                most = Math.Max(most, high - ground.HeightOf(l, k));
                            }
                        }
                    }
                }

                return most;
            }
        }
    }

    private static bool IsParallel(Vector3[] four)
    {
        return Vector3.DistanceSquared(four[0] + four[2], four[1] + four[3]) < 1e-9f;
    }

    // Its middle and half of its sides, when faces are those of a plain box that has one look.
    private static (Vector3 Middle, Vector3 X, Vector3 Y, Vector3 Z)? BoxOf(SceneFace[] faces, Vector3[] points, Func<string, SolidLook> lookOf)
    {
        if (faces.Length != 6 || points.Length != 8 || faces.Any(face => face.IsMarker || face.Normals != null || face.Corners.Length != 4) || faces.Any(face => face.Material != faces[0].Material && lookOf(face.Material) != lookOf(faces[0].Material)))
        {
            return null;
        }

        var middle = points.Aggregate((sum, point) => sum + point) / 8;
        var ways = new List<Vector3>();
        foreach (var face in faces)
        {
            if (ways.TrueForAll(way => Math.Abs(Vector3.Dot(way, face.Normal)) < 1e-3f))
            {
                ways.Add(face.Normal);
            }
        }

        if (ways.Count != 3)
        {
            return null;
        }

        var half = new Vector3(Reach(0), Reach(1), Reach(2));
        foreach (var point in points)
        {
            for (var i = 0; i < 3; i++)
            {
                if (Math.Abs(Math.Abs(Vector3.Dot(point - middle, ways[i])) - half[i]) > 2e-4f)
                {
                    return null;
                }
            }
        }

        return half.X > 1e-5f && half.Y > 1e-5f && half.Z > 1e-5f ? (middle, ways[0] * half.X, ways[1] * half.Y, ways[2] * half.Z) : null;

        float Reach(int axis)
        {
            return points.Max(point => Vector3.Dot(point - middle, ways[axis]));
        }
    }

    // Which crowd a box belongs to, or -1. Each gets a face of its own kind: no face at all, but a light for every direction.
    private int[]? Crowds(SceneBox[] boxes)
    {
        var small = Array.ConvertAll(boxes, box => Math.Max(box.Size.X, Math.Max(box.Size.Y, box.Size.Z)) < SmallThing);
        if (small.Count(isSmall => isSmall) < Many)
        {
            return null;
        }

        var (cells, crowds) = (new Dictionary<(int, int, int), int>(), new int[boxes.Length]);
        var around = new List<TreeBox>();
        for (var i = 0; i < boxes.Length; i++)
        {
            crowds[i] = -1;
            if (!small[i])
            {
                continue;
            }

            var middle = boxes[i].Center;
            var cell = ((int)MathF.Floor(middle.X / Crowd), (int)MathF.Floor(middle.Y / Crowd), (int)MathF.Floor(middle.Z / Crowd));
            if (!cells.TryGetValue(cell, out crowds[i]))
            {
                cells.Add(cell, crowds[i] = around.Count);
                around.Add(TreeBox.None);
            }

            var half = new Vector3(boxes[i].Size.Length() * 0.5f);
            around[crowds[i]] = around[crowds[i]].With(new TreeBox(middle - half, middle + half));
        }

        _faces.AddRange(around.Select(box => new Flat(default, [box.Min, box.Max], null, []) { IsCrowd = true }));
        return crowds;
    }

    private void Lay(float spacing)
    {
        var (faces, places) = (new List<Vector4>(), new List<Vector4>());
        var near = new Neighbours(places, spacing * Together);
        _solid = _numbers.Count;
        foreach (var face in _faces)
        {
            face.Lay(spacing, faces, places, near);
        }

        near.Settle();
        Places = places.Count;
        _numbers[0] = new Vector4(places.Count, _numbers.Count, _numbers.Count + faces.Count, Lift + _faces.Select(face => face.Off).DefaultIfEmpty().Max());
        _numbers.AddRange(faces);
        _numbers.AddRange(places);
        _numbers.AddRange(Nets(faces, places.Count));
        Numbers = [.. _numbers];
        _numbers.Clear();
        _numbers.TrimExcess();
    }

    // Where in its net each place is, two of them in one: how many places a row has and which of them it is, then how many rows and which. 0 for one without a net.
    private static Vector4[] Nets(List<Vector4> faces, int places)
    {
        var nets = new Vector4[(places + 1) / 2];
        for (var i = 0; i < faces.Count; i += 4)
        {
            var (first, wide, high) = ((int)faces[i].W, (int)faces[i + 1].W + 1, (int)faces[i + 2].W + 1);
            if (faces[i + 1].W < 0 || Math.Max(wide, high) > MostInNet)
            {
                continue;
            }

            for (var j = 0; j < wide * high; j++)
            {
                var (x, y) = ((wide * MostInNet) + (j % wide), (high * MostInNet) + (j / wide));
                ref var both = ref nets[(first + j) / 2];
                both = (first + j) % 2 == 0 ? both with { X = x, Y = y } : both with { Z = x, W = y };
            }
        }

        return nets;
    }

    // Finds places that are so near to each other that one of them is enough.
    private sealed class Neighbours(List<Vector4> places, float reach)
    {
        private readonly Dictionary<(int, int, int), List<Shared>> _cells = [];

        /// <summary>The number of a place there, which may be new.</summary>
        public int At(Vector3 on, Vector3 looks)
        {
            // Cells are twice as wide as that, so what is near enough is in one of the eight around the corner that is nearest.
            var (x, y, z) = (CellOf(on.X - reach), CellOf(on.Y - reach), CellOf(on.Z - reach));
            var (best, nearest) = ((Shared?)null, reach * reach);
            for (var i = 0; i < 8; i++)
            {
                if (!_cells.TryGetValue((x + (i & 1), y + ((i >> 1) & 1), z + (i >> 2)), out var there))
                {
                    continue;
                }

                foreach (var shared in there)
                {
                    var away = shared.All[0].On - on;
                    if (away.LengthSquared() < nearest && Vector3.Dot(shared.All[0].Looks, looks) > SameWay && Math.Abs(Vector3.Dot(away, looks)) < reach * SameHeight)
                    {
                        (best, nearest) = (shared, away.LengthSquared());
                    }
                }
            }

            if (best == null)
            {
                var own = (CellOf(on.X), CellOf(on.Y), CellOf(on.Z));
                if (!_cells.TryGetValue(own, out var cell))
                {
                    _cells.Add(own, cell = []);
                }

                cell.Add(best = new Shared(places.Count, []));
                places.Add(default);
            }

            best.All.Add((on, looks));
            return best.Number;

            int CellOf(float at)
            {
                return (int)MathF.Floor(at / (reach * 2));
            }
        }

        /// <summary>Puts each into the middle of all that share it. The first of them may be in a corner, and then it would be dark for the others as well.</summary>
        public void Settle()
        {
            foreach (var (number, all) in _cells.Values.SelectMany(cell => cell))
            {
                var middle = all.Aggregate(Vector3.Zero, (sum, one) => sum + one.On) / all.Count;
                var on = all.MinBy(one => Vector3.DistanceSquared(one.On, middle)).On;
                places[number] = new Vector4(on, PackedNormal.Of(Vector3.Normalize(all.Aggregate(Vector3.Zero, (sum, one) => sum + one.Looks))));
            }
        }

        private sealed record Shared(int Number, List<(Vector3 On, Vector3 Looks)> All);
    }

    /// <summary>A flat face: its corners in the order around it, for something round where it looks at each of them, and triangles of those corners.</summary>
    private sealed class Flat(Vector3 normal, Vector3[] points, Vector3[]? normals, int[] triangles)
    {
        // At the border of a face there is often a wall.
        private const float Inset = 0.01f;

        // A side that is so much shorter than the distance between places has one in its middle instead of one at both ends.
        private const float Short = 0.4f;

        private Vector3 _u, _v, _origin;
        private Vector2 _size;
        private bool _isWhole;

        public HeightField? Ground
        {
            get;
            init;
        }

        public float Off
        {
            get;
            init;
        }

        public bool IsCrowd
        {
            get;
            init;
        }

        private (int Across, int Along) Cells(float spacing)
        {
            Measure();
            return (Of(_size.X), Of(_size.Y));

            int Of(float length)
            {
                return length < spacing * Short && normals == null ? 0 : Math.Max((int)MathF.Ceiling((length / spacing) - 0.01f), 1);
            }
        }

        private void Measure()
        {
            if (_size != default)
            {
                return;
            }

            if (Ground != null)
            {
                (_u, _v, _origin, _size) = (Vector3.UnitX, Vector3.UnitZ, points[0] with { Y = 0 }, new Vector2(points[1].X - points[0].X, points[1].Z - points[0].Z));
                return;
            }

            var longest = 0f;
            for (var i = 0; i < points.Length; i++)
            {
                var edge = points[(i + 1) % points.Length] - points[i];
                if (edge.Length() > longest * 1.0001f)
                {
                    (longest, _u) = (edge.Length(), Vector3.Normalize(edge));
                }
            }

            _v = Vector3.Normalize(Vector3.Cross(normal, _u));
            var (low, high) = (new Vector2(float.PositiveInfinity), new Vector2(float.NegativeInfinity));
            foreach (var point in points)
            {
                var at = new Vector2(Vector3.Dot(point, _u), Vector3.Dot(point, _v));
                (low, high) = (Vector2.Min(low, at), Vector2.Max(high, at));
            }

            _size = Vector2.Max(high - low, new Vector2(1e-5f));
            _origin = _u * low.X + _v * low.Y + normal * Vector3.Dot(points[0], normal);
            // Four corners that are all at a corner of the net: everything in the net is on the face.
            _isWhole = points.Length == 4 && normals == null && Array.TrueForAll(points, point => IsBorder(Vector3.Dot(point, _u) - low.X, _size.X) && IsBorder(Vector3.Dot(point, _v) - low.Y, _size.Y));

            static bool IsBorder(float at, float size)
            {
                return Math.Min(Math.Abs(at), Math.Abs(at - size)) < 1e-4f;
            }
        }

        /// <summary>Adds four numbers for the face and one for each of its places.</summary>
        public void Lay(float spacing, List<Vector4> faces, List<Vector4> places, Neighbours near)
        {
            if (IsCrowd)
            {
                faces.AddRange([new Vector4(default, places.Count), new Vector4(default, -1), new Vector4(default, -1), new Vector4(default, Lift)]);
                var (middle, half) = ((points[0] + points[1]) * 0.5f, (points[1] - points[0]) * 0.5f);
                foreach (var way in (Vector3[])[Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ])
                {
                    places.Add(new Vector4(middle + (way * half), PackedNormal.Of(way)));
                    places.Add(new Vector4(middle - (way * half), PackedNormal.Of(-way)));
                }

                return;
            }

            var (across, along) = Cells(spacing);
            var isShared = across <= 1 && along <= 1 && Ground == null;
            var step = new Vector2(_size.X / Math.Max(across, 1), _size.Y / Math.Max(along, 1));
            if (isShared)
            {
                // The numbers of all four are in it, because they are anywhere.
                Span<int> four = stackalloc int[4];
                for (var i = 0; i < 4; i++)
                {
                    var (on, looks) = PlaceAt(i & 1, i >> 1);
                    four[i] = near.At(on, looks);
                }

                faces.AddRange([new Vector4(_origin, four[0]), new Vector4(_u / _size.X, -2 - four[1]), new Vector4(_v / _size.Y, four[2]), new Vector4(normal, four[3])]);
                return;
            }

            faces.AddRange([new Vector4(_origin, places.Count), new Vector4(_u / step.X, across), new Vector4(_v / step.Y, along), new Vector4(Ground != null ? Vector3.UnitY : normal, Lift + Off)]);
            for (var j = 0; j <= along; j++)
            {
                for (var i = 0; i <= across; i++)
                {
                    var (on, looks) = PlaceAt(i, j);
                    places.Add(new Vector4(on, PackedNormal.Of(looks)));
                }
            }

            (Vector3, Vector3) PlaceAt(int i, int j)
            {
                var inset = Math.Min(Inset, Math.Min(_size.X, _size.Y) * 0.1f);
                var (x, y) = (across == 0 ? _size.X * 0.5f : Math.Clamp(i * step.X, inset, _size.X - inset), along == 0 ? _size.Y * 0.5f : Math.Clamp(j * step.Y, inset, _size.Y - inset));
                return Ground != null ? OnGround(Ground, _origin.X + x, _origin.Z + y) : _isWhole ? (_origin + (_u * x) + (_v * y), normal) : Nearest(_origin + (_u * x) + (_v * y), inset);
            }
        }

        private static (Vector3 Point, Vector3 Normal) OnGround(HeightField ground, float x, float z)
        {
            var size = ground.Heights.CellSize;
            var height = Height(x, z);
            return (new Vector3(x, height, z), Vector3.Normalize(new Vector3(Height(x - size, z) - Height(x + size, z), 2 * size, Height(x, z - size) - Height(x, z + size))));

            // Corners are in the middles of cells, and on the border.
            float Height(float atX, float atZ)
            {
                var (e, s) = (Math.Clamp(((atX - ground.XOf(0)) / size) + 0.5f, 0, ground.East), Math.Clamp(((atZ - ground.ZOf(0)) / size) + 0.5f, 0, ground.South));
                var (i, j) = (Math.Min((int)e, ground.East - 1), Math.Min((int)s, ground.South - 1));
                var north = ground.HeightOf(i, j) + ((ground.HeightOf(i + 1, j) - ground.HeightOf(i, j)) * (e - i));
                var south = ground.HeightOf(i, j + 1) + ((ground.HeightOf(i + 1, j + 1) - ground.HeightOf(i, j + 1)) * (e - i));
                return north + ((south - north) * (s - j));
            }
        }

        private (Vector3 Point, Vector3 Normal) Nearest(Vector3 at, float inset)
        {
            var (best, on, looks) = (float.MaxValue, at, normal);
            for (var i = 0; i < triangles.Length; i += 3)
            {
                var (a, b, c) = (triangles[i], triangles[i + 1], triangles[i + 2]);
                var parts = NearestOf(at, points[a], points[b], points[c]);
                var point = points[a] * parts.X + points[b] * parts.Y + points[c] * parts.Z;
                var away = Vector3.DistanceSquared(point, at);
                if (away >= best)
                {
                    continue;
                }

                (best, on) = (away, point);
                if (normals != null)
                {
                    looks = Vector3.Normalize(normals[a] * parts.X + normals[b] * parts.Y + normals[c] * parts.Z);
                }

                if (away < 1e-10f)
                {
                    return (on, looks);
                }
            }

            // Away from the border as well, as far as there is room.
            var into = points.Aggregate((sum, point) => sum + point) / points.Length - on;
            return (on + into * Math.Min(1, inset / Math.Max(into.Length(), 1e-6f)), looks);
        }

        // How much of each corner is in the point of a triangle that is nearest (Ericson, "Real-Time Collision Detection", 5.1.5).
        private static Vector3 NearestOf(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            var (ab, ac, ap) = (b - a, c - a, p - a);
            var (d1, d2) = (Vector3.Dot(ab, ap), Vector3.Dot(ac, ap));
            if (d1 <= 0 && d2 <= 0)
            {
                return new Vector3(1, 0, 0);
            }

            var bp = p - b;
            var (d3, d4) = (Vector3.Dot(ab, bp), Vector3.Dot(ac, bp));
            if (d3 >= 0 && d4 <= d3)
            {
                return new Vector3(0, 1, 0);
            }

            var vc = (d1 * d4) - (d3 * d2);
            if (vc <= 0 && d1 >= 0 && d3 <= 0)
            {
                return new Vector3(1 - (d1 / (d1 - d3)), d1 / (d1 - d3), 0);
            }

            var cp = p - c;
            var (d5, d6) = (Vector3.Dot(ab, cp), Vector3.Dot(ac, cp));
            if (d6 >= 0 && d5 <= d6)
            {
                return new Vector3(0, 0, 1);
            }

            var vb = (d5 * d2) - (d1 * d6);
            if (vb <= 0 && d2 >= 0 && d6 <= 0)
            {
                return new Vector3(1 - (d2 / (d2 - d6)), 0, d2 / (d2 - d6));
            }

            var va = (d3 * d6) - (d5 * d4);
            if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0)
            {
                var part = (d4 - d3) / (d4 - d3 + (d5 - d6));
                return new Vector3(0, 1 - part, part);
            }

            var all = va + vb + vc;
            return new Vector3(va / all, vb / all, vc / all);
        }
    }
}
