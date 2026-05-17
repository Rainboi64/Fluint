using System;
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;

namespace Fluint.Graphics.RayTracer.Materials;

public class DiskMaterial : Material
{
    private readonly float _angularVelocity;
    private readonly float _brightness;

    public DiskMaterial(float angularVelocity, float brightness)
    {
        _angularVelocity = angularVelocity;
        _brightness = brightness;
    }

    public override bool Scatter(TracerRay rayIn, HitRecord record,
        out Color4 attenuation, out TracerRay scattered)
    {
        attenuation = default;
        scattered = default;
        return false;
    }

    public override Color4 Emitted(float u, float v, Vector3 point)
    {
        // point is the disk hit position in BH local space (y ≈ 0)
        // u = incoming rayDir.X, v = incoming rayDir.Z  (packed by BlackHole.Hit)
        float rDisk = MathF.Sqrt(point.X * point.X + point.Z * point.Z);
        if (rDisk < 1e-6f) return Color4.Black;

        // Prograde tangential direction: (-z, 0, x) / r
        float invR = 1f / rDisk;
        float tx = -point.Z * invR;
        float tz =  point.X * invR;

        // β = dot(tangential * diskSpeed, -rayDir_xz)
        float diskSpeed = _angularVelocity * rDisk;
        float beta = (tx * (-u) + tz * (-v)) * diskSpeed;
        beta = MathF.Max(-0.95f, MathF.Min(0.95f, beta));

        float D = MathF.Sqrt((1f - beta) / (1f + beta));
        float intensity = _brightness * MathF.Pow(D, 4f);

        // 3-point gradient: red (D=0.3) → white-yellow (D=1.0) → blue-white (D=1.7)
        float t = MathF.Max(0f, MathF.Min(1f, (D - 0.3f) / 1.4f));
        float r, g, b;
        if (t < 0.5f)
        {
            float s = t * 2f;
            r = 1.0f;
            g = 0.2f + 0.7f * s;
            b = 0.05f + 0.65f * s;
        }
        else
        {
            float s = (t - 0.5f) * 2f;
            r = 1.0f - 0.3f * s;
            g = 0.9f - 0.05f * s;
            b = 0.7f + 0.3f * s;
        }

        return new Color4(r * intensity, g * intensity, b * intensity, 1f);
    }
}
