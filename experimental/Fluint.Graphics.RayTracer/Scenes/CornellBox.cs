using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Camera;
using Fluint.Graphics.RayTracer.Core;
using Fluint.Graphics.RayTracer.Geometry;
using Fluint.Graphics.RayTracer.Materials;

namespace Fluint.Graphics.RayTracer.Scenes;

public class CornellBox : World
{
    public override void Start()
    {
        var red   = new Lambertian(new Color4(0.65f, 0.05f, 0.05f, 1f));
        var white = new Lambertian(new Color4(0.73f, 0.73f, 0.73f, 1f));
        var green = new Lambertian(new Color4(0.12f, 0.45f, 0.15f, 1f));
        var light = new Emissive(new Color4(15f, 15f, 15f, 1f));

        Add(new YZRect(  0f, 555f,   0f, 555f, 555f, green));
        Add(new YZRect(  0f, 555f,   0f, 555f,   0f, red));
        Add(new XZRect(213f, 343f, 227f, 332f, 554f, light));
        Add(new XZRect(  0f, 555f,   0f, 555f,   0f, white));
        Add(new XZRect(  0f, 555f,   0f, 555f, 555f, white));
        Add(new XYRect(  0f, 555f,   0f, 555f, 555f, white));

        IHittable b1 = new Box(Vector3.Zero, new Vector3(165f, 330f, 165f), white);
        b1 = new RotateY(b1, 15f);
        b1 = new Translate(b1, new Vector3(265f, 0f, 295f));
        Add(b1);

        IHittable b2 = new Box(Vector3.Zero, new Vector3(165f, 165f, 165f), white);
        b2 = new RotateY(b2, -18f);
        b2 = new Translate(b2, new Vector3(130f, 0f, 65f));
        Add(b2);

        Camera = new TracerCamera(
            lookFrom:    new Vector3(278f, 278f, -800f),
            lookAt:      new Vector3(278f, 278f, 0f),
            vUp:         Vector3.Up,
            vFovDeg:     40f,
            aspectRatio: 1f);
    }
}
