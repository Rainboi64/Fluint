using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.RayTracer.Core;

public struct TracerRay
{
    public Vector3 Position;
    public Vector3 Direction;
    public float Time;

    public TracerRay(Vector3 position, Vector3 direction, float time = 0f)
    {
        Position = position;
        Direction = direction;
        Time = time;
    }

    public Vector3 At(float t) => Position + Direction * t;
}
