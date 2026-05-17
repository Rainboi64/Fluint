using System;
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;
using Fluint.Graphics.RayTracer.Materials;
using Fluint.Graphics.RayTracer.Physics;

namespace Fluint.Graphics.RayTracer.Objects;

public struct BlackHoleParams
{
    public Vector3 Position;
    public float SchwarzschildRadius;
    public float DiskInnerRadius;
    public float DiskOuterRadius;
    public float DiskBrightness;
    public float DiskAngularVelocity;
    public float InfluenceRadius;
}

public class BlackHole : IHittable
{
    private readonly BlackHoleParams _p;
    private readonly HittableList _geometryScene;
    private readonly Material _absorb;
    private readonly DiskMaterial _disk;

    public BlackHole(BlackHoleParams p, HittableList geometryScene)
    {
        _p = p;
        _geometryScene = geometryScene;
        _absorb = new Emissive(Color4.Black);
        _disk   = new DiskMaterial(p.DiskAngularVelocity, p.DiskBrightness);
    }

    public bool Hit(TracerRay ray, float tMin, float tMax, out HitRecord? record)
    {
        record = null;

        // Early-out: ray line never comes within influence radius
        float tcx = ((_p.Position.X - ray.Position.X) * ray.Direction.X)
                  + ((_p.Position.Y - ray.Position.Y) * ray.Direction.Y)
                  + ((_p.Position.Z - ray.Position.Z) * ray.Direction.Z);
        float dx = ray.Position.X + ray.Direction.X * tcx - _p.Position.X;
        float dy = ray.Position.Y + ray.Direction.Y * tcx - _p.Position.Y;
        float dz = ray.Position.Z + ray.Direction.Z * tcx - _p.Position.Z;
        if (dx*dx + dy*dy + dz*dz > _p.InfluenceRadius * _p.InfluenceRadius)
            return false;

        // Transform to BH local space
        var localOrigin = new Vector3(
            ray.Position.X - _p.Position.X,
            ray.Position.Y - _p.Position.Y,
            ray.Position.Z - _p.Position.Z);

        var result = Schwarzschild.Integrate(
            localOrigin, ray.Direction,
            _p.SchwarzschildRadius, _p.InfluenceRadius,
            _p.DiskInnerRadius, _p.DiskOuterRadius,
            out var exitDir,
            out var diskHit);

        switch (result)
        {
            case Schwarzschild.GeodesicResult.Absorbed:
                record = new HitRecord { T = tMin, Point = ray.Position, Material = _absorb };
                record.SetFaceNormal(ray, new Vector3(-ray.Direction.X, -ray.Direction.Y, -ray.Direction.Z));
                return true;

            case Schwarzschild.GeodesicResult.DiskHit:
                var worldDiskHit = new Vector3(
                    diskHit.X + _p.Position.X,
                    diskHit.Y + _p.Position.Y,
                    diskHit.Z + _p.Position.Z);
                record = new HitRecord
                {
                    T        = tMin,
                    Point    = worldDiskHit,
                    Normal   = new Vector3(0f, 1f, 0f),
                    U        = ray.Direction.X,
                    V        = ray.Direction.Z,
                    Material = _disk
                };
                record.SetFaceNormal(ray, new Vector3(0f, 1f, 0f));
                return true;

            case Schwarzschild.GeodesicResult.Escaped:
                var bentRay = new TracerRay(ray.Position, exitDir, ray.Time);
                return _geometryScene.Hit(bentRay, tMin, tMax, out record);

            default:
                return false;
        }
    }

    public bool BoundingBox(float time0, float time1, out AABB box)
    {
        float r = _p.InfluenceRadius;
        box = new AABB(
            new Vector3(_p.Position.X - r, _p.Position.Y - r, _p.Position.Z - r),
            new Vector3(_p.Position.X + r, _p.Position.Y + r, _p.Position.Z + r));
        return true;
    }
}
