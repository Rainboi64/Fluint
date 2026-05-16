using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Camera;
using Fluint.Graphics.RayTracer.Core;

namespace Fluint.Graphics.RayTracer.Scenes;

public abstract class World : HittableList
{
    public TracerCamera Camera { get; protected set; } = null!;

    public abstract void Start();
    // Returns true if the scene was rebuilt this tick (renderer should reset accumulation).
    public virtual bool Update(float deltaTime) => false;

    // Return sky/background color for rays that miss all geometry.
    // Default is black (correct for enclosed scenes like Cornell Box).
    public virtual Color4 Background(TracerRay ray) => Color4.Black;
}
