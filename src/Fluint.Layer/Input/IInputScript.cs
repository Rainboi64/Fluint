//
// IInputScript.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Input;

/// <summary>
///     A made-up mouse and keyboard for the real window, to test the editor from end to end. It takes the place of the
///     real ones, so everything from the panels to the tools behaves as if a person were there.
/// </summary>
/// <remarks>Off unless the program is started with <c>--scripted-input</c>, except for <see cref="Lead" />. A script stays in charge after its last step, until a person clicks or presses a key.</remarks>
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

    /// <summary>
    ///     True while the mouse and keyboard follow steps that an agent asked for, and for 30 frames after, until the UI has
    ///     seen the last of them. What is clicked meanwhile is not the person's decision. Steps typed into Fluint's
    ///     own console are the person's; when it is not known who asked, it counts as an agent.
    /// </summary>
    bool IsAgentPlaying
    {
        get;
    }

    /// <summary>Plays one entry per frame. The last one stays in force. Done when the frame after it has begun.</summary>
    Task PlayAsync(IReadOnlyList<InputScriptFrame> frames);

    /// <summary>
    ///     Lets somebody lead the mouse and the keyboard to show the person something, one frame after the other. Unlike a script for tests it works in every window, because the person has asked
    ///     for it and can end it at any moment: with the first click or key of theirs. That one does nothing else. It counts as <see cref="IsAgentPlaying" />.
    /// </summary>
    /// <param name="next">What is held in the next frame, or null when it is over. Called on the main thread at the start of every frame.</param>
    /// <param name="taken">The person has taken over.</param>
    /// <returns>Dispose it to stop.</returns>
    IDisposable Lead(Func<InputScriptFrame> next, Action taken);

    /// <summary>For the window: moves on. Called once at the start of every frame.</summary>
    void NextFrame();

    /// <summary>
    ///     For the window: a person used the real mouse or keyboard. Gives it back to them, unless steps are
    ///     still waiting or the script holds a button or a key. Whoever leads loses it at once.
    /// </summary>
    /// <returns>True when the real mouse and keyboard are in charge now.</returns>
    bool TryRelease();
}

/// <param name="Pointer">Where the mouse is, in window points.</param>
/// <param name="Keys">The keys that are down.</param>
/// <param name="Buttons">The mouse buttons that are down.</param>
/// <param name="Scroll">How far the wheel turns in this frame.</param>
/// <param name="Text">What is typed in this frame.</param>
/// <param name="Gestures">What the fingers do on the touchpad in this frame.</param>
public sealed record InputScriptFrame(Vector2 Pointer, IReadOnlySet<Key> Keys, IReadOnlySet<MouseButton> Buttons,
    Vector2 Scroll, string Text, GestureSnapshot Gestures = default);
