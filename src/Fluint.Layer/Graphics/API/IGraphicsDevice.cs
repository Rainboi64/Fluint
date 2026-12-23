//
// IGraphicsDevice.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System;

namespace Fluint.Layer.Graphics.API;

/// <summary>
///     The backend's view of the GPU: there is exactly one per running editor, and it is the owner of last resort for
///     every GPU resource a <see cref="IGraphicsFactory" /> hands out.
///     <para>
///         Ownership works on two levels. Whoever asks the factory for a resource owns it and must
///         <see cref="IDisposable.Dispose" /> it when it is replaced or no longer needed. The device also keeps a
///         list of everything still alive, so at shutdown it can release what its owners forgot and say what that
///         was. Disposing the device releases every live resource; using one afterwards is an error.
///     </para>
/// </summary>
[Initialization(InitializationMethod.Singleton)]
public interface IGraphicsDevice : IModule, IDisposable
{
    /// <summary>
    ///     Short, stable identifier of the backend ("GL33", "GL46", "Metal", ...). This is the value a backend
    ///     selection setting is compared against.
    /// </summary>
    string BackendName
    {
        get;
    }

    /// <summary>
    ///     Where row 0 of a render target ends up when it is sampled as a texture. OpenGL puts it at the bottom,
    ///     every other API at the top. Code that shows a render target on screen (the viewport image) reads this
    ///     instead of assuming one or the other.
    /// </summary>
    bool IsTextureOriginBottomLeft
    {
        get;
    }

    /// <summary>
    ///     Number of resources created through this device that have not been disposed yet.
    /// </summary>
    int LiveResourceCount
    {
        get;
    }

    /// <summary>
    ///     Copies a colour texture back from the GPU, tightly packed in the texture's own format; the first row is
    ///     the one sampled at v = 0. It waits until the GPU has finished everything submitted so far, so it is for
    ///     screenshots and tests, not for every frame.
    /// </summary>
    byte[] ReadTexture(TextureView view);
}
