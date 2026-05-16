using System;
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;
using Fluint.Graphics.RayTracer.Helpers;

namespace Fluint.Graphics.RayTracer.Materials;

public class Dielectric : Material
{
    private readonly float _ir;

    public Dielectric(float indexOfRefraction) => _ir = indexOfRefraction;

    public override bool Scatter(TracerRay rayIn, HitRecord record,
        out Color4 attenuation, out TracerRay scattered)
    {
        attenuation = Color4.White;
        float ratio = record.FrontFace ? 1f / _ir : _ir;
        var unit = Vector3.Normalize(rayIn.Direction);
        float cos = MathF.Min(Vector3.Dot(-unit, record.Normal), 1f);
        float sin = MathF.Sqrt(1f - cos * cos);
        bool cannotRefract = ratio * sin > 1f;

        var dir = (cannotRefract || RayMath.Reflectance(cos, ratio) > RayMath.RandomFloat())
            ? RayMath.Reflect(unit, record.Normal)
            : RayMath.Refract(unit, record.Normal, ratio);

        scattered = new TracerRay(record.Point, dir, rayIn.Time);
        return true;
    }
}
