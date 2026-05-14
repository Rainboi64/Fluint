// 
// CameraControl.cs
// 
// Copyright (C) 2022 Yaman Alhalabi

using Fluint.Editor.Base.Gizmos;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Editor;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Editor.Viewport;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using ImGuiNET;

namespace Fluint.Editor.Layout.Controls;

public class CameraControl : Control
{
    private readonly IContainer       _container;
    private readonly IViewport        _viewport;
    private readonly IViewportContext _viewportContext;
    private readonly ModulePacket     _packet;
    private TransformGizmo            _transformGizmo;
    private ViewCubeRenderer          _viewCubeRenderer;

    public CameraControl(ModulePacket packet)
    {
        _packet          = packet;
        _viewportContext = packet.CreateScoped<IViewportContext>();

        var localizationManager = packet.GetSingleton<ILocalizationManager>();
        var graphicsFactory     = packet.CreateScoped<IGraphicsFactory>();

        var swapChain =
            graphicsFactory.CreateSwapchain(new SwapChainDescriptor(750, 750, false, false, SwapEffect.Discard));

        _viewport           = packet.CreateScoped<IViewport>();
        _viewport.SwapChain = swapChain;

        var viewportRenderer     = packet.CreateScoped<IViewportRenderer>();
        viewportRenderer.SwapChain = swapChain;
        _viewportContext.AttachRenderer(viewportRenderer);

        _container            = packet.CreateScoped<IContainer>();
        _container.Title      = localizationManager.Fetch("camera");
        _container.ScrollBar  = false;

        _container.Add("Viewport", _viewport);
        Children.Add(_container);
    }

    public override void Begin(string name, UIContext context)
    {
        base.Begin(name, context);
        _viewportContext.UIContext = context;
        _viewportContext.Start();

        _transformGizmo   = new TransformGizmo(
            _packet.GetSingleton<IGeometrySystem>(),
            _packet.GetSingleton<IUndoStack>());
        _viewCubeRenderer = new ViewCubeRenderer(_viewportContext.Camera);

        var camera = _viewportContext.Camera;
        _viewport.OverlayAction = () =>
        {
            var io         = ImGui.GetIO();
            var viewProj   = camera.GetViewMatrix() * camera.GetProjectionMatrix();
            var vpPos      = new Vector2(ImGui.GetItemRectMin().X,  ImGui.GetItemRectMin().Y);
            var vpSize     = new Vector2(ImGui.GetItemRectSize().X, ImGui.GetItemRectSize().Y);
            var mousePos   = new Vector2(io.MousePos.X,   io.MousePos.Y);
            var mouseDelta = new Vector2(io.MouseDelta.X, io.MouseDelta.Y);
            bool mouseDown = ImGui.IsMouseClicked(ImGuiMouseButton.Left);
            bool mouseUp   = ImGui.IsMouseReleased(ImGuiMouseButton.Left);

            _transformGizmo.Tick(mousePos, mouseDelta, mouseDown, mouseUp, viewProj, vpPos, vpSize);
            _viewCubeRenderer.Tick(mousePos, mouseDown, vpPos, vpSize);
        };
    }

    public override void Tick()
    {
        _viewportContext.Focused = _container.IsFocused;
        _viewportContext.Update();

        if (_viewport.Size != _container.Size || _container.Location != _viewportContext.Location)
        {
            Resize();
        }

        base.Tick();
    }

    private void Resize()
    {
        if (_container.Size.X <= 0 || _container.Size.Y <= 0)
        {
            return;
        }

        _viewportContext.Location = _container.Location;
        var viewport = new Viewport(0, 0, _container.Size.X, _container.Size.Y, 0.01f, 100000f);

        _viewport.Size = _container.Size;
        _viewportContext.Resize(viewport);
    }
}