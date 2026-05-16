using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Materials;

namespace Fluint.Graphics.RayTracer.Core;

public class HitRecord
{
    public Vector3 Point;
    public Vector3 Normal;
    public float T;
    public float U;
    public float V;
    public bool FrontFace;
    public Material? Material;

    public void SetFaceNormal(TracerRay ray, Vector3 outwardNormal)
    {
        FrontFace = Vector3.Dot(ray.Direction, outwardNormal) < 0f;
        Normal = FrontFace ? outwardNormal : -outwardNormal;
    }
}
