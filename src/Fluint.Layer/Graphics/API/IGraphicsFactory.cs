//
// IGraphicsFactory.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System.Collections.Generic;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Graphics.API;

/// <summary>
///     Creates GPU resources. Whoever calls a Create method owns the result and disposes it; see
///     <see cref="IGraphicsDevice" /> for what happens to resources nobody disposed.
/// </summary>
[Initialization(InitializationMethod.Scoped)]
public interface IGraphicsFactory : IModule
{
    /// <summary>
    ///     Whether <see cref="CreateShader" />, <see cref="CreatePipeline" /> and <see cref="IPipeline.Prepare" /> may be called on any
    ///     thread, so that a window goes on while something is compiled. Everything else belongs to the main thread, also disposing.
    /// </summary>
    bool CanCompileAnywhere
    {
        get;
    }

    IBlendState CreateBlendState(bool isBlendEnabled, Blend sourceBlend, Blend destinationBlend,
        BlendOperation blendOperation, Blend sourceAlphaBlend, Blend destinationAlphaBlend,
        BlendOperation blendOperationAlpha);

    ICommandList CreateCommandList();
    IConstantBuffer CreateConstantBuffer<T>(T constants) where T : unmanaged;

    IDepthStencilState CreateDepthStencilState(bool isDepthTestEnabled, bool isDepthWriteEnabled,
        ComparisonFunction depthComparison);

    /// <summary>
    ///     Combines two compiled shader stages and the fixed state they are drawn with. A null state object selects
    ///     that state's default: blending off; depth test and write on with less-or-equal; solid, no culling.
    ///     The pipeline does not take ownership of the shaders or state objects passed in.
    /// </summary>
    IPipeline CreatePipeline(Shader vertexShader, Shader pixelShader, IInputLayout inputLayout,
        IBlendState blendState, IDepthStencilState depthStencilState, IRasterizerState rasterizerState,
        Viewport viewport, PrimitiveTopology primitiveTopology);

    IRasterizerState CreateRasterizerState(CullMode cullMode, FillMode fillMode, bool isDepthClipEnabled,
        bool isScissorEnabled, bool isMultiSampleEnabled, bool isAntialiasedLineEnabled,
        bool isPolygonOffsetEnabled = false);

    ISampler CreateSampler(TextureAddressMode addressModeU, TextureAddressMode addressModeV, Filter filter,
        ComparisonFunction comparisonFunction);

    Shader CreateShader(ShaderStage shaderStage, string shaderText, VertexType vertexType,
        IEnumerable<(string, string)> macros);

    /// <summary>
    ///     Compiles one of the shaders that ship with the backend. <paramref name="shaderName" /> is a logical name
    ///     such as "debug.vert": the backend decides which directory, file extension and shading language that maps
    ///     to, so renderers never mention a path or a language.
    /// </summary>
    Shader CreateShaderFromFile(ShaderStage shaderStage, string shaderName, VertexType vertexType,
        IEnumerable<(string, string)> macros);

    /// <summary>
    ///     Creates an off-screen colour and depth target of the described size that can afterwards be sampled as a
    ///     texture; the editor draws each viewport into one.
    /// </summary>
    ISwapChain CreateSwapchain(SwapChainDescriptor swapChainDescriptor);

    ITextureFactory CreateTextureFactory();
    IVertexBuffer CreateVertexBuffer<T>(T[] vertices) where T : unmanaged;

    /// <summary>
    ///     <typeparamref name="T" /> must be <see cref="ushort" /> or <see cref="uint" />.
    /// </summary>
    IIndexBuffer CreateIndexBuffer<T>(T[] indices) where T : unmanaged;

    IStructuredBuffer CreateStructuredBuffer();

    IReadback CreateReadback();
}
