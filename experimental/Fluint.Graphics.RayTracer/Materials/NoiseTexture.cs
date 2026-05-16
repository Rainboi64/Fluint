using System;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.RayTracer.Materials;

public class NoiseTexture : IProceduralTexture
{
    private readonly PerlinNoise _noise = new(Random.Shared);
    private readonly float _scale;

    public NoiseTexture(float scale = 1f) => _scale = scale;

    public Color4 Value(float u, float v, Vector3 point)
    {
        float n = 0.5f * (1f + MathF.Sin(_scale * point.Z + 10f * _noise.Turbulence(point)));
        return new Color4(n, n, n, 1f);
    }
}
