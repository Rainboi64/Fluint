//
// IInputScript.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.Threading.Tasks;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Input;

/// <summary>
///     A made-up mouse and keyboard for the real window, to test the editor from end to end. It takes the place of the
///     real ones, so everything from the panels to the tools behaves as if a person were there.
/// </summary>
/// <remarks>Off unless the program is started with <c>--scripted-input</c>. From the first script on, the real mouse is ignored.</remarks>
[Initialization(InitializationMethod.Singleton)]
public interface IInputScript : IModule
{
    /// <summary>Set by the host at the start.</summary>
    bool IsEnabled
    {
        get;
        set;
    }

    /// <summary>What is held in this frame, or null while the real mouse and keyboard are in charge.</summary>
    InputScriptFrame Current
    {
        get;
    }

    /// <summary>What was held in the frame before.</summary>
    InputScriptFrame Previous
    {
        get;
    }

    /// <summary>Plays one entry per frame. The last one stays in force. Done when the frame after it has begun.</summary>
    Task PlayAsync(IReadOnlyList<InputScriptFrame> frames);

    /// <summary>For the window: moves on. Called once at the start of every frame.</summary>
    void NextFrame();
}

/// <param name="Pointer">Where the mouse is, in window points.</param>
/// <param name="Keys">The keys that are down.</param>
/// <param name="Buttons">The mouse buttons that are down.</param>
/// <param name="Scroll">How far the wheel turns in this frame.</param>
/// <param name="Text">What is typed in this frame.</param>
public sealed record InputScriptFrame(Vector2 Pointer, IReadOnlySet<Key> Keys, IReadOnlySet<MouseButton> Buttons,
    Vector2 Scroll, string Text);
