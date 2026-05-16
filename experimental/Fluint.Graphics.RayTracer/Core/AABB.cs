using System;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.RayTracer.Core;

public struct AABB
{
    public Vector3 Min;
    public Vector3 Max;

    public AABB(Vector3 min, Vector3 max) { Min = min; Max = max; }

    public bool Hit(TracerRay ray, float tMin, float tMax)
    {
        for (int a = 0; a < 3; a++)
        {
            // IEEE 754: 1/0 = ±Infinity; the slab test still works correctly with Infinity values
            float invD = 1f / GetComponent(ray.Direction, a);
            float t0 = (GetComponent(Min, a) - GetComponent(ray.Position, a)) * invD;
            float t1 = (GetComponent(Max, a) - GetComponent(ray.Position, a)) * invD;
            if (invD < 0f) (t0, t1) = (t1, t0);
            tMin = t0 > tMin ? t0 : tMin;
            tMax = t1 < tMax ? t1 : tMax;
            if (tMax <= tMin) return false;
        }
        return true;
    }

    public static AABB Surrounding(AABB a, AABB b) => new(
        new Vector3(Math.Min(a.Min.X, b.Min.X), Math.Min(a.Min.Y, b.Min.Y), Math.Min(a.Min.Z, b.Min.Z)),
        new Vector3(Math.Max(a.Max.X, b.Max.X), Math.Max(a.Max.Y, b.Max.Y), Math.Max(a.Max.Z, b.Max.Z))
    );

    private static float GetComponent(Vector3 v, int i) => i switch { 0 => v.X, 1 => v.Y, _ => v.Z };
}
