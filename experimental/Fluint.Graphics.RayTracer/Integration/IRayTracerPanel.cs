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

    /// <summary>
    ///     True while the panel is on screen. The tracer threads only run while it is.
    /// </summary>
    bool IsOpen { get; }

    /// <summary>
    ///     Shows the panel and starts tracing. Main thread only.
    /// </summary>
    void Open(IUILayer layer, IGraphicsFactory factory);

    /// <summary>
    ///     Hides the panel and stops the tracer threads. Main thread only.
    /// </summary>
    void Close();

    /// <summary>
    ///     Replaces the traced scene. The panel takes the world over: do not change it afterwards.
    /// </summary>
    void SetScene(World scene);

    /// <summary>
    ///     Once per frame, main thread: uploads the newest image and notices the panel being closed.
    /// </summary>
    void Tick();
}
