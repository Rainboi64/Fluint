using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Graphics.RayTracer.Rendering;
using Fluint.Graphics.RayTracer.Scenes;

namespace Fluint.Graphics.RayTracer.Integration;

public class RayTracerPanel : IRayTracerPanel
{
    private const string ControlKey = "ray_tracer";

    private readonly ModulePacket _packet;
    private IUILayer? _layer;
    private ITexture? _texture;
    private ITextureView? _view;
    private RayTracerRenderer? _renderer;
    private World _scene = new CornellBox();
    private bool _failureReported;

    public RayTracerPanel(ModulePacket packet)
    {
        _packet = packet;
        Width = 512;
        Height = 512;
        SamplesPerPixel = 1;
        MaxDepth = 8;
    }

    public int Width { get; set; }
    public int Height { get; set; }
    public int SamplesPerPixel { get; set; }
    public int MaxDepth { get; set; }

    public bool IsOpen { get; private set; }

    public void Open(IUILayer layer, IGraphicsFactory factory)
    {
        if (IsOpen) return;

        if (_renderer == null)
        {
            var texFactory = factory.CreateTextureFactory();
            _texture = texFactory.CreateTexture(Width, Height);
            _texture.SetData(new byte[Width * Height * 4]); // initialize with black so texture is valid before first frame

            // ITextureView is a standalone ImGui window — register it directly, not as a Container child.
            // Begin() sets the display name; Title sets the ImGui unique ID.
            _view = _packet.CreateScoped<ITextureView>();
            _view.Size = new Vector2i(Width, Height);
            _view.Texture = _texture;
            _view.Closable = true;
            _view.Begin("Ray Tracer");

            _renderer = new RayTracerRenderer(Width, Height, SamplesPerPixel, MaxDepth);
            _renderer.SetScene(_scene);
        }

        _layer = layer;
        _view!.IsOpen = true;
        layer.Controls[ControlKey] = _view;

        _failureReported = false;
        _renderer.Start();
        IsOpen = true;
    }

    public void Close()
    {
        if (!IsOpen) return;

        _renderer?.Stop();
        _layer?.Controls.Remove(ControlKey);
        IsOpen = false;
    }

    public void SetScene(World scene)
    {
        _scene = scene;
        _renderer?.SetScene(scene);
    }

    public void Tick()
    {
        if (!IsOpen) return;

        // The user closed the window with its close button.
        if (_view is { IsOpen: false })
        {
            Close();
            return;
        }

        if (_renderer?.Failure is { } failure && !_failureReported)
        {
            _failureReported = true;
            _packet.GetSingleton<ILogger>().Error(failure, "[{0}] The tracer thread stopped", "RayTracer");
        }

        var buf = _renderer?.ConsumeBuffer();
        if (buf != null)
            _texture?.SetData(buf);
    }
}
