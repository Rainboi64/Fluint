//
// NoPanels.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System.Collections.Generic;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;

namespace Fluint.Windowing.Browser;

/// <summary>A window needs a UI layer. In a page there are no panels yet, so this one draws nothing.</summary>
public sealed class NoPanels : IUILayer
{
    public IDictionary<string, IGuiComponent> Controls
    {
        get;
    } = new Dictionary<string, IGuiComponent>();

    public void Load()
    {
    }

    public void Render()
    {
    }
}

/// <summary>The same for keys and the mouse: nothing is ever pressed.</summary>
public sealed class NoInput : IInputManager
{
    public Vector2 MouseScroll => Vector2.Zero;

    public Vector2 MouseScrollDelta => Vector2.Zero;

    public Vector2 MouseLocation
    {
        get;
        set;
    }

    public Vector2 LastMouseLocation => MouseLocation;

    public Vector2 MouseMovementDelta => Vector2.Zero;

    public Vector2? HeldAt
    {
        get;
        set;
    }

    public void Load(IWindowProvider bindingContext)
    {
    }

    public bool IsKeyHeld(Key key)
    {
        return false;
    }

    public bool IsKeyJustPressed(Key key)
    {
        return false;
    }

    public bool IsKeyJustReleased(Key key)
    {
        return false;
    }

    public bool IsMouseButtonHeld(MouseButton button)
    {
        return false;
    }

    public bool IsMouseButtonJustPressed(MouseButton button)
    {
        return false;
    }

    public bool IsMouseButtonJustReleased(MouseButton button)
    {
        return false;
    }
}
