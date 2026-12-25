//
// GLGraphicsFactory.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System;
using Fluint.Graphics.API.Common;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.API.GLCommon;

/// <summary>
///     The factory of every OpenGL backend. It contains no version-specific code: anything that differs between
///     OpenGL versions goes through the <see cref="GLDevice" /> the module system supplies.
/// </summary>
public sealed class GLGraphicsFactory : GraphicsFactoryBase
{
    private readonly GLDevice _device;

    public GLGraphicsFactory(IGraphicsDevice device) : base(GLDevice.From(device))
    {
        _device = GLDevice.From(device);
    }

    public override unsafe IConstantBuffer CreateConstantBuffer<T>(T constants)
    {
        return new GLConstantBuffer(_device, new ReadOnlySpan<byte>(&constants, sizeof(T)));
    }

    public override IPipeline CreatePipeline(Shader vertexShader, Shader pixelShader, IInputLayout inputLayout,
        IBlendState blendState, IDepthStencilState depthStencilState, IRasterizerState rasterizerState,
        Viewport viewport, PrimitiveTopology primitiveTopology)
    {
        return new GLPipeline(_device, AsGLShader(vertexShader), AsGLShader(pixelShader), inputLayout, blendState,
            depthStencilState, rasterizerState, viewport, primitiveTopology);
    }

    public override ISampler CreateSampler(TextureAddressMode addressModeU, TextureAddressMode addressModeV,
        Filter filter, ComparisonFunction comparisonFunction)
    {
        return new GLSampler(_device, addressModeU, addressModeV, filter, comparisonFunction);
    }

    public override IVertexBuffer CreateVertexBuffer<T>(T[] vertices)
    {
        var buffer = new GLVertexBuffer(_device);
        buffer.Initialize<T>(vertices);
        return buffer;
    }

    public override IIndexBuffer CreateIndexBuffer<T>(T[] indices)
    {
        var buffer = new GLIndexBuffer(_device);
        try
        {
            buffer.Initialize<T>(indices);
        }
        catch
        {
            buffer.Dispose();
            throw;
        }

        return buffer;
    }

    public override IStructuredBuffer CreateStructuredBuffer()
    {
        return _device.CreateStructuredBuffer();
    }

    protected override Shader NewShader()
    {
        return new GLShader(_device);
    }

    private static GLShader AsGLShader(Shader shader)
    {
        return shader as GLShader ?? throw new ArgumentException("The shader was not created by the OpenGL backend.");
    }
}
