using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;
using Fluint.Graphics.RayTracer.Materials;

namespace Fluint.Graphics.RayTracer.Geometry;

public class Box : IHittable
{
    private readonly Vector3 _min, _max;
    private readonly HittableList _sides = new();

    public Box(Vector3 min, Vector3 max, Material mat)
    {
        _min = min; _max = max;
        _sides.Add(new XYRect(min.X, max.X, min.Y, max.Y, max.Z, mat));
        _sides.Add(new XYRect(min.X, max.X, min.Y, max.Y, min.Z, mat));
        _sides.Add(new XZRect(min.X, max.X, min.Z, max.Z, max.Y, mat));
        _sides.Add(new XZRect(min.X, max.X, min.Z, max.Z, min.Y, mat));
        _sides.Add(new YZRect(min.Y, max.Y, min.Z, max.Z, max.X, mat));
        _sides.Add(new YZRect(min.Y, max.Y, min.Z, max.Z, min.X, mat));
    }

    public bool Hit(TracerRay ray, float tMin, float tMax, out HitRecord? record)
        => _sides.Hit(ray, tMin, tMax, out record);

    public bool BoundingBox(float t0, float t1, out AABB box)
        { box = new AABB(_min, _max); return true; }
}
