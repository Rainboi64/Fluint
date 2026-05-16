using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;

namespace Fluint.Graphics.RayTracer.Materials;

public class Emissive : Material
{
    private readonly IProceduralTexture _emit;

    public Emissive(Color4 color) => _emit = new SolidColor(color);
    public Emissive(IProceduralTexture texture) => _emit = texture;

    public override bool Scatter(TracerRay rayIn, HitRecord record,
        out Color4 attenuation, out TracerRay scattered)
    {
        attenuation = default;
        scattered = default;
        return false;
    }

    public override Color4 Emitted(float u, float v, Vector3 point) => _emit.Value(u, v, point);
}
