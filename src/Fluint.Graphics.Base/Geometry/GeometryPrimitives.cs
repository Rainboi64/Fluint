using System;
using Fluint.Layer.Editor.Tools.Sketching;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.Base.Geometry;

public static class GeometryPrimitives
{
    public static IGeometryMesh Box(IGeometryMeshBuilder b, Vector3 size)
    {
        var hx = size.X / 2f;
        var hy = size.Y / 2f;
        var hz = size.Z / 2f;

        return b
            .Vertex(new Vector3(-hx, -hy, -hz))
            .Vertex(new Vector3( hx, -hy, -hz))
            .Vertex(new Vector3( hx, -hy,  hz))
            .Vertex(new Vector3(-hx, -hy,  hz))
            .Vertex(new Vector3(-hx,  hy, -hz))
            .Vertex(new Vector3( hx,  hy, -hz))
            .Vertex(new Vector3( hx,  hy,  hz))
            .Vertex(new Vector3(-hx,  hy,  hz))
            .Face(0, 3, 2, 1)
            .Face(4, 5, 6, 7)
            .Face(0, 1, 5, 4)
            .Face(2, 3, 7, 6)
            .Face(0, 4, 7, 3)
            .Face(1, 2, 6, 5)
            .Build();
    }

    public static IGeometryMesh Cylinder(IGeometryMeshBuilder b, float radius, float height, int segments)
    {
        var half = height / 2f;
        for (var i = 0; i < segments; i++)
        {
            var angle = 2f * MathF.PI * i / segments;
            b.Vertex(new Vector3(MathF.Cos(angle) * radius, -half, MathF.Sin(angle) * radius));
        }
        for (var i = 0; i < segments; i++)
        {
            var angle = 2f * MathF.PI * i / segments;
            b.Vertex(new Vector3(MathF.Cos(angle) * radius, half, MathF.Sin(angle) * radius));
        }

        for (var i = 0; i < segments; i++)
        {
            var next = (i + 1) % segments;
            b.Face(i, next, segments + next, segments + i);
        }

        for (var i = 1; i < segments - 1; i++)
            b.Face(0, i + 1, i);

        for (var i = 1; i < segments - 1; i++)
            b.Face(segments, segments + i, segments + i + 1);

        return b.Build();
    }

    public static IGeometryMesh Sphere(IGeometryMeshBuilder b, float radius, int segments)
    {
        var rings = segments / 2;

        for (var r = 0; r <= rings; r++)
        {
            var phi = MathF.PI * r / rings;
            for (var s = 0; s < segments; s++)
            {
                var theta = 2f * MathF.PI * s / segments;
                b.Vertex(new Vector3(
                    radius * MathF.Sin(phi) * MathF.Cos(theta),
                    radius * MathF.Cos(phi),
                    radius * MathF.Sin(phi) * MathF.Sin(theta)));
            }
        }

        for (var r = 0; r < rings; r++)
        {
            for (var s = 0; s < segments; s++)
            {
                var next = (s + 1) % segments;
                b.Face(
                    r * segments + s,
                    r * segments + next,
                    (r + 1) * segments + next,
                    (r + 1) * segments + s);
            }
        }

        return b.Build();
    }

    public static IGeometryMesh FromSketch(IGeometryMeshBuilder b, ISketch sketch, float depth)
    {
        var verts = sketch.Vertices;
        var half = depth / 2f;

        for (var i = 0; i < verts.Length; i += 2)
            b.Vertex(verts[i] - new Vector3(0, 0, half));
        for (var i = 0; i < verts.Length; i += 2)
            b.Vertex(verts[i] + new Vector3(0, 0, half));

        var n = verts.Length / 2;
        for (var i = 0; i < n; i++)
        {
            var next = (i + 1) % n;
            b.Face(i, next, n + next, n + i);
        }

        for (var i = 1; i < n - 1; i++)
            b.Face(0, i + 1, i);

        for (var i = 1; i < n - 1; i++)
            b.Face(n, n + i, n + i + 1);

        return b.Build();
    }
}
