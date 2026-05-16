using System;
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;
using Fluint.Graphics.RayTracer.Materials;

namespace Fluint.Graphics.RayTracer.Geometry;

public class MovingSphere : IHittable
{
    private readonly Vector3 _c0, _c1;
    private readonly float _t0, _t1, _radius;
    private readonly Material _material;

    public MovingSphere(Vector3 c0, Vector3 c1, float t0, float t1, float radius, Material material)
        { _c0 = c0; _c1 = c1; _t0 = t0; _t1 = t1; _radius = radius; _material = material; }

    public Vector3 Center(float time) => _c0 + ((time - _t0) / (_t1 - _t0)) * (_c1 - _c0);

    public bool Hit(TracerRay ray, float tMin, float tMax, out HitRecord? record)
    {
        record = null;
        var oc = ray.Position - Center(ray.Time);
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
        record.SetFaceNormal(ray, (record.Point - Center(ray.Time)) / _radius);
        return true;
    }

    public bool BoundingBox(float time0, float time1, out AABB box)
    {
        var r3 = new Vector3(_radius, _radius, _radius);
        var b0 = new AABB(Center(time0) - r3, Center(time0) + r3);
        var b1 = new AABB(Center(time1) - r3, Center(time1) + r3);
        box = AABB.Surrounding(b0, b1);
        return true;
    }
}
