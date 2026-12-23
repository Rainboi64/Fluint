//
// IInputManager.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Windowing;

namespace Fluint.Layer.Input;

/// <summary>
///     An Interface for managing the input.
/// </summary>
[Initialization(InitializationMethod.Scoped)]
public interface IInputManager : IModule
{
    Vector2 MouseScroll
    {
        get;
    }

    Vector2 MouseScrollDelta
    {
        get;
    }

    /// <summary>
    ///     Gets the location of the mouse.
    /// </summary>
    /// <returns>the location of the mouse.</returns>
    Vector2 MouseLocation
    {
        get;
        set;
    }

    /// <summary>
    /// </summary>
    Vector2 LastMouseLocation
    {
        get;
    }

    /// <summary>
    /// </summary>
    Vector2 MouseMovementDelta
    {
        get;
    }

    void Load(IWindowProvider bindingContext);

    // Every query below describes the current frame. "Held" is a level (true for as long as the button is down);
    // "JustPressed" and "JustReleased" are edges (true for the single frame the level changes). See ButtonState.

    /// <summary>Level: the key is down right now.</summary>
    bool IsKeyHeld(Key key);

    /// <summary>Edge: the key went down this frame.</summary>
    bool IsKeyJustPressed(Key key);

    /// <summary>Edge: the key came up this frame.</summary>
    bool IsKeyJustReleased(Key key);

    /// <summary>Level: the mouse button is down right now.</summary>
    bool IsMouseButtonHeld(MouseButton button);

    /// <summary>Edge: the mouse button went down this frame.</summary>
    bool IsMouseButtonJustPressed(MouseButton button);

    /// <summary>Edge: the mouse button came up this frame.</summary>
    bool IsMouseButtonJustReleased(MouseButton button);
}
