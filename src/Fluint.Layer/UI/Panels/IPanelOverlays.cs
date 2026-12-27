//
// IPanelOverlays.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.UI.Panels;

/// <summary>Shows the overlays over the window that is being drawn. For the main thread only.</summary>
[Initialization(InitializationMethod.Singleton)]
public interface IPanelOverlays : IModule
{
    /// <summary>The overlay to search and run everything with, which the editor has a key for. The module that brings it uses this id.</summary>
    const string Commander = "commander";

    /// <summary>
    ///     Whether an overlay has the keyboard. Until it is closed, and on the frame on which it closes, no key and no click means
    ///     anything to the rest of the window.
    /// </summary>
    bool HasKeyboard
    {
        get;
    }

    /// <summary>Whether one that is a box over the others has the keyboard: not one that fills the window, over which such a box and the picture of the keys can still be opened.</summary>
    bool HasBox
    {
        get;
    }

    /// <summary>Where the overlays without the keyboard are now at the lower edge, such as a message, or null. Who opens something for a moment does not cover them.</summary>
    (Vector2 Position, Vector2 Size)? Lines
    {
        get;
    }

    /// <summary>Whether a loaded module has this overlay.</summary>
    bool Has(string overlay);

    /// <summary>Opens an overlay, or closes it when it is open.</summary>
    /// <param name="overlay">Its id.</param>
    /// <returns>False when no loaded module has it.</returns>
    bool Toggle(string overlay);

    /// <summary>Draws those that are open. After everything else of the window, on every frame.</summary>
    /// <param name="position">The upper left corner of the window.</param>
    /// <param name="size">How large it is.</param>
    /// <param name="isHeld">True while a dialog has the person's attention: nothing can be used, and nothing fades.</param>
    /// <param name="fades">
    ///     False while something waits for the person, such as the question whether code may run. The window says so, because no panel
    ///     may know these questions: it could answer one.
    /// </param>
    /// <param name="free">
    ///     Where the overlays without the keyboard can be, so that they cover no button of another panel. The whole window when it is null.
    /// </param>
    void Draw(Vector2 position, Vector2 size, bool isHeld = false, bool fades = true, (Vector2 Position, Vector2 Size)? free = null);

    /// <summary>Draws those that are glass over the window, see <see cref="OverlayPlace.IsGlass" />. The very last on every frame, after the wheel too.</summary>
    void DrawGlass(Vector2 position, Vector2 size);
}
