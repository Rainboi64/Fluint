using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;
using Fluint.Graphics.RayTracer.Materials;

namespace Fluint.Graphics.RayTracer.Geometry;

public class XYRect : IHittable
{
    private readonly float _x0, _x1, _y0, _y1, _k;
    private readonly Material _mat;

    public XYRect(float x0, float x1, float y0, float y1, float k, Material mat)
        { _x0=x0; _x1=x1; _y0=y0; _y1=y1; _k=k; _mat=mat; }

    public bool Hit(TracerRay ray, float tMin, float tMax, out HitRecord? record)
    {
        record = null;
        float t = (_k - ray.Position.Z) / ray.Direction.Z;
        if (t < tMin || t > tMax) return false;
        float x = ray.Position.X + t * ray.Direction.X;
        float y = ray.Position.Y + t * ray.Direction.Y;
        if (x < _x0 || x > _x1 || y < _y0 || y > _y1) return false;
        record = new HitRecord
        {
            T = t, Point = ray.At(t),
            U = (x-_x0)/(_x1-_x0), V = (y-_y0)/(_y1-_y0),
            Material = _mat
        };
        record.SetFaceNormal(ray, Vector3.UnitZ);
        return true;
    }

    public bool BoundingBox(float t0, float t1, out AABB box)
    {
        box = new AABB(new Vector3(_x0, _y0, _k - 0.0001f), new Vector3(_x1, _y1, _k + 0.0001f));
        return true;
    }
}
