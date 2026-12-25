//
// IPipeline.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System;
using System.Collections.Generic;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Graphics.API;

/// <summary>
///     Everything that stays fixed while a batch of geometry is drawn: the shader pair, how vertices are laid out,
///     and the blend, depth-stencil and rasterizer state. None of the state properties is ever null; a state that
///     was not specified at creation holds the backend's default object for it.
/// </summary>
public interface IPipeline : IDisposable
{
    PrimitiveTopology PrimitiveTopology
    {
        get;
    }

    IShader VertexShader
    {
        get;
    }

    IShader PixelShader
    {
        get;
    }

    IInputLayout InputLayout
    {
        get;
    }

    IRasterizerState RasterizerState
    {
        get;
    }

    IDepthStencilState DepthStencilState
    {
        get;
    }

    IBlendState BlendState
    {
        get;
    }

    /// <summary>
    ///     The viewport <see cref="ICommandList.Begin" /> applies. It is read when the pass is recorded.
    /// </summary>
    Viewport Viewport
    {
        get;
        set;
    }

    /// <summary>
    ///     Does now what would otherwise happen when something is drawn into such targets for the first time: some backends only
    ///     compile then. Whoever draws with it later does not have to wait.
    /// </summary>
    /// <param name="colors">Targets of the same formats.</param>
    /// <param name="depth">The same for the depth, or null.</param>
    /// <param name="vertexStride">The size of a vertex in bytes. It does not matter when the shader reads no vertices.</param>
    void Prepare(IReadOnlyList<TextureView> colors, TextureView depth, int vertexStride);
}
