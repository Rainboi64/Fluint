using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.RayTracer.Materials;

public interface IProceduralTexture
{
    Color4 Value(float u, float v, Vector3 point);
}
