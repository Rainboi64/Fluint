using System;
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;

namespace Fluint.Graphics.RayTracer.Geometry;

public class Triangle : IHittable
{
    private readonly Vector3 _v0, _v1, _v2;
    private readonly Vector3 _normal;
    private readonly Materials.Material _material;

    public Triangle(Vector3 v0, Vector3 v1, Vector3 v2, Materials.Material material)
    {
        _v0 = v0; _v1 = v1; _v2 = v2;
        _normal = Vector3.Normalize(Vector3.Cross(v1 - v0, v2 - v0));
        _material = material;
    }

    public bool Hit(TracerRay ray, float tMin, float tMax, out HitRecord? record)
    {
        // Möller–Trumbore
        var edge1 = _v1 - _v0;
        var edge2 = _v2 - _v0;
        var h = Vector3.Cross(ray.Direction, edge2);
        float a = Vector3.Dot(edge1, h);

        if (MathF.Abs(a) < 1e-8f) { record = null; return false; }

        float f = 1f / a;
        var s = ray.Position - _v0;
        float u = f * Vector3.Dot(s, h);
        if (u < 0f || u > 1f) { record = null; return false; }

        var q = Vector3.Cross(s, edge1);
        float v = f * Vector3.Dot(ray.Direction, q);
        if (v < 0f || u + v > 1f) { record = null; return false; }

        float t = f * Vector3.Dot(edge2, q);
        if (t < tMin || t > tMax) { record = null; return false; }

        record = new HitRecord
        {
            T = t,
            Point = ray.At(t),
            Material = _material,
            U = u,
            V = v
        };
        record.SetFaceNormal(ray, _normal);
        return true;
    }

    public bool BoundingBox(float time0, float time1, out AABB box)
    {
        const float pad = 1e-4f;
        box = new AABB(
            new Vector3(
                MathF.Min(MathF.Min(_v0.X, _v1.X), _v2.X) - pad,
                MathF.Min(MathF.Min(_v0.Y, _v1.Y), _v2.Y) - pad,
                MathF.Min(MathF.Min(_v0.Z, _v1.Z), _v2.Z) - pad),
            new Vector3(
                MathF.Max(MathF.Max(_v0.X, _v1.X), _v2.X) + pad,
                MathF.Max(MathF.Max(_v0.Y, _v1.Y), _v2.Y) + pad,
                MathF.Max(MathF.Max(_v0.Z, _v1.Z), _v2.Z) + pad));
        return true;
    }
}
