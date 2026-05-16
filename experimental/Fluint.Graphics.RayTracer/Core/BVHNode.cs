using System;
using System.Collections.Generic;
using System.Linq;

namespace Fluint.Graphics.RayTracer.Core;

public class BVHNode : IHittable
{
    private readonly IHittable _left;
    private readonly IHittable _right;
    private readonly AABB _box;

    public BVHNode(IList<IHittable> objects, float time0, float time1)
        : this(CheckNotEmpty(objects), 0, objects.Count, time0, time1, Random.Shared) { }

    private static IList<IHittable> CheckNotEmpty(IList<IHittable> objects)
    {
        if (objects.Count == 0) throw new ArgumentException("Cannot build BVH from empty list.", nameof(objects));
        return objects;
    }

    private BVHNode(IList<IHittable> objects, int start, int end, float time0, float time1, Random rng)
    {
        int axis = rng.Next(3);
        int span = end - start;

        if (span == 1)
        {
            _left = _right = objects[start];
        }
        else if (span == 2)
        {
            bool inOrder = BoxMin(objects[start], axis) <= BoxMin(objects[start + 1], axis);
            _left  = inOrder ? objects[start]     : objects[start + 1];
            _right = inOrder ? objects[start + 1] : objects[start];
        }
        else
        {
            var slice = objects.Skip(start).Take(span).OrderBy(o => BoxMin(o, axis)).ToList();
            int mid = span / 2;
            _left  = new BVHNode(slice, 0,   mid,  time0, time1, rng);
            _right = new BVHNode(slice, mid, span, time0, time1, rng);
        }

        _left.BoundingBox(time0, time1, out var bl);
        _right.BoundingBox(time0, time1, out var br);
        _box = AABB.Surrounding(bl, br);
    }

    public bool Hit(TracerRay ray, float tMin, float tMax, out HitRecord? record)
    {
        record = null;
        if (!_box.Hit(ray, tMin, tMax)) return false;

        bool hitLeft  = _left.Hit(ray, tMin, tMax, out record);
        bool hitRight = _right.Hit(ray, tMin, hitLeft && record != null ? record.T : tMax, out var rr);

        if (hitRight) record = rr;
        return hitLeft || hitRight;
    }

    public bool BoundingBox(float time0, float time1, out AABB box) { box = _box; return true; }

    private static float BoxMin(IHittable obj, int axis)
    {
        obj.BoundingBox(0f, 0f, out var b);
        return axis switch { 0 => b.Min.X, 1 => b.Min.Y, _ => b.Min.Z };
    }
}
