//
// MetalGraphicsFactory.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using Fluint.Graphics.API.Common.Explicit;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.API.Metal;

public sealed class MetalGraphicsFactory : ExplicitGraphicsFactory
{
    private readonly MetalDevice _device;

    public MetalGraphicsFactory(IGraphicsDevice device) : base(From(device))
    {
        _device = From(device);
    }

    public override IPipeline CreatePipeline(Shader vertexShader, Shader pixelShader, IInputLayout inputLayout,
        IBlendState blendState, IDepthStencilState depthStencilState, IRasterizerState rasterizerState,
        Viewport viewport, PrimitiveTopology primitiveTopology)
    {
        return new MetalPipeline(_device, AsMetalShader(vertexShader), AsMetalShader(pixelShader), inputLayout,
            blendState, depthStencilState, rasterizerState, viewport, primitiveTopology);
    }

    public override ISampler CreateSampler(TextureAddressMode addressModeU, TextureAddressMode addressModeV,
        Filter filter, ComparisonFunction comparisonFunction)
    {
        return new MetalSampler(_device, addressModeU, addressModeV, filter, comparisonFunction);
    }

    protected override Shader NewShader()
    {
        return new MetalShader(_device);
    }

    private static MetalDevice From(IGraphicsDevice device)
    {
        return device as MetalDevice ?? throw new EngineApiException("Metal",
            $"the active graphics device ({device?.BackendName ?? "none"}) is not a Metal device");
    }

    private static MetalShader AsMetalShader(Shader shader)
    {
        return shader as MetalShader ??
               throw new ArgumentException("The shader was not created by the Metal backend.");
    }
}
