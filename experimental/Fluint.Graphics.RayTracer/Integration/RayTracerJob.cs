using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Jobs;
using Fluint.Layer.UI;
using Fluint.Graphics.RayTracer.Scenes;

namespace Fluint.Graphics.RayTracer.Integration;

/// <summary>
///     Owns the ray tracer panel. Everything here runs on the main thread: once per frame it copies the scene
///     for the tracer threads if the scene changed. Nothing runs until the panel is opened.
/// </summary>
public class RayTracerJob : IJob
{
    private readonly ModulePacket _packet;
    private IRayTracerPanel? _panel;
    private GeometryMeshWorld? _world;

    public RayTracerJob(ModulePacket packet) => _packet = packet;

    public JobSchedule Schedule => JobSchedule.WindowRender;
    public int Priority => 50;

    public bool IsOpen => _panel is { IsOpen: true };

    /// <summary>
    ///     The scene being traced, or null while the panel is closed. Main thread only.
    /// </summary>
    public GeometryMeshWorld? ActiveWorld => IsOpen ? _world : null;

    /// <summary>
    ///     Shows the panel and starts the tracer threads. Returns false when there is no window yet.
    /// </summary>
    public bool Open()
    {
        if (IsOpen) return true;

        var window = _packet.GetSingleton<IGuiInstanceManager>().Windows.FirstOrDefault();
        if (window is null) return false;

        _panel ??= _packet.CreateScoped<IRayTracerPanel>();
        _world ??= new GeometryMeshWorld(_packet.GetSingleton<IGeometrySystem>());

        // Whatever changed while the panel was closed has to be captured again.
        _world.Rebuild();
        if (_world.TryCapture(out var snapshot))
            _panel.SetScene(new SnapshotWorld(snapshot!));

        _panel.Open(window.UILayer, _packet.CreateScoped<IGraphicsFactory>());
        return true;
    }

    /// <summary>
    ///     Hides the panel and stops the tracer threads.
    /// </summary>
    public void Close() => _panel?.Close();

    public void Start(JobArgs args)
    {
        if (_panel is null || _world is null || !_panel.IsOpen) return;

        if (_world.TryCapture(out var snapshot))
            _panel.SetScene(new SnapshotWorld(snapshot!));

        _panel.Tick();
    }
}

/// <summary>
///     Stops the tracer threads when the window goes away.
/// </summary>
public class RayTracerShutdownJob : IJob
{
    private readonly ModulePacket _packet;

    public RayTracerShutdownJob(ModulePacket packet) => _packet = packet;

    public JobSchedule Schedule => JobSchedule.WindowDisposing;
    public int Priority => 50;

    public void Start(JobArgs args)
    {
        foreach (var job in _packet.GetInstances<RayTracerJob>())
            job.Close();
    }
}
