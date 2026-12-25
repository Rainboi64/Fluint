//
// ExplicitGraphicsFactory.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using Fluint.Layer.Graphics.API;

namespace Fluint.Graphics.API.Common.Explicit;

/// <summary>
///     The buffers of an explicit API are the same classes for each; only the memory behind them differs.
/// </summary>
public abstract class ExplicitGraphicsFactory : GraphicsFactoryBase
{
    private readonly ExplicitDevice _device;

    protected ExplicitGraphicsFactory(ExplicitDevice device) : base(device)
    {
        _device = device;
    }

    // Vulkan and Metal allow it, and what the shared code keeps of shaders and pipelines has locks.
    public override bool CanCompileAnywhere => true;

    public override unsafe IConstantBuffer CreateConstantBuffer<T>(T constants)
    {
        return new ExplicitConstantBuffer(_device, new ReadOnlySpan<byte>(&constants, sizeof(T)));
    }

    public override IVertexBuffer CreateVertexBuffer<T>(T[] vertices)
    {
        var buffer = new ExplicitVertexBuffer(_device);
        buffer.Initialize<T>(vertices);
        return buffer;
    }

    public override IIndexBuffer CreateIndexBuffer<T>(T[] indices)
    {
        var buffer = new ExplicitIndexBuffer(_device);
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
        return new ExplicitStructuredBuffer(_device);
    }
}
