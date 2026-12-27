//
// ColumnsOneByOne.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Levels.Tests;

/// <summary>
///     What two solids share, calculated slowly and in another way than Fluint does it: every column of one is cut down, plane by plane, with every column of
///     the other. Fluint did it like this until December 2026. The quick way has to give the same.
/// </summary>
internal static class ColumnsOneByOne
{
    /// <summary>As <see cref="SolidRelationInfo.OverlapVolume" />, but not rounded.</summary>
    public static double SharedVolume(ISolidTriangulator triangulator, Solid first, Pose firstPose, Solid second, Pose secondPose)
    {
        var (a, b) = (Triangles(triangulator, first, firstPose), Triangles(triangulator, second, secondPose));
        var shared = SharedVolume(a, b);
        var smaller = Math.Min(a.Sum(t => t.AreaVector.Length), b.Sum(t => t.AreaVector.Length));
        return shared > smaller / 2 * Solid.Tolerance ? shared : 0;
    }

    private static List<Triangle> Triangles(ISolidTriangulator triangulator, Solid solid, Pose pose)
    {
        return
        [
            .. solid.Faces.SelectMany(face =>
            {
                var corners = solid.Corners(face).Select(pose.ToWorld).ToArray();
                return triangulator.Triangulate(solid, face).Chunk(3).Select(three => new Triangle(corners[three[0]], corners[three[1]], corners[three[2]]));
            })
        ];
    }

    private readonly record struct Triangle(Double3 A, Double3 B, Double3 C)
    {
        public Double3 AreaVector => Double3.Cross(B - A, C - A) / 2;
    }

    private static double SharedVolume(IReadOnlyList<Triangle> first, IReadOnlyList<Triangle> second)
    {
        var secondColumns = Columns(second);
        var total = 0.0;
        foreach (var a in Columns(first))
        {
            foreach (var b in secondColumns)
            {
                if (a.Min.X < b.Max.X && b.Min.X < a.Max.X && a.Min.Y < b.Max.Y && b.Min.Y < a.Max.Y
                    && a.Min.Z < b.Max.Z && b.Min.Z < a.Max.Z)
                {
                    total += a.Sign * b.Sign * ConvexVolume.Shared(a.Faces, b.Planes);
                }
            }
        }

        // A solid that faces inwards has the opposite signs; the volume is the same.
        return Math.Abs(total);
    }

    private static List<Column> Columns(IReadOnlyList<Triangle> triangles)
    {
        var ground = triangles.Min(t => Math.Min(t.A.Y, Math.Min(t.B.Y, t.C.Y)));
        var result = new List<Column>();
        foreach (var triangle in triangles)
        {
            var up = triangle.AreaVector.Y;
            if (Math.Abs(up) * (triangle.A.Y + triangle.B.Y + triangle.C.Y - 3 * ground) < 1e-12)
            {
                continue; // Upright, or at the very bottom: no volume.
            }

            // Bring all of them into the same winding; the sign is kept separately.
            Double3[] top = up > 0 ? [triangle.A, triangle.B, triangle.C] : [triangle.A, triangle.C, triangle.B];
            var bottom = Array.ConvertAll(top, p => p with { Y = ground });
            var faces = new List<Double3[]> { top, new[] { bottom[2], bottom[1], bottom[0] } };
            var down = new Double3(0, -1, 0);
            var planes = new List<SolidPlane>
            {
                SolidPlane.FromPointNormal(top[0], Double3.Cross(top[1] - top[0], top[2] - top[0])),
                SolidPlane.FromPointNormal(bottom[0], down)
            };
            for (var i = 0; i < 3; i++)
            {
                var next = (i + 1) % 3;
                faces.Add([top[i], bottom[i], bottom[next], top[next]]);
                planes.Add(SolidPlane.FromPointNormal(bottom[i], Double3.Cross(down, bottom[next] - bottom[i])));
            }

            result.Add(new Column(faces, planes, Math.Sign(up),
                new Double3(top.Min(p => p.X), ground, top.Min(p => p.Z)),
                new Double3(top.Max(p => p.X), top.Max(p => p.Y), top.Max(p => p.Z))));
        }

        return result;
    }

    private sealed record Column(List<Double3[]> Faces, List<SolidPlane> Planes, int Sign, Double3 Min, Double3 Max);
}

/// <summary>Cuts a convex body down with planes and measures what is left.</summary>
file static class ConvexVolume
{
    public static double Shared(List<Double3[]> body, List<SolidPlane> planes)
    {
        var faces = body.ConvertAll(face => face.ToList());
        foreach (var plane in planes)
        {
            CutOff(faces, plane);
            if (faces.Count < 4)
            {
                return 0;
            }
        }

        var origin = faces[0][0];
        return Math.Max(0, faces.Sum(face =>
            Double3.Dot(face[0] - origin, PolygonMath.AreaVector([.. face]))) / 3);
    }

    /// <summary>Removes what is in front of the plane and closes the body again.</summary>
    private static void CutOff(List<List<Double3>> faces, SolidPlane plane)
    {
        const double margin = 1e-10;
        if (faces.All(face => face.All(point => plane.DistanceTo(point) <= margin)))
        {
            return;
        }

        var rim = new List<Double3>();
        for (var i = faces.Count - 1; i >= 0; i--)
        {
            var kept = new List<Double3>();
            var face = faces[i];
            for (var j = 0; j < face.Count; j++)
            {
                var (here, next) = (face[j], face[(j + 1) % face.Count]);
                var (from, to) = (plane.DistanceTo(here), plane.DistanceTo(next));
                if (from <= margin)
                {
                    kept.Add(here);
                    if (from >= -margin)
                    {
                        rim.Add(here);
                    }
                }

                if ((from > margin && to < -margin) || (from < -margin && to > margin))
                {
                    var crossing = here + (next - here) * (from / (from - to));
                    kept.Add(crossing);
                    rim.Add(crossing);
                }
            }

            if (kept.Count >= 3)
            {
                faces[i] = kept;
            }
            else
            {
                faces.RemoveAt(i);
            }
        }

        if (faces.Count == 0 || rim.Count < 3)
        {
            return;
        }

        // The body is convex, so its cut surface is too: going around the middle by angle gives the outline.
        var middle = PolygonMath.Center([.. rim]);
        var (u, v) = PolygonMath.PlaneAxes(plane.Normal);
        faces.Add(rim.OrderBy(p => Math.Atan2(Double3.Dot(p - middle, v), Double3.Dot(p - middle, u))).ToList());
    }
}
