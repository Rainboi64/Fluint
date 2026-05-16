using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Graphics.RayTracer.Rendering;
using Fluint.Graphics.RayTracer.Scenes;

namespace Fluint.Graphics.RayTracer.Integration;

public class RayTracerPanel : IRayTracerPanel
{
    private readonly ModulePacket _packet;
    private ITexture? _texture;
    private RayTracerRenderer? _renderer;

    public RayTracerPanel(ModulePacket packet)
    {
        _packet = packet;
        Width = 512;
        Height = 512;
        SamplesPerPixel = 4;
        MaxDepth = 8;
        Scene = new CornellBox();
    }

    public int Width { get; set; }
    public int Height { get; set; }
    public int SamplesPerPixel { get; set; }
    public int MaxDepth { get; set; }
    public World Scene { get; set; }

    public void Initialize(IUILayer layer, IGraphicsFactory factory)
    {
        if (_renderer != null) return;

        var texFactory = factory.CreateTextureFactory();
        _texture = texFactory.CreateTexture(Width, Height);
        _texture.SetData(new byte[Width * Height * 4]); // initialize with black so texture is valid before first frame

        var texView = _packet.CreateScoped<ITextureView>();
        texView.Size = new Vector2i(Width, Height);
        texView.Texture = _texture;
        texView.Begin("ray_tracer_image");

        var container = _packet.CreateScoped<IContainer>();
        container.Title = "Ray Tracer";
        container.Resizable = false;
        container.ScrollBar = false;
        container["ray_tracer_image"] = texView;
        layer.Controls["ray_tracer"] = container;
        container.Begin("ray_tracer");

        _renderer = new RayTracerRenderer(Width, Height, SamplesPerPixel, MaxDepth);
        _renderer.Start(Scene);
    }

    public void Tick()
    {
        var buf = _renderer?.ConsumeBuffer();
        if (buf != null)
            _texture?.SetData(buf);
    }
}
