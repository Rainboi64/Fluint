// 
// ViewportContext.cs
// 
// Copyright (C) 2022 Yaman Alhalabi

using System;
using System.Collections.Generic;
using Fluint.Layer.Configuration;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Editor.Viewport;
using Fluint.Layer.Graphics;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;
using Fluint.Layer.StateManagement;
using Fluint.Layer.UI;
using Fluint.Layer.Windowing;

namespace Fluint.Editor.Base.Viewport;

public class ViewportContext : IViewportContext
{
    private readonly IConfigurationManager _configurationManager;
    private readonly ModulePacket _packet;
    private readonly Dictionary<Type, IState> _toolState = new();
    private IViewportRenderer _viewportRenderer;

    public ViewportContext(ModulePacket packet)
    {
        _packet = packet;
        _configurationManager = packet.GetSingleton<IConfigurationManager>();
        BindingsManager = packet.CreateScoped<IBindingsManager>();
        InputManager = packet.CreateScoped<IInputManager>();
    }

    public ICamera Camera
    {
        get;
        private set;
    }

    public IInputManager InputManager
    {
        get;
        private set;
    }

    public IGestureManager GestureManager
    {
        get;
        private set;
    }

    public IBindingsManager BindingsManager
    {
        get;
    }

    public Layer.Mathematics.Viewport Viewport
    {
        get;
        private set;
    }

    public Grid Grid
    {
        get;
        private set;
    }

    public Vector2i Location
    {
        get;
        set;
    }

    public UIContext UIContext
    {
        get;
        set;
    }

    public bool Focused
    {
        get;
        set;
    }

    public void Start()
    {
        Camera = _viewportRenderer.Camera;
        Grid = _viewportRenderer.Grid;

        var cameraConfig = _configurationManager.Get<CameraConfiguration>();

        Camera.Fov = cameraConfig.FOV;

        Camera.Viewport = new Layer.Mathematics.Viewport(0, 0, 500, 500, cameraConfig.MinDepth, cameraConfig.MaxDepth);
        Camera.ProjectionMode = cameraConfig.ProjectionMode;
        Camera.Position = new Vector3(0f, 5f, 10f);
        Camera.Zoom = cameraConfig.Zoom;
        Camera.Pitch = -27f;

        _viewportRenderer.Start();

        InputManager = UIContext.Window.InputManager;
        GestureManager = UIContext.Window.GestureManager;
        BindingsManager.InputManager = InputManager;

        var tools = _packet.GetInstances<ITool>();
        foreach (var tool in tools)
        {
            tool.Begin(this);
        }
    }

    public void Update()
    {
        GestureManager.Update();
        OnTick?.Invoke(this, new TickEventArgs(UIContext.Window.FrameTime));
        _viewportRenderer.Render();
    }

    public void Resize(Layer.Mathematics.Viewport viewport)
    {
        Viewport = viewport;
        Camera.Viewport = new Layer.Mathematics.Viewport(viewport.X, viewport.Y, viewport.Width, viewport.Height,
            Camera.Viewport.MinDepth, Camera.Viewport.MaxDepth);
        _viewportRenderer.Resize(viewport);
    }

    public void AttachRenderer(IViewportRenderer renderer)
    {
        _viewportRenderer = renderer;
    }

    public event EventHandler<TickEventArgs> OnTick;

    public void AddState<T>(T state) where T : IState
    {
        _toolState.Add(typeof(T), state);
    }

    public T GetState<T>() where T : IState
    {
        return (T)_toolState[typeof(T)];
    }
}