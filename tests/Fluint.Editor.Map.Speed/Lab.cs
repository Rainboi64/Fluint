//
// Lab.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Rendering;
using Fluint.Editor.Map.Scene;
using Fluint.Graphics.API.Common;
using Fluint.Graphics.API.GL33;
using Fluint.Graphics.API.GLCommon;
using Fluint.Graphics.API.Metal;
using Fluint.Graphics.API.VK;
using Fluint.Layer;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Ecs;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Lights;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Runtime;
using Fluint.Layer.UI;
using Fluint.Storage;
using OpenTK.Windowing.Desktop;

namespace Fluint.Editor.Map.Speed;

/// <summary>A level, the views of the map editor and a graphics card, without panels and without a window that anybody sees.</summary>
internal sealed class Lab : IDisposable
{
    private readonly GraphicsDeviceBase _device;
    private readonly IGraphicsFactory _factory;
    private readonly ITexture _small;
    private readonly InstancedView<IReadOnlyList<ViewLookEntry>> _looks;
    private readonly NativeWindow _window;
    private long _scripts;

    public Lab(string backend, string? project = null, Action<ModuleCollection>? more = null)
    {
        _device = backend.ToUpperInvariant() switch
        {
            "GL33" => new GL33Device(null),
            "METAL" => new MetalDevice(null),
            "VK" => new VulkanDevice(null),
            _ => throw new ArgumentException($"Unknown backend '{backend}'. Use GL33, Metal or VK.")
        };
        var settings = new NativeWindowSettings { StartVisible = false, StartFocused = false, ClientSize = new OpenTK.Mathematics.Vector2i(64, 64) };
        _device.ConfigureWindow(settings);
        _window = new NativeWindow(settings);
        _device.AttachWindow(_window);
        _factory = _device switch
        {
            MetalDevice => new MetalGraphicsFactory(_device),
            VulkanDevice => new VulkanGraphicsFactory(_device),
            _ => new GLGraphicsFactory(_device)
        };
        _small = _factory.CreateTextureFactory().CreateTexture(1, 1, Format.R8G8B8A8UNorm);
        _small.SetData(new byte[4]);

        Workspace = new LevelWorkspace(project ?? Directory.CreateTempSubdirectory("fluint-speed-").FullName);
        var modules = ModulesManager.LoadManifest(ModulesManager.GenerateManifest(Path.Combine(AppContext.BaseDirectory, "base")), configure: services =>
        {
            services.AddInstance<ILevelFileStore>(new LevelFileStore());
            services.AddInstance(Workspace);
            services.AddInstance<IImageReader>(new ImageReader());
            more?.Invoke(services);
        });
        Packet = modules.GenerateModulePacket(null);
        _looks = Packet.ViewInstances(modules => ViewLooks.Among([.. modules, new MaterialsLook()])); // The editor itself is not among the modules here.
        Document = Get<ILevelDocuments>().Create();
        Session = Document.OpenSession("speed");
        Scene = NewScene();
        Renderer = NewRenderer();
    }

    public LevelWorkspace Workspace { get; }

    public ModulePacket Packet { get; }

    public LevelDocument Document { get; set; }

    public LevelSession Session { get; private set; }

    public MapScene Scene { get; private set; }

    public MapRenderer Renderer { get; private set; }

    /// <summary>What every view is drawn as. Without one, as it was before there were looks: the 3D view with materials, the flat ones with all edges.</summary>
    public string? Look { get; set; }

    public IReadOnlyList<ViewLookEntry> Looks => _looks.Value;

    public IGraphicsFactory Factory => _factory;

    public double GpuMilliseconds => _device.GpuMilliseconds;

    public long GpuMemory => _device.GpuMemory;

    public void Dispose()
    {
        Renderer.Dispose();
        Packet.Dispose();
        _small.Dispose();
        _device.Dispose();
        _window.Dispose();
    }

    public T Get<T>() where T : class, IModule
    {
        return Packet.GetSingleton<T>();
    }

    /// <summary>As when another level is opened in a window: what draws it stays.</summary>
    public void Show(LevelDocument document)
    {
        (Document, Session) = (document, document.OpenSession("speed"));
    }

    /// <summary>As when the module is replaced, or another level is opened in a new window.</summary>
    public void Restart(LevelDocument? document = null)
    {
        Renderer.Dispose();
        if (document != null)
        {
            (Document, Session) = (document, document.OpenSession("speed"));
        }

        (Scene, Renderer) = (NewScene(), NewRenderer());
    }

    public void Do(string edits)
    {
        var result = Get<ILevelEditor>().ExecuteJson(Session, edits);
        if (!result.Ok)
        {
            throw new InvalidOperationException($"{result.Error?.Message} {result.Error?.Hint}");
        }
    }

    public StableId Id(string name)
    {
        return Document.IdOf(Document.FindByName(name).Single());
    }

    /// <summary>What levels get in addition: nothing, "sky", or "mist" for a sky and mist.</summary>
    public string Air
    {
        get;
        set;
    } = "";

    /// <summary>How finely looks are drawn. Never automatic, because what is measured must not depend on how fast it was before.</summary>
    public PictureQuality Quality
    {
        get;
        set;
    } = PictureQuality.Balanced;

    /// <summary>Whether looks that can do so show hidden lines.</summary>
    public bool ShowsHidden
    {
        get;
        set;
    }

    public TextureView Draw(MapView view, float scale, IReadOnlyCollection<StableId>? selected = null, IReadOnlyCollection<StableId>? others = null,
        StableId hovered = default, (SceneObject, LevelSelection, IReadOnlyList<SolidElement>)? edited = null)
    {
        if (Get<IMaterialScripts>().Version is var made && made != _scripts)
        {
            _scripts = made;
            Scene.NoticeMaterials(); // As the editor does.
        }

        Scene.Update(Document);
        Renderer.Update(Scene, new Palette(new ThemeValues()), selected ?? [], others ?? [], hovered, edited);
        return Renderer.Draw(view, new Vector2(scale, scale), 1, Look ?? (view.IsFlat ? "wireframe" : ViewLooks.Materials), ShowsHidden, Quality);
    }

    /// <summary>Several views in one frame, as in a window.</summary>
    public void Draw(IEnumerable<MapView> views, float scale)
    {
        Scene.Update(Document);
        Renderer.Update(Scene, new Palette(new ThemeValues()), [], [], default, null);
        foreach (var view in views)
        {
            Renderer.Draw(view, new Vector2(scale, scale), 1, Look ?? (view.IsFlat ? "wireframe" : ViewLooks.Materials), ShowsHidden, Quality);
        }
    }

    /// <summary>Waits until the graphics card has nothing to do any more.</summary>
    public void Finish()
    {
        _device.ReadTexture(_small.View);
        _device.ThrowOnError("measuring");
    }

    /// <summary>The numbers in a texture as they are.</summary>
    public byte[] ReadRaw(TextureView view)
    {
        return _device.ReadTexture(view);
    }

    /// <summary>The picture, with the first row at the top.</summary>
    public byte[] Read(TextureView view)
    {
        var pixels = _device.ReadTexture(view);
        if (_device.IsTextureOriginBottomLeft)
        {
            var stride = view.Width * 4;
            var rows = pixels.Chunk(stride).Reverse().ToList();
            pixels = [.. rows.SelectMany(row => row)];
        }

        return pixels;
    }

    private MapScene NewScene()
    {
        var forms = Packet.ViewInstances<IReadOnlyList<EntityForm>>(modules => [.. modules.OfType<IEntityCatalog>().SelectMany(catalog => catalog.Forms)]);
        return new MapScene(Get<ISolidTriangulator>()) { FormOf = name => forms.Value.FirstOrDefault(form => form.ClassName == name) };
    }

    private MapRenderer NewRenderer()
    {
        return new MapRenderer(_factory, Get<IMaterialPalette>(), new Palette(new ThemeValues()), Get<IMaterialImages>(), Get<IMaterials>(), Get<ILevelLights>(), Get<IMaterialScripts>())
        {
            Looks = () => _looks.Value,
            ScriptFailed = (path, exception) => throw new InvalidOperationException($"The script '{path}' cannot be drawn: {exception.Message}", exception),
            Failed = (look, exception) => throw new InvalidOperationException($"The look '{look.Name}' cannot be drawn: {exception.Message}", exception)
        };
    }
}
