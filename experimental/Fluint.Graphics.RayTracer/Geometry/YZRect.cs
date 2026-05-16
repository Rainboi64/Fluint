using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;
using Fluint.Graphics.RayTracer.Materials;

namespace Fluint.Graphics.RayTracer.Geometry;

public class YZRect : IHittable
{
    private readonly float _y0, _y1, _z0, _z1, _k;
    private readonly Material _mat;

    public YZRect(float y0, float y1, float z0, float z1, float k, Material mat)
        { _y0=y0; _y1=y1; _z0=z0; _z1=z1; _k=k; _mat=mat; }

    public bool Hit(TracerRay ray, float tMin, float tMax, out HitRecord? record)
    {
        record = null;
        float t = (_k - ray.Position.X) / ray.Direction.X;
        if (t < tMin || t > tMax) return false;
        float y = ray.Position.Y + t * ray.Direction.Y;
        float z = ray.Position.Z + t * ray.Direction.Z;
        if (y < _y0 || y > _y1 || z < _z0 || z > _z1) return false;
        record = new HitRecord
        {
            T = t, Point = ray.At(t),
            U = (y-_y0)/(_y1-_y0), V = (z-_z0)/(_z1-_z0),
            Material = _mat
        };
        record.SetFaceNormal(ray, Vector3.UnitX);
        return true;
    }

    public bool BoundingBox(float t0, float t1, out AABB box)
    {
        box = new AABB(new Vector3(_k - 0.0001f, _y0, _z0), new Vector3(_k + 0.0001f, _y1, _z1));
        return true;
    }
}
