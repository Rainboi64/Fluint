//
// VulkanGraphicsFactory.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using Fluint.Graphics.API.Common.Explicit;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.API.VK;

public sealed class VulkanGraphicsFactory : ExplicitGraphicsFactory
{
    private readonly VulkanDevice _device;

    public VulkanGraphicsFactory(IGraphicsDevice device) : base(From(device))
    {
        _device = From(device);
    }

    public override IPipeline CreatePipeline(Shader vertexShader, Shader pixelShader, IInputLayout inputLayout,
        IBlendState blendState, IDepthStencilState depthStencilState, IRasterizerState rasterizerState,
        Viewport viewport, PrimitiveTopology primitiveTopology)
    {
        return new VulkanPipeline(_device, AsVulkanShader(vertexShader), AsVulkanShader(pixelShader), inputLayout,
            blendState, depthStencilState, rasterizerState, viewport, primitiveTopology);
    }

    public override ISampler CreateSampler(TextureAddressMode addressModeU, TextureAddressMode addressModeV,
        Filter filter, ComparisonFunction comparisonFunction)
    {
        return new VulkanSampler(_device, addressModeU, addressModeV, filter, comparisonFunction);
    }

    protected override Shader NewShader()
    {
        return new VulkanShader(_device);
    }

    private static VulkanDevice From(IGraphicsDevice device)
    {
        return device as VulkanDevice ?? throw new EngineApiException("VK",
            $"the active graphics device ({device?.BackendName ?? "none"}) is not a Vulkan device");
    }

    private static VulkanShader AsVulkanShader(Shader shader)
    {
        return shader as VulkanShader ??
               throw new ArgumentException("The shader was not created by the Vulkan backend.");
    }
}
