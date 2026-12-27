//
// IReadback.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;

namespace Fluint.Layer.Graphics.API;

/// <summary>
///     Brings pixels back from the graphics card without waiting for it, a few frames later. It also shows that the
///     card has really done what it was given: whoever sends it a lot of work can write a number into a small texture at
///     the end, and only goes on when that number has come back.
/// </summary>
public interface IReadback : IDisposable
{
    /// <summary>
    ///     Whether something was asked for that nobody has taken yet.
    /// </summary>
    bool IsAsked
    {
        get;
    }

    /// <summary>
    ///     How long the card has worked on the frame that the last pixels came with, in milliseconds. 0 where that cannot be found out.
    /// </summary>
    double Milliseconds
    {
        get;
    }

    /// <summary>
    ///     Copies a colour texture as it is after everything that was submitted so far. Do not draw into it again before it was taken.
    /// </summary>
    void Ask(TextureView view);

    /// <summary>
    ///     The pixels, in the form of <see cref="IGraphicsDevice.ReadTexture" />, or null as long as they are not there.
    /// </summary>
    /// <param name="waits">Whether to wait for them. For pictures that nobody looks at while they are made.</param>
    byte[] Take(bool waits = false);
}
