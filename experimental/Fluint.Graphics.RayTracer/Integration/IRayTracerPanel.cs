using Fluint.Layer;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.UI;
using Fluint.Graphics.RayTracer.Scenes;


namespace Fluint.Graphics.RayTracer.Integration;

[Module("RayTracerPanel", "CPU path tracer render panel")]
public interface IRayTracerPanel : IModule
{
    int Width { get; set; }
    int Height { get; set; }
    int SamplesPerPixel { get; set; }
    int MaxDepth { get; set; }
    World Scene { get; set; }
    void Initialize(IUILayer layer, IGraphicsFactory factory);
    void Tick();
}
