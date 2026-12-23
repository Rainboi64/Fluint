//
// IPipeline.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System;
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
}
