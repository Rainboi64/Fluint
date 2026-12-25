//
// IWindowSurface.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.API.Common.Windowing;

/// <summary>
///     What an OpenGL device needs of the place it draws for, whoever made it: a window of the desktop, or the canvas
///     of a page.
/// </summary>
public interface IWindowSurface
{
    /// <summary>In pixels.</summary>
    Vector2i FramebufferSize
    {
        get;
    }

    /// <summary>Whether <see cref="Present" /> waits for the screen.</summary>
    bool VSync
    {
        set;
    }

    /// <summary>Makes its context the one that all calls of this thread go to.</summary>
    void MakeCurrent();

    /// <summary>Shows what was drawn.</summary>
    void Present();
}
