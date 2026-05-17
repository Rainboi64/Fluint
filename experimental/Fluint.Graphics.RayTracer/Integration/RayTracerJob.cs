using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Jobs;
using Fluint.Layer.Windowing;
using Fluint.Graphics.RayTracer.Scenes;

namespace Fluint.Graphics.RayTracer.Integration;

public class RayTracerJob : IJob
{
    private readonly ModulePacket _packet;
    private IRayTracerPanel? _panel;

    public RayTracerJob(ModulePacket packet) => _packet = packet;

    public JobSchedule Schedule => JobSchedule.WindowRender;
    public int Priority => 50;

    public static GeometryMeshWorld? ActiveWorld { get; private set; }

    public void Start(JobArgs args)
    {
        if (_panel == null)
        {
            var window = (IWindow)args.Invoker;
            _panel = _packet.CreateScoped<IRayTracerPanel>();
            ActiveWorld = new GeometryMeshWorld(_packet.GetSingleton<IGeometrySystem>());
            _panel.Scene = ActiveWorld;
            _panel.Initialize(window.UILayer, _packet.CreateScoped<IGraphicsFactory>());
        }
        _panel.Tick();
    }
}
