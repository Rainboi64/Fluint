using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;
using Fluint.Graphics.RayTracer.Materials;

namespace Fluint.Graphics.RayTracer.Geometry;

public class XZRect : IHittable
{
    private readonly float _x0, _x1, _z0, _z1, _k;
    private readonly Material _mat;

    public XZRect(float x0, float x1, float z0, float z1, float k, Material mat)
        { _x0=x0; _x1=x1; _z0=z0; _z1=z1; _k=k; _mat=mat; }

    public bool Hit(TracerRay ray, float tMin, float tMax, out HitRecord? record)
    {
        record = null;
        float t = (_k - ray.Position.Y) / ray.Direction.Y;
        if (t < tMin || t > tMax) return false;
        float x = ray.Position.X + t * ray.Direction.X;
        float z = ray.Position.Z + t * ray.Direction.Z;
        if (x < _x0 || x > _x1 || z < _z0 || z > _z1) return false;
        record = new HitRecord
        {
            T = t, Point = ray.At(t),
            U = (x-_x0)/(_x1-_x0), V = (z-_z0)/(_z1-_z0),
            Material = _mat
        };
        record.SetFaceNormal(ray, Vector3.UnitY);
        return true;
    }

    public bool BoundingBox(float t0, float t1, out AABB box)
    {
        box = new AABB(new Vector3(_x0, _k - 0.0001f, _z0), new Vector3(_x1, _k + 0.0001f, _z1));
        return true;
    }
}
