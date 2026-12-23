//
// IShader.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System;

namespace Fluint.Layer.Graphics.API;

/// <summary>
///     One compiled shader stage. A stage does nothing on its own; <see cref="IGraphicsFactory.CreatePipeline" />
///     combines a vertex and a pixel stage into something that can draw.
/// </summary>
public interface IShader : IDisposable
{
    ShaderStage Stage
    {
        get;
    }

    /// <summary>
    ///     For a vertex shader, the vertex layout it was compiled for; null for other stages.
    /// </summary>
    IInputLayout InputLayout
    {
        get;
    }

    void CompileFile(ShaderStage shaderStage, string filePath, VertexType vertexType);
    void CompileString(ShaderStage shaderStage, string shaderText, VertexType vertexType);
}
