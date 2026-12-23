//
// ISwapChain.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System;

namespace Fluint.Layer.Graphics.API;

/// <summary>
///     A colour target and a matching depth-stencil target that are resized together and whose colour image is
///     shown somewhere afterwards. Draw into it by passing its two views to
///     <see cref="ICommandList.SetRenderTarget" />.
///     <para>
///         The colour target is cleared to transparent and composited over the UI afterwards, so it follows the
///         premultiplied-alpha convention: the colour channels of a pixel are already multiplied by its alpha.
///         That is the only representation in which "draw a soft edge over whatever is there" works both over
///         opaque pixels and over still-empty ones. A pass that draws into it has to keep the convention: opaque
///         geometry multiplies its colour by its alpha as it writes, translucent geometry blends with
///         (source alpha, inverse source alpha) for colour and (one, inverse source alpha) for alpha.
///     </para>
/// </summary>
public interface ISwapChain : IDisposable
{
    /// <summary>
    ///     The colour target. <see cref="Modify" /> replaces it, so read it each frame instead of keeping it.
    /// </summary>
    TextureView TextureView
    {
        get;
    }

    /// <summary>
    ///     The depth-stencil target. <see cref="Modify" /> replaces it.
    /// </summary>
    TextureView DepthStencilView
    {
        get;
    }

    /// <summary>
    ///     Marks the frame as finished: after this call <see cref="TextureView" /> holds the image to show.
    /// </summary>
    void Present();

    /// <summary>
    ///     Recreates the targets with a new description, typically a new size.
    /// </summary>
    void Modify(SwapChainDescriptor descriptor);
}
