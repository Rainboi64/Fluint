namespace Fluint.Graphics.RayTracer.Core;

public interface IHittable
{
    bool Hit(TracerRay ray, float tMin, float tMax, out HitRecord? record);
    bool BoundingBox(float time0, float time1, out AABB box);
}
