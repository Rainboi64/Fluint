//
// GLGraphicsFactory.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System;
using System.Collections.Generic;
using System.IO;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.API.GLCommon;

/// <summary>
///     The factory of every OpenGL backend. It contains no version-specific code: anything that differs between
///     OpenGL versions goes through the <see cref="GLDevice" /> the module system supplies.
/// </summary>
public sealed class GLGraphicsFactory : IGraphicsFactory
{
    private readonly GLDevice _device;
    private readonly ILogger _logger;

    public GLGraphicsFactory(IGraphicsDevice device, ILogger logger)
    {
        _device = GLDevice.From(device);
        _logger = logger;
    }

    /// <summary>
    ///     Where the GLSL files live: next to this assembly, wherever the build put it.
    /// </summary>
    public static string ShaderDirectory
    {
        get
        {
            var assemblyDirectory = Path.GetDirectoryName(typeof(GLGraphicsFactory).Assembly.Location);
            return Path.Combine(string.IsNullOrEmpty(assemblyDirectory) ? AppContext.BaseDirectory : assemblyDirectory,
                "shaders");
        }
    }

    public IBlendState CreateBlendState(bool isBlendEnabled, Blend sourceBlend, Blend destinationBlend,
        BlendOperation blendOperation, Blend sourceAlphaBlend, Blend destinationAlphaBlend,
        BlendOperation blendOperationAlpha)
    {
        return new GLBlendState(isBlendEnabled, sourceBlend, destinationBlend, blendOperation, sourceAlphaBlend,
            destinationAlphaBlend, blendOperationAlpha);
    }

    public ICommandList CreateCommandList()
    {
        return new GLCommandList(_device);
    }

    public IConstantBuffer CreateConstantBuffer<T>(T constants) where T : unmanaged
    {
        return GLConstantBuffer.Create(_device, constants);
    }

    public IDepthStencilState CreateDepthStencilState(bool isDepthTestEnabled, bool isDepthWriteEnabled,
        ComparisonFunction depthComparison)
    {
        return new GLDepthStencilState(isDepthTestEnabled, isDepthWriteEnabled, depthComparison);
    }

    public IPipeline CreatePipeline(Shader vertexShader, Shader pixelShader, IInputLayout inputLayout,
        IBlendState blendState, IDepthStencilState depthStencilState, IRasterizerState rasterizerState,
        Viewport viewport, PrimitiveTopology primitiveTopology)
    {
        return new GLPipeline(_device, AsGLShader(vertexShader), AsGLShader(pixelShader), inputLayout, blendState,
            depthStencilState, rasterizerState, viewport, primitiveTopology);
    }

    public IRasterizerState CreateRasterizerState(CullMode cullMode, FillMode fillMode, bool isDepthClipEnabled,
        bool isScissorEnabled, bool isMultiSampleEnabled, bool isAntialiasedLineEnabled,
        bool isPolygonOffsetEnabled = false)
    {
        return new GLRasterizerState(cullMode, fillMode, isDepthClipEnabled, isScissorEnabled,
            isMultiSampleEnabled, isAntialiasedLineEnabled, isPolygonOffsetEnabled);
    }

    public ISampler CreateSampler(TextureAddressMode addressModeU, TextureAddressMode addressModeV, Filter filter,
        ComparisonFunction comparisonFunction)
    {
        return new GLSampler(_device, addressModeU, addressModeV, filter, comparisonFunction);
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

    public ISwapChain CreateSwapchain(SwapChainDescriptor swapChainDescriptor)
    {
        return new GLSwapChain(_device, swapChainDescriptor);
    }

    public ITextureFactory CreateTextureFactory()
    {
        return new GLTextureFactory(_device, _logger);
    }

    public IVertexBuffer CreateVertexBuffer<T>(T[] vertices) where T : unmanaged
    {
        var buffer = new GLVertexBuffer(_device);
        buffer.Initialize(vertices);
        return buffer;
    }

    public IIndexBuffer CreateIndexBuffer<T>(T[] indices) where T : unmanaged
    {
        return GLIndexBuffer.Create(_device, indices);
    }

    public IStructuredBuffer CreateStructuredBuffer()
    {
        return new GLStructuredBuffer(_device);
    }

    private GLShader NewShader(IEnumerable<(string, string)> macros)
    {
        var shader = new GLShader(_device);

        foreach (var (name, value) in macros ?? [])
        {
            shader.AddMacro(name, value);
        }

        return shader;
    }

    private static GLShader AsGLShader(Shader shader)
    {
        return shader as GLShader ?? throw new ArgumentException("The shader was not created by the OpenGL backend.");
    }
}
