using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;

namespace Fluint.Graphics.RayTracer.Materials;

public abstract class Material
{
    public abstract bool Scatter(TracerRay rayIn, HitRecord record,
        out Color4 attenuation, out TracerRay scattered);

    public virtual Color4 Emitted(float u, float v, Vector3 point) => Color4.Black;
}
