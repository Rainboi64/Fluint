using System;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.RayTracer.Materials;

public class CheckerTexture : IProceduralTexture
{
    private readonly IProceduralTexture _even;
    private readonly IProceduralTexture _odd;

    public CheckerTexture(IProceduralTexture even, IProceduralTexture odd)
        { _even = even; _odd = odd; }

    public CheckerTexture(Color4 even, Color4 odd)
        : this(new SolidColor(even), new SolidColor(odd)) { }

    public Color4 Value(float u, float v, Vector3 point)
    {
        float s = MathF.Sin(10f * point.X) * MathF.Sin(10f * point.Y) * MathF.Sin(10f * point.Z);
        return s < 0f ? _odd.Value(u, v, point) : _even.Value(u, v, point);
    }
}
