//
// BackendPipeline.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using System.Collections.Generic;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.API.Common;

/// <summary>
///     A constant block the shaders of a pipeline read: which slot it comes from and how many bytes it covers.
/// </summary>
public readonly record struct UniformBlock(string Name, int Slot, int SizeInBytes);

/// <summary>
///     The part of a pipeline that is the same for every API: the state it was created with.
/// </summary>
public abstract class BackendPipeline : GraphicsResource, IPipeline
{
    protected BackendPipeline(GraphicsDeviceBase device, IShader vertexShader, IShader pixelShader,
        IBlendState blendState, IDepthStencilState depthStencilState, IRasterizerState rasterizerState,
        Viewport viewport, PrimitiveTopology primitiveTopology) : base(device)
    {
        VertexShader = vertexShader;
        PixelShader = pixelShader;
        Viewport = viewport;
        PrimitiveTopology = primitiveTopology;

        try
        {
            if (vertexShader?.Stage != ShaderStage.Vertex || pixelShader?.Stage != ShaderStage.Pixel)
            {
                throw new ArgumentException("A pipeline needs one vertex shader and one pixel shader.");
            }

            Blend = BlendState.From(blendState);
            DepthStencil = DepthStencilState.From(depthStencilState);
            Rasterizer = RasterizerState.From(rasterizerState);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public BlendState Blend
    {
        get;
    }

    public DepthStencilState DepthStencil
    {
        get;
    }

    public RasterizerState Rasterizer
    {
        get;
    }

    public abstract IReadOnlyList<UniformBlock> UniformBlocks
    {
        get;
    }

    public virtual void Prepare(IReadOnlyList<TextureView> colors, TextureView depth, int vertexStride)
    {
    }

    public PrimitiveTopology PrimitiveTopology
    {
        get;
    }

    public IShader VertexShader
    {
        get;
    }

    public IShader PixelShader
    {
        get;
    }

    public abstract IInputLayout InputLayout
    {
        get;
    }

    IRasterizerState IPipeline.RasterizerState => Rasterizer;

    IDepthStencilState IPipeline.DepthStencilState => DepthStencil;

    IBlendState IPipeline.BlendState => Blend;

    public Viewport Viewport
    {
        get;
        set;
    }

    /// <summary>
    ///     Catches a mistake the graphics APIs answer with undefined behaviour instead of an error: a constant
    ///     buffer that is missing, or smaller than the block the shader reads.
    /// </summary>
    public void CheckConstantBuffers(string passName, ReadOnlySpan<BackendConstantBuffer> bound)
    {
        foreach (var block in UniformBlocks)
        {
            var buffer = block.Slot < bound.Length ? bound[block.Slot] : null;

            if (buffer == null)
            {
                throw new EngineApiException(Device.BackendName,
                    $"pass '{passName}': shader block '{block.Name}' reads constant buffer slot {block.Slot}, but this list bound nothing there");
            }

            buffer.ThrowIfDisposed();

            if (buffer.SizeInBytes < block.SizeInBytes)
            {
                throw new EngineApiException(Device.BackendName,
                    $"pass '{passName}': shader block '{block.Name}' reads {block.SizeInBytes} bytes from slot {block.Slot}, but the constant buffer bound there holds only {buffer.SizeInBytes}");
            }
        }
    }
}
