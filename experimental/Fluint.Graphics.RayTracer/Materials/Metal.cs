using System;
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;
using Fluint.Graphics.RayTracer.Helpers;

namespace Fluint.Graphics.RayTracer.Materials;

public class Metal : Material
{
    private readonly Color4 _albedo;
    private readonly float _fuzz;

    public Metal(Color4 albedo, float fuzz) { _albedo = albedo; _fuzz = Math.Min(fuzz, 1f); }

    public override bool Scatter(TracerRay rayIn, HitRecord record,
        out Color4 attenuation, out TracerRay scattered)
    {
        var reflected = RayMath.Reflect(Vector3.Normalize(rayIn.Direction), record.Normal);
        scattered = new TracerRay(record.Point, reflected + _fuzz * RayMath.RandomInUnitSphere(), rayIn.Time);
        attenuation = _albedo;
        return Vector3.Dot(scattered.Direction, record.Normal) > 0f;
    }
}
