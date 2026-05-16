using Fluint.Graphics.RayTracer.Camera;
using Fluint.Graphics.RayTracer.Core;

namespace Fluint.Graphics.RayTracer.Scenes;

public abstract class World : HittableList
{
    public TracerCamera Camera { get; protected set; } = null!;

    public abstract void Start();
    public virtual void Update(float deltaTime) { }
}
