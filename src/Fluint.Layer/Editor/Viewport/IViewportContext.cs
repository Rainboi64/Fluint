// 
// IViewportContext.cs
// 
// Copyright (C) 2022 Yaman Alhalabi
//

using System;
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

    bool Focused
    {
        get;
        set;
    }

    void Start();
    void Update();
    void Resize(Mathematics.Viewport viewport);
    void AttachRenderer(IViewportRenderer renderer);

    // Add more useful events later...
    event EventHandler<TickEventArgs> OnTick;
}