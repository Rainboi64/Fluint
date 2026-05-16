using System.Collections.Generic;

namespace Fluint.Graphics.RayTracer.Core;

public class HittableList : IHittable
{
    protected readonly List<IHittable> Objects = new();

    public void Add(IHittable obj) => Objects.Add(obj);
    public void Clear() => Objects.Clear();

    public bool Hit(TracerRay ray, float tMin, float tMax, out HitRecord? record)
    {
        record = null;
        float closest = tMax;
        bool hit = false;

        foreach (var obj in Objects)
        {
            if (obj.Hit(ray, tMin, closest, out var temp))
            {
                hit = true;
                closest = temp!.T;
                record = temp;
            }
        }
        return hit;
    }

    public bool BoundingBox(float time0, float time1, out AABB box)
    {
        box = default;
        if (Objects.Count == 0) return false;

        bool first = true;
        foreach (var obj in Objects)
        {
            if (!obj.BoundingBox(time0, time1, out var temp)) return false;
            box = first ? temp : AABB.Surrounding(box, temp);
            first = false;
        }
        return true;
    }
}
