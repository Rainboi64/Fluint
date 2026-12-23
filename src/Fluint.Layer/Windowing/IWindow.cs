//
// IWindow.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;

namespace Fluint.Layer.Windowing;

[Initialization(InitializationMethod.Scoped)]
public interface IWindow : IModule
{
    public IInputManager InputManager
    {
        get;
    }

    public IGestureManager GestureManager
    {
        get;
    }

    public IUILayer UILayer
    {
        get;
    }

    public IFrameProfiler Profiler
    {
        get;
    }

    public double FrameTime
    {
        get;
    }

    public string Title
    {
        get;
        set;
    }

    public Vector2i Size
    {
        get;
        set;
    }

    public Vector2i Location
    {
        get;
        set;
    }

    public Vector2i ScreenSize
    {
        get;
    }

    public Vector2 ScaleRate
    {
        get;
    }
    
    public bool VSync
    {
        get;
        set;
    }

    /// <summary>
    ///     While true, closing the window by its button or the system's quit command only sets
    ///     <see cref="IsCloseRequested" />. Whoever sets this shows a question ("Save changes?") and then calls
    ///     <see cref="Close" /> with this switched off.
    /// </summary>
    public bool AsksBeforeClosing
    {
        get;
        set;
    }

    /// <summary>Somebody tried to close the window while <see cref="AsksBeforeClosing" /> was set.</summary>
    public bool IsCloseRequested
    {
        get;
        set;
    }

    public event EventHandler Load;
    public event EventHandler<RenderEvent> Render;
    public event EventHandler<RenderEvent> Update;
    public event EventHandler<ResizeEvent> Resize;


    public void Close();
    public void OnLoad();
    public void OnRender(double delay);
    public void OnUpdate(double delay);
    public void OnStart();
    public void OnMouseWheelMoved(Vector2 offset);
    public void OnTextReceived(int unicode, string data);
    public void OnResize(int width, int height, Vector2 scaleRate);

    public void Puppet<TPuppet>() where TPuppet : IPuppet;

    /// <summary>
    ///     Queues <paramref name="action" /> to run on the window's thread at the start of the next frame.
    ///     Safe to call from any thread.
    /// </summary>
    public void Enqueue(Action action);
    public void SetProvider(in IWindowProvider provider);
}