using System;
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;
using Fluint.Graphics.RayTracer.Helpers;
using Fluint.Graphics.RayTracer.Materials;

namespace Fluint.Graphics.RayTracer.Geometry;

public class ConstantMedium : IHittable
{
    private readonly IHittable _boundary;
    private readonly float _negInvDensity;
    private readonly Material _phase;

    public ConstantMedium(IHittable boundary, float density, Color4 color)
        { _boundary = boundary; _negInvDensity = -1f / density; _phase = new Isotropic(color); }

    public bool Hit(TracerRay ray, float tMin, float tMax, out HitRecord? record)
    {
        record = null;
        if (!_boundary.Hit(ray, float.MinValue, float.MaxValue, out var r1)) return false;
        if (!_boundary.Hit(ray, r1!.T + 0.0001f, float.MaxValue, out var r2)) return false;

        r1.T = Math.Max(r1.T, tMin);
        r2!.T = Math.Min(r2.T, tMax);
        if (r1.T >= r2.T) return false;
        r1.T = Math.Max(r1.T, 0f);

        float len = ray.Direction.Length();
        float inside = (r2.T - r1.T) * len;
        float dist = _negInvDensity * MathF.Log(RayMath.RandomFloat());
        if (dist > inside) return false;

        float t = r1.T + dist / len;
        record = new HitRecord { T = t, Point = ray.At(t), Normal = Vector3.UnitX, FrontFace = true, Material = _phase };
        return true;
    }

    public bool BoundingBox(float t0, float t1, out AABB box)
        => _boundary.BoundingBox(t0, t1, out box);
}
