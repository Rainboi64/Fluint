using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;
using Fluint.Graphics.RayTracer.Helpers;

namespace Fluint.Graphics.RayTracer.Materials;

public class Lambertian : Material
{
    private readonly IProceduralTexture _albedo;

    public Lambertian(Color4 color) => _albedo = new SolidColor(color);
    public Lambertian(IProceduralTexture texture) => _albedo = texture;

    public override bool Scatter(TracerRay rayIn, HitRecord record,
        out Color4 attenuation, out TracerRay scattered)
    {
        var dir = record.Normal + RayMath.RandomUnitVector();
        if (RayMath.NearZero(dir)) dir = record.Normal;
        scattered = new TracerRay(record.Point, dir, rayIn.Time);
        attenuation = _albedo.Value(record.U, record.V, record.Point);
        return true;
    }
}
