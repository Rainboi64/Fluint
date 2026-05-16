using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.RayTracer.Materials;

public class SolidColor : IProceduralTexture
{
    private readonly Color4 _color;

    public SolidColor(Color4 color) => _color = color;
    public SolidColor(float r, float g, float b) => _color = new Color4(r, g, b, 1f);

    public Color4 Value(float u, float v, Vector3 point) => _color;
}
