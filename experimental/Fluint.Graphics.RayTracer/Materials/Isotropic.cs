using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;
using Fluint.Graphics.RayTracer.Helpers;

namespace Fluint.Graphics.RayTracer.Materials;

public class Isotropic : Material
{
    private readonly IProceduralTexture _albedo;

    public Isotropic(Color4 color) => _albedo = new SolidColor(color);
    public Isotropic(IProceduralTexture texture) => _albedo = texture;

    public override bool Scatter(TracerRay rayIn, HitRecord record,
        out Color4 attenuation, out TracerRay scattered)
    {
        scattered = new TracerRay(record.Point, RayMath.RandomInUnitSphere(), rayIn.Time);
        attenuation = _albedo.Value(record.U, record.V, record.Point);
        return true;
    }
}
