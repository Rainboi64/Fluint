//
// IWindowProvider.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Threading;
using Fluint.Layer.Windowing;

namespace Fluint.Layer.Graphics.API;

[Initialization(InitializationMethod.Scoped)]
public interface IWindowProvider : IModule
{
    IWindow Client
    {
        get;
    }

    public IntPtr NativeWindowHandle
    {
        get;
    }

    public string WindowTitle
    {
        get;
        set;
    }

    public bool WindowVSync
    {
        get;
        set;
    }

    public Vector2i WindowSize
    {
        get;
        set;
    }

    public Vector2i WindowLocation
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

    /// <summary>
    ///     Marshals work onto the thread that runs this window's loop. The provider drains it once per frame.
    /// </summary>
    public IMainThreadDispatcher Dispatcher
    {
        get;
    }

    /// <summary>Whether the window keeps the pointer: nobody sees it, and it moves without an end.</summary>
    public bool IsPointerHeld
    {
        get;
        set;
    }

    /// <summary>The text that was copied last, here or in another program. Empty when it is something else.</summary>
    public string Clipboard
    {
        get;
        set;
    }

    public void SetMouseLocation(Vector2 location);
    public void Adopt(IWindow window);

    /// <summary>
    ///     Begins with the frames. Where the program owns its loop, as on the desktop, this returns when the window was closed. Where
    ///     somebody else does, as in a page, it returns at once and the frames come later.
    /// </summary>
    public void Start();
    void Close();
}