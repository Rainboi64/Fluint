using System;
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;

namespace Fluint.Graphics.RayTracer.Geometry;

public class RotateY : IHittable
{
    private readonly IHittable _obj;
    private readonly float _sin, _cos;
    private readonly bool _hasBox;
    private readonly AABB _bbox;

    public RotateY(IHittable obj, float angleDeg)
    {
        _obj = obj;
        float rad = angleDeg * MathF.PI / 180f;
        _sin = MathF.Sin(rad);
        _cos = MathF.Cos(rad);
        _hasBox = obj.BoundingBox(0f, 1f, out var b);

        var mn = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        var mx = new Vector3(float.MinValue, float.MinValue, float.MinValue);

        for (int i = 0; i < 2; i++)
        for (int j = 0; j < 2; j++)
        for (int k = 0; k < 2; k++)
        {
            float x = i*b.Max.X + (1-i)*b.Min.X;
            float y = j*b.Max.Y + (1-j)*b.Min.Y;
            float z = k*b.Max.Z + (1-k)*b.Min.Z;
            float nx = _cos*x + _sin*z;
            float nz = -_sin*x + _cos*z;
            mn = new Vector3(Math.Min(mn.X, nx), Math.Min(mn.Y, y), Math.Min(mn.Z, nz));
            mx = new Vector3(Math.Max(mx.X, nx), Math.Max(mx.Y, y), Math.Max(mx.Z, nz));
        }
        _bbox = new AABB(mn, mx);
    }

    public bool Hit(TracerRay ray, float tMin, float tMax, out HitRecord? record)
    {
        var o = new Vector3(_cos*ray.Position.X - _sin*ray.Position.Z, ray.Position.Y, _sin*ray.Position.X + _cos*ray.Position.Z);
        var d = new Vector3(_cos*ray.Direction.X - _sin*ray.Direction.Z, ray.Direction.Y, _sin*ray.Direction.X + _cos*ray.Direction.Z);
        var rot = new TracerRay(o, d, ray.Time);

        if (!_obj.Hit(rot, tMin, tMax, out record)) return false;

        var p  = new Vector3( _cos*record!.Point.X  + _sin*record.Point.Z,  record.Point.Y,  -_sin*record.Point.X  + _cos*record.Point.Z);
        var n  = new Vector3( _cos*record.Normal.X  + _sin*record.Normal.Z, record.Normal.Y, -_sin*record.Normal.X  + _cos*record.Normal.Z);
        record.Point = p;
        record.SetFaceNormal(rot, n);
        return true;
    }

    public bool BoundingBox(float t0, float t1, out AABB box) { box = _bbox; return _hasBox; }
}
