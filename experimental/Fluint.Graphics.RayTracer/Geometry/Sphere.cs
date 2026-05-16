using System;
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;
using Fluint.Graphics.RayTracer.Materials;

namespace Fluint.Graphics.RayTracer.Geometry;

public class Sphere : IHittable
{
    private readonly Vector3 _center;
    private readonly float _radius;
    private readonly Material _material;

    public Sphere(Vector3 center, float radius, Material material)
        { _center = center; _radius = radius; _material = material; }

    public bool Hit(TracerRay ray, float tMin, float tMax, out HitRecord? record)
    {
        record = null;
        var oc = ray.Position - _center;
        float a = ray.Direction.LengthSquared();
        float hb = Vector3.Dot(oc, ray.Direction);
        float c = oc.LengthSquared() - _radius * _radius;
        float disc = hb * hb - a * c;
        if (disc < 0f) return false;

        float sqd = MathF.Sqrt(disc);
        float root = (-hb - sqd) / a;
        if (root < tMin || root > tMax)
        {
            root = (-hb + sqd) / a;
            if (root < tMin || root > tMax) return false;
        }

        record = new HitRecord { T = root, Point = ray.At(root), Material = _material };
        var outNormal = (record.Point - _center) / _radius;
        record.SetFaceNormal(ray, outNormal);
        GetUV(outNormal, out record.U, out record.V);
        return true;
    }

    public bool BoundingBox(float time0, float time1, out AABB box)
    {
        var r3 = new Vector3(_radius, _radius, _radius);
        box = new AABB(_center - r3, _center + r3);
        return true;
    }

    private static void GetUV(Vector3 p, out float u, out float v)
    {
        float theta = MathF.Acos(-p.Y);
        float phi = MathF.Atan2(-p.Z, p.X) + MathF.PI;
        u = phi / (2f * MathF.PI);
        v = theta / MathF.PI;
    }
}
