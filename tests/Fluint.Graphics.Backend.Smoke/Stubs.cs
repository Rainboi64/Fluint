//
// Stubs.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using Fluint.Layer.Configuration;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.Windowing;

namespace Fluint.Graphics.Backend.Smoke;

/// <summary>
///     Just enough of a window for the UI renderer: a size and a scale.
/// </summary>
internal sealed class StubWindow : IWindow
{
    public StubWindow(int width, int height)
    {
        Size = new Vector2i(width, height);
    }

    public IInputManager InputManager
    {
        get;
    } = System.Reflection.DispatchProxy.Create<IInputManager, IdleInput>();

    public IGestureManager GestureManager => null;
    public IUILayer UILayer => null;
    public bool AsksBeforeClosing { get; set; }
    public bool IsCloseRequested { get; set; }
    public IFrameProfiler Profiler => null;
    public double FrameTime => 1.0 / 60.0;

    public string Title
    {
        get;
        set;
    } = "Smoke";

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

    public Vector2i ScreenSize => Size;
    public Vector2 ScaleRate => new(1f, 1f);

    public bool VSync
    {
        get;
        set;
    }

#pragma warning disable CS0067 // The interface requires the events; nothing here raises them.
    public event EventHandler Load;
    public event EventHandler<RenderEvent> Render;
    public event EventHandler<RenderEvent> Update;
    public event EventHandler<ResizeEvent> Resize;
#pragma warning restore CS0067

    public void Close()
    {
    }

    public void OnLoad()
    {
    }

    public void OnRender(double delay)
    {
    }

    public void OnUpdate(double delay)
    {
    }

    public void OnStart()
    {
    }

    public void OnMouseWheelMoved(Vector2 offset)
    {
    }

    public void OnTextReceived(int unicode, string data)
    {
    }

    public void OnResize(int width, int height, Vector2 scaleRate)
    {
    }

    public void Puppet<TPuppet>() where TPuppet : IPuppet
    {
    }

    public void Enqueue(Action action)
    {
        action();
    }

    public void SetProvider(in IWindowProvider provider)
    {
    }
}

/// <summary>
///     Hands out a UI configuration without font files, so ImGui falls back to its built-in font.
/// </summary>
internal sealed class StubConfiguration : IConfigurationManager
{
    public T Get<T>() where T : IConfiguration
    {
        if (typeof(T) == typeof(UIConfiguration))
        {
            return (T)(IConfiguration)new UIConfiguration { Fonts = [] };
        }

        return Activator.CreateInstance<T>();
    }

    public void Add(IConfiguration configuration)
    {
    }

    public void Save()
    {
    }

    public bool Contains<T>() where T : IConfiguration
    {
        return true;
    }
}

/// <summary>
///     An input manager for which nothing is ever pressed: every call returns the default of its type.
/// </summary>
public class IdleInput : System.Reflection.DispatchProxy
{
    protected override object Invoke(System.Reflection.MethodInfo targetMethod, object[] args)
    {
        var type = targetMethod!.ReturnType;
        return type.IsValueType && type != typeof(void) ? Activator.CreateInstance(type) : null;
    }
}
