using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Camera;
using Fluint.Graphics.RayTracer.Geometry;
using Fluint.Graphics.RayTracer.Materials;

namespace Fluint.Graphics.RayTracer.Scenes;

public class TwoSpheres : World
{
    public override void Start()
    {
        var checker = new CheckerTexture(
            new Color4(0.2f, 0.3f, 0.1f, 1f),
            new Color4(0.9f, 0.9f, 0.9f, 1f));

        Add(new Sphere(new Vector3(0f, -10f, 0f), 10f, new Lambertian(checker)));
        Add(new Sphere(new Vector3(0f,  10f, 0f), 10f, new Lambertian(checker)));

        Camera = new TracerCamera(
            lookFrom:    new Vector3(13f, 2f, 3f),
            lookAt:      Vector3.Zero,
            vUp:         Vector3.Up,
            vFovDeg:     20f,
            aspectRatio: 1f);
    }
}
