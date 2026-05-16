using System;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.RayTracer.Helpers;

public static class RayMath
{
    [ThreadStatic]
    private static Random? _rng;
    private static Random Rng => _rng ??= new Random();

    public static float RandomFloat() => (float)Rng.NextDouble();
    public static float RandomFloat(float min, float max) => min + (max - min) * RandomFloat();

    public static Vector3 RandomVec3() => new(RandomFloat(), RandomFloat(), RandomFloat());
    public static Vector3 RandomVec3(float min, float max) =>
        new(RandomFloat(min, max), RandomFloat(min, max), RandomFloat(min, max));

    public static Vector3 RandomInUnitSphere()
    {
        while (true)
        {
            var p = RandomVec3(-1f, 1f);
            if (p.LengthSquared() < 1f) return p;
        }
    }

    public static Vector3 RandomUnitVector() => Vector3.Normalize(RandomInUnitSphere());

    public static Vector3 RandomInHemisphere(Vector3 normal)
    {
        var v = RandomInUnitSphere();
        return Vector3.Dot(v, normal) > 0f ? v : -v;
    }

    public static Vector3 RandomInUnitDisk()
    {
        while (true)
        {
            var p = new Vector3(RandomFloat(-1f, 1f), RandomFloat(-1f, 1f), 0f);
            if (p.LengthSquared() < 1f) return p;
        }
    }

    // v and n must be normalized
    public static Vector3 Reflect(Vector3 v, Vector3 n) => v - 2f * Vector3.Dot(v, n) * n;

    // uv and n must be normalized unit vectors
    public static Vector3 Refract(Vector3 uv, Vector3 n, float etaiOverEtat)
    {
        float cosTheta = MathF.Min(Vector3.Dot(-uv, n), 1f);
        var rOutPerp = etaiOverEtat * (uv + cosTheta * n);
        var rOutParallel = -MathF.Sqrt(MathF.Abs(1f - rOutPerp.LengthSquared())) * n;
        return rOutPerp + rOutParallel;
    }

    public static float Reflectance(float cosine, float refRatio)
    {
        float r0 = (1f - refRatio) / (1f + refRatio);
        r0 *= r0;
        return r0 + (1f - r0) * MathF.Pow(1f - cosine, 5f);
    }

    public static bool NearZero(Vector3 v)
    {
        const float s = 1e-8f;
        return MathF.Abs(v.X) < s && MathF.Abs(v.Y) < s && MathF.Abs(v.Z) < s;
    }

    // gamma 2.0 (linear to sRGB approx): sqrt(linear) * 255
    public static byte GammaToByte(float v) =>
        (byte)(MathF.Sqrt(Math.Clamp(v, 0f, 1f)) * 255f + 0.5f);
}
