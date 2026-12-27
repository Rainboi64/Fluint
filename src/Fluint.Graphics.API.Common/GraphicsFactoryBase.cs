//
// GraphicsFactoryBase.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using System.Collections.Generic;
using System.IO;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.API.Common;

/// <summary>
///     The factory methods that do not depend on the graphics API.
/// </summary>
public abstract class GraphicsFactoryBase : IGraphicsFactory
{
    private readonly GraphicsDeviceBase _device;

    protected GraphicsFactoryBase(GraphicsDeviceBase device)
    {
        _device = device;
    }

    /// <summary>
    ///     Where the GLSL files live: next to this assembly, wherever the build put it.
    /// </summary>
    public static string ShaderDirectory
    {
        get
        {
            var assemblyDirectory = Path.GetDirectoryName(typeof(GraphicsFactoryBase).Assembly.Location);
            return Path.Combine(string.IsNullOrEmpty(assemblyDirectory) ? AppContext.BaseDirectory : assemblyDirectory,
                "shaders");
        }
    }

    public virtual bool CanCompileAnywhere => false;

    public IBlendState CreateBlendState(bool isBlendEnabled, Blend sourceBlend, Blend destinationBlend,
        BlendOperation blendOperation, Blend sourceAlphaBlend, Blend destinationAlphaBlend,
        BlendOperation blendOperationAlpha)
    {
        return new BlendState(isBlendEnabled, sourceBlend, destinationBlend, blendOperation, sourceAlphaBlend,
            destinationAlphaBlend, blendOperationAlpha);
    }

    public IDepthStencilState CreateDepthStencilState(bool isDepthTestEnabled, bool isDepthWriteEnabled,
        ComparisonFunction depthComparison)
    {
        return new DepthStencilState(isDepthTestEnabled, isDepthWriteEnabled, depthComparison);
    }

    public IRasterizerState CreateRasterizerState(CullMode cullMode, FillMode fillMode, bool isDepthClipEnabled,
        bool isScissorEnabled, bool isMultiSampleEnabled, bool isAntialiasedLineEnabled,
        bool isPolygonOffsetEnabled = false)
    {
        return new RasterizerState(cullMode, fillMode, isDepthClipEnabled, isScissorEnabled, isMultiSampleEnabled,
            isAntialiasedLineEnabled, isPolygonOffsetEnabled);
    }

    public IReadback CreateReadback()
    {
        return _device.CreateReadback();
    }

    public ICommandList CreateCommandList()
    {
        return _device.CreateCommandList();
    }

    public ISwapChain CreateSwapchain(SwapChainDescriptor swapChainDescriptor)
    {
        return new OffscreenSwapChain(_device, swapChainDescriptor);
    }

    public ITextureFactory CreateTextureFactory()
    {
        return new TextureFactory(_device);
    }

    public Shader CreateShader(ShaderStage shaderStage, string shaderText, VertexType vertexType,
        IEnumerable<(string, string)> macros)
    {
        var shader = NewShader(macros);
        shader.CompileString(shaderStage, shaderText, vertexType);
        return shader;
    }

    public Shader CreateShaderFromFile(ShaderStage shaderStage, string shaderName, VertexType vertexType,
        IEnumerable<(string, string)> macros)
    {
        var shader = NewShader(macros);
        shader.CompileFile(shaderStage, Path.Combine(ShaderDirectory, shaderName + ".glsl"), vertexType);
        return shader;
    }

    public abstract IConstantBuffer CreateConstantBuffer<T>(T constants) where T : unmanaged;

    public abstract IPipeline CreatePipeline(Shader vertexShader, Shader pixelShader, IInputLayout inputLayout,
        IBlendState blendState, IDepthStencilState depthStencilState, IRasterizerState rasterizerState,
        Viewport viewport, PrimitiveTopology primitiveTopology);

    public abstract ISampler CreateSampler(TextureAddressMode addressModeU, TextureAddressMode addressModeV,
        Filter filter, ComparisonFunction comparisonFunction);

    public abstract IVertexBuffer CreateVertexBuffer<T>(T[] vertices) where T : unmanaged;
    public abstract IIndexBuffer CreateIndexBuffer<T>(T[] indices) where T : unmanaged;
    public abstract IStructuredBuffer CreateStructuredBuffer();

    /// <summary>
    ///     An empty shader object of the backend's type, ready to compile.
    /// </summary>
    protected abstract Shader NewShader();

    private Shader NewShader(IEnumerable<(string, string)> macros)
    {
        var shader = NewShader();

        foreach (var (name, value) in macros ?? [])
        {
            shader.AddMacro(name, value);
        }

        return shader;
    }
}
