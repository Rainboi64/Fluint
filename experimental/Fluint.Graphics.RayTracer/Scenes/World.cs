using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Camera;
using Fluint.Graphics.RayTracer.Core;

namespace Fluint.Graphics.RayTracer.Scenes;

public abstract class World : HittableList
{
    public TracerCamera Camera { get; protected set; } = null!;

    // Builds the scene. The renderer calls it once, on its own thread, before the first pass. After that
    // the world must not change: several threads read it at the same time without locks, which is only
    // safe because nothing writes. To show something different, give the renderer a new world.
    public abstract void Start();

    // Return sky/background color for rays that miss all geometry.
    // Default is black (correct for enclosed scenes like Cornell Box).
    public virtual Color4 Background(TracerRay ray) => Color4.Black;
}
