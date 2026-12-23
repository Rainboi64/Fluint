// 
// IViewportContext.cs
// 
// Copyright (C) 2022 Yaman Alhalabi
//

using System;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Graphics;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;
using Fluint.Layer.StateManagement;
using Fluint.Layer.UI;
using Fluint.Layer.Windowing;

namespace Fluint.Layer.Editor.Viewport;

[Initialization(InitializationMethod.Scoped)]
public interface IViewportContext : IModule, IStatefulContext
{
    ICamera Camera
    {
        get;
    }

    IInputManager InputManager
    {
        get;
    }

    IGestureManager GestureManager
    {
        get;
    }

    IBindingsManager BindingsManager
    {
        get;
    }

    Mathematics.Viewport Viewport
    {
        get;
    }

    Grid Grid
    {
        get;
    }

    Vector2i Location
    {
        get;
        set;
    }

    UIContext UIContext
    {
        get;
        set;
    }

    /// <summary>The viewport's panel has keyboard focus. Tools get the keyboard only while this is true.</summary>
    bool Focused
    {
        get;
        set;
    }

    /// <summary>
    ///     The mouse is over the viewport's picture and no other piece of UI is in the way. Tools get the mouse
    ///     only while this is true, or while a press that began over the viewport is still held.
    /// </summary>
    bool Hovered
    {
        get;
        set;
    }

    /// <summary>The viewport's tools and input routing. Available after <see cref="Start" />.</summary>
    IToolManager Tools
    {
        get;
    }

    void Start();
    void Update();
    void Resize(Mathematics.Viewport viewport);
    void AttachRenderer(IViewportRenderer renderer);

    // Add more useful events later...
    event EventHandler<TickEventArgs> OnTick;
}