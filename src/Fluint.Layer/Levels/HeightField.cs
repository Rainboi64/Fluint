//
// HeightField.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Threading;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels;

/// <summary>The form of a <see cref="HeightSurface" />. Whoever draws it, stands on it or collides with it asks here, so all of them mean the same.</summary>
/// <remarks>
///     <para>
///         It has a corner over the middle of every cell, exactly as high as the cell says, and one more row on each side at the edge of the grid. Corners are counted from 0 to <see cref="East" /> and
///         <see cref="South" />. Between four of them are two triangles, cut from the north-west to the south-east.
///     </para>
///     <para>It reads the cells as they are at that moment, so it is not asked while they are changed.</para>
/// </remarks>
public sealed class HeightField
{
    private readonly float _bottom;
    private readonly float[]? _numbers;
    private readonly (long Version, float Least, float Most)[] _ranges;
    private readonly Lock _gate = new(); // Several scripts can ask at once.
    private Range? _range;

    /// <param name="field">Of a flat grid.</param>
    public HeightField(LevelField field)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (field.Info.Up != 1)
        {
            throw new ArgumentException("Only a flat grid can be a surface.", nameof(field));
        }

        (Field, _bottom, _numbers) = (field, field.Info.At.Y, field.Cells as float[]);
        _ranges = new (long, float, float)[field.Tiles.Count];
        Array.Fill(_ranges, (-1, 0, 0));
    }

    public LevelField Field
    {
        get;
    }

    /// <summary>The number of the last corner to the east. There is one more than this.</summary>
    public int East => Field.Info.East + 1;

    /// <summary>The number of the last corner to the south.</summary>
    public int South => Field.Info.South + 1;

    /// <summary>The cell that a corner has its values from.</summary>
    public int CellOf(int east, int south)
    {
        return Math.Clamp(east - 1, 0, Field.Info.East - 1) + Field.Info.East * Math.Clamp(south - 1, 0, Field.Info.South - 1);
    }

    public float HeightOf(int east, int south)
    {
        var cell = CellOf(east, south);
        return _bottom + (_numbers != null ? _numbers[cell] : (float)Field[cell]);
    }

    public Vector3 CornerAt(int east, int south)
    {
        return new Vector3(XOf(east), HeightOf(east, south), ZOf(south));
    }

    public float XOf(int east)
    {
        return Field.Info.At.X + Along(east, Field.Info.East) * Field.Info.CellSize;
    }

    public float ZOf(int south)
    {
        return Field.Info.At.Z + Along(south, Field.Info.South) * Field.Info.CellSize;
    }

    /// <summary>Where the surface looks at a corner, smooth over the ones around it.</summary>
    public Vector3 NormalAt(int east, int south)
    {
        var (west, right) = (Math.Max(east - 1, 0), Math.Min(east + 1, East));
        var (north, below) = (Math.Max(south - 1, 0), Math.Min(south + 1, South));
        return Vector3.Normalize(new Vector3((HeightOf(west, south) - HeightOf(right, south)) / (XOf(right) - XOf(west)), 1, (HeightOf(east, north) - HeightOf(east, below)) / (ZOf(below) - ZOf(north))));
    }

    /// <summary>The box around it.</summary>
    public LevelBounds Bounds
    {
        get
        {
            var range = Volatile.Read(ref _range);
            if (range?.Version != Field.Version)
            {
                var (least, most) = (float.MaxValue, float.MinValue);
                for (var tile = 0; tile < _ranges.Length; tile++)
                {
                    var (low, high) = RangeOf(tile);
                    (least, most) = (Math.Min(least, low), Math.Max(most, high));
                }

                Volatile.Write(ref _range, range = new Range(Field.Version, least, most));
            }

            return new LevelBounds(new Vector3(XOf(0), range.Least, ZOf(0)), new Vector3(XOf(East), range.Most, ZOf(South)));
        }
    }

    /// <summary>The lowest and the highest cell of a tile, in metres in the level. Calculated again only when something in the tile has changed.</summary>
    public (float Least, float Most) RangeOf(int tile)
    {
        lock (_gate)
        {
            if (_ranges[tile].Version != Field.Tiles[tile])
            {
                var (least, most) = (float.MaxValue, float.MinValue);
                var (east, south, width, depth) = Field.RangeOf(tile);
                for (var z = south; z < south + depth; z++)
                {
                    for (var cell = east + Field.Info.East * z; cell < east + width + Field.Info.East * z; cell++)
                    {
                        var height = _numbers != null ? _numbers[cell] : (float)Field[cell];
                        (least, most) = (Math.Min(least, height), Math.Max(most, height));
                    }
                }

                _ranges[tile] = (Field.Tiles[tile], _bottom + least, _bottom + most);
            }

            return (_ranges[tile].Least, _ranges[tile].Most);
        }
    }

    /// <summary>The lowest and the highest place of the surface above and below a box, or null when the box is beside it.</summary>
    public (float Least, float Most)? RangeIn(LevelBounds box)
    {
        var (west, east) = (Math.Max(box.Min.X, XOf(0)), Math.Min(box.Max.X, XOf(East)));
        var (north, south) = (Math.Max(box.Min.Z, ZOf(0)), Math.Min(box.Max.Z, ZOf(South)));
        if (west > east || north > south)
        {
            return null;
        }

        var (least, most) = (float.MaxValue, float.MinValue);
        TryCorner(west, Field.Info.At.X, Field.Info.East, out var first, out _);
        TryCorner(east, Field.Info.At.X, Field.Info.East, out var last, out _);
        TryCorner(north, Field.Info.At.Z, Field.Info.South, out var top, out _);
        TryCorner(south, Field.Info.At.Z, Field.Info.South, out var bottom, out _);

        // Every corner in the box, and where the lines between corners go out of it.
        for (var z = top; z <= bottom + 1; z++)
        {
            for (var x = first; x <= last + 1; x++)
            {
                var height = Under(new Vector3(Math.Clamp(XOf(x), west, east), 0, Math.Clamp(ZOf(z), north, south)))!.Value.Position.Y;
                (least, most) = (Math.Min(least, height), Math.Max(most, height));
            }
        }

        return (least, most);
    }

    /// <summary>The place of the surface straight above or below a point, and where it looks there. Null beside the grid.</summary>
    public SurfacePoint? Under(Vector3 point)
    {
        if (!TryCorner(point.X, Field.Info.At.X, Field.Info.East, out var east, out var right) || !TryCorner(point.Z, Field.Info.At.Z, Field.Info.South, out var south, out var down))
        {
            return null;
        }

        var (a, d) = (HeightOf(east, south), HeightOf(east + 1, south + 1));
        var isEast = right >= down;
        var b = isEast ? HeightOf(east + 1, south) : HeightOf(east, south + 1);
        var height = isEast ? a + (b - a) * right + (d - b) * down : a + (b - a) * down + (d - b) * right;
        return new SurfacePoint(new Vector3(point.X, height, point.Z), FaceNormal(east, south, isEast));
    }

    /// <summary>As <see cref="ISurface.Find" />: the nearest place, or the one straight ahead or behind that faces a direction.</summary>
    public SurfacePoint? Find(Vector3 point, Vector3 along)
    {
        if (along == Vector3.Zero)
        {
            return Nearest(point);
        }

        var direction = Vector3.Normalize(along);
        if (Math.Abs(direction.X) + Math.Abs(direction.Z) < 1e-6f)
        {
            return direction.Y > 0 ? Under(point) : null;
        }

        // Behind it is met from the front. Ahead it is met from the back, so there it is looked for on the way back from the other side.
        SurfacePoint? found = Raycast(point, -direction, out var behind, out var normal) ? new SurfacePoint(point - direction * behind, normal) : null;
        var far = Bounds is var box ? (box.Center - point).Length() + box.Size.Length() : 0;
        if (Raycast(point + direction * far, -direction, out var back, out var facing) && far - back is >= 0 and var ahead && (found == null || ahead < behind))
        {
            found = new SurfacePoint(point + direction * ahead, facing);
        }

        return found;
    }

    /// <summary>The place that is nearest to a point.</summary>
    public SurfacePoint Nearest(Vector3 point)
    {
        // Straight above or below there is one, or at the edge. Nothing farther away than that has to be looked at.
        var inside = new Vector3(Math.Clamp(point.X, XOf(0), XOf(East)), point.Y, Math.Clamp(point.Z, ZOf(0), ZOf(South)));
        var best = Under(inside)!.Value;
        var distance = (best.Position - point).Length();
        TryCorner(inside.X, Field.Info.At.X, Field.Info.East, out var middle, out _);
        TryCorner(inside.Z, Field.Info.At.Z, Field.Info.South, out var row, out _);
        for (var ring = 0; ring <= Math.Max(East, South) && (ring - 1.5f) * Field.Info.CellSize < distance; ring++)
        {
            for (var south = Math.Max(0, row - ring); south <= Math.Min(South - 1, row + ring); south++)
            {
                var isEnd = south == row - ring || south == row + ring;
                for (var east = middle - ring; east <= middle + ring; east += isEnd || ring == 0 ? 1 : 2 * ring)
                {
                    if (east < 0 || east >= East)
                    {
                        continue;
                    }

                    for (var half = 0; half < 2; half++)
                    {
                        var isEast = half == 0;
                        var at = NearestIn(point, CornerAt(east, south), isEast ? CornerAt(east + 1, south) : CornerAt(east, south + 1), CornerAt(east + 1, south + 1));
                        if ((at - point).Length() is var away && away < distance)
                        {
                            (best, distance) = (new SurfacePoint(at, FaceNormal(east, south, isEast)), away);
                        }
                    }
                }
            }
        }

        return best;
    }

    // In a triangle.
    private static Vector3 NearestIn(Vector3 point, Vector3 a, Vector3 b, Vector3 c)
    {
        var (side, other, from) = (b - a, c - a, point - a);
        var (d1, d2) = (Vector3.Dot(side, from), Vector3.Dot(other, from));
        if (d1 <= 0 && d2 <= 0)
        {
            return a;
        }

        var (d3, d4) = (Vector3.Dot(side, point - b), Vector3.Dot(other, point - b));
        if (d3 >= 0 && d4 <= d3)
        {
            return b;
        }

        var ofC = d1 * d4 - d3 * d2;
        if (ofC <= 0 && d1 >= 0 && d3 <= 0)
        {
            return a + side * (d1 / (d1 - d3));
        }

        var (d5, d6) = (Vector3.Dot(side, point - c), Vector3.Dot(other, point - c));
        if (d6 >= 0 && d5 <= d6)
        {
            return c;
        }

        var ofB = d5 * d2 - d1 * d6;
        if (ofB <= 0 && d2 >= 0 && d6 <= 0)
        {
            return a + other * (d2 / (d2 - d6));
        }

        var ofA = d3 * d6 - d5 * d4;
        if (ofA <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0)
        {
            return b + (c - b) * ((d4 - d3) / (d4 - d3 + (d5 - d6)));
        }

        var all = ofA + ofB + ofC;
        return a + side * (ofB / all) + other * (ofC / all);
    }

    /// <summary>The first place where a ray meets the upper side.</summary>
    /// <param name="from">Where it starts.</param>
    /// <param name="direction">Where it goes, of any length.</param>
    /// <param name="distance">How far, in lengths of <paramref name="direction" />.</param>
    /// <param name="normal">Where the surface looks there.</param>
    public bool Raycast(Vector3 from, Vector3 direction, out float distance, out Vector3 normal)
    {
        (distance, normal) = (0, Vector3.UnitY);
        var box = Bounds;
        double near = 0, far = double.MaxValue;
        if (!Cut(from.X, direction.X, box.Min.X, box.Max.X, ref near, ref far) || !Cut(from.Y, direction.Y, box.Min.Y - 0.001, box.Max.Y + 0.001, ref near, ref far)
            || !Cut(from.Z, direction.Z, box.Min.Z, box.Max.Z, ref near, ref far))
        {
            return false;
        }

        // From square to square, in the order in which the ray goes over them.
        var at = near;
        for (var guard = 0; guard <= 2 * (East + South) + 4 && at <= far; guard++)
        {
            var inside = at + 1e-7 * Math.Max(1, at);
            TryCorner((float)Math.Clamp(from.X + inside * direction.X, box.Min.X, box.Max.X), Field.Info.At.X, Field.Info.East, out var east, out _);
            TryCorner((float)Math.Clamp(from.Z + inside * direction.Z, box.Min.Z, box.Max.Z), Field.Info.At.Z, Field.Info.South, out var south, out _);
            var next = Math.Min(Leaves(from.X, direction.X, XOf(east), XOf(east + 1)), Leaves(from.Z, direction.Z, ZOf(south), ZOf(south + 1)));
            var best = double.MaxValue;
            for (var half = 0; half < 2; half++)
            {
                if (Meets(from, direction, east, south, half == 0, out var hit, out var facing) && hit < best)
                {
                    (best, normal) = (hit, facing);
                }
            }

            if (best < double.MaxValue)
            {
                distance = (float)best;
                return true;
            }

            at = next > at ? next : inside;
        }

        return false;
    }

    private bool Meets(Vector3 from, Vector3 direction, int east, int south, bool isEast, out double distance, out Vector3 normal)
    {
        distance = 0;
        var (a, d) = (CornerAt(east, south), CornerAt(east + 1, south + 1));
        normal = FaceNormal(east, south, isEast);
        var falling = (double)Vector3.Dot(direction, normal);
        if (falling >= 0)
        {
            return false; // From below it is open.
        }

        distance = Vector3.Dot(a - from, normal) / falling;
        if (distance < 0)
        {
            return false;
        }

        // Seen from above a triangle is half of a rectangle.
        var (x, z) = (from.X + distance * direction.X, from.Z + distance * direction.Z);
        const double edge = 1e-5;
        var (right, down) = ((x - a.X) / (d.X - a.X), (z - a.Z) / (d.Z - a.Z));
        return right >= -edge && right <= 1 + edge && down >= -edge && down <= 1 + edge && (isEast ? right >= down - edge : down >= right - edge);
    }

    private Vector3 FaceNormal(int east, int south, bool isEast)
    {
        var (a, d) = (HeightOf(east, south), HeightOf(east + 1, south + 1));
        var b = isEast ? HeightOf(east + 1, south) : HeightOf(east, south + 1);
        var (x, z) = isEast ? (b - a, d - b) : (d - b, b - a);
        return Vector3.Normalize(new Vector3(-x / (XOf(east + 1) - XOf(east)), 1, -z / (ZOf(south + 1) - ZOf(south))));
    }

    private static float Along(int corner, int count)
    {
        return Math.Clamp(corner - 0.5f, 0, count);
    }

    // The square between two rows of corners that a coordinate is in, and how far into it from 0 to 1.
    private bool TryCorner(float value, float start, int count, out int corner, out float part)
    {
        var cells = ((double)value - start) / Field.Info.CellSize;
        corner = Math.Clamp((int)Math.Floor(cells + 0.5), 0, count);
        var (from, to) = (Along(corner, count), Along(corner + 1, count));
        part = (float)Math.Clamp((cells - from) / (to - from), 0, 1);
        return cells >= -1e-6 && cells <= count + 1e-6;
    }

    private static bool Cut(double from, double along, double least, double most, ref double near, ref double far)
    {
        if (Math.Abs(along) < 1e-12)
        {
            return from >= least && from <= most;
        }

        var (a, b) = ((least - from) / along, (most - from) / along);
        near = Math.Max(near, Math.Min(a, b));
        far = Math.Min(far, Math.Max(a, b));
        return near <= far;
    }

    private static double Leaves(double from, double along, double least, double most)
    {
        return Math.Abs(along) < 1e-12 ? double.MaxValue : ((along > 0 ? most : least) - from) / along;
    }

    private sealed record Range(long Version, float Least, float Most);
}
