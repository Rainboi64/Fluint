using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;

namespace Fluint.Graphics.RayTracer.Geometry;

public class Translate : IHittable
{
    private readonly IHittable _obj;
    private readonly Vector3 _offset;

    public Translate(IHittable obj, Vector3 offset) { _obj = obj; _offset = offset; }

    public bool Hit(TracerRay ray, float tMin, float tMax, out HitRecord? record)
    {
        var moved = new TracerRay(ray.Position - _offset, ray.Direction, ray.Time);
        if (!_obj.Hit(moved, tMin, tMax, out record)) return false;
        record!.Point += _offset;
        record.SetFaceNormal(moved, record.Normal);
        return true;
    }

    public bool BoundingBox(float t0, float t1, out AABB box)
    {
        if (!_obj.BoundingBox(t0, t1, out box)) return false;
        box = new AABB(box.Min + _offset, box.Max + _offset);
        return true;
    }
}
