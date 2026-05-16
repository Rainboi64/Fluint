using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Camera;
using Fluint.Graphics.RayTracer.Core;

namespace Fluint.Graphics.RayTracer.Scenes;

public abstract class World : HittableList
{
    public TracerCamera Camera { get; protected set; } = null!;

    public abstract void Start();
    public virtual void Update(float deltaTime) { }

    // Return sky/background color for rays that miss all geometry.
    // Default is black (correct for enclosed scenes like Cornell Box).
    public virtual Color4 Background(TracerRay ray) => Color4.Black;
}
