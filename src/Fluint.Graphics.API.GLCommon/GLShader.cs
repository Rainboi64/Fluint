//
// GLShader.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System.Collections.Generic;
using System.IO;
using Fluint.Graphics.API.Common;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using OpenTK.Graphics.OpenGL4;

namespace Fluint.Graphics.API.GLCommon;

/// <summary>
///     One compiled GLSL stage. The stage cannot draw by itself; <see cref="GLPipeline" /> links a vertex and a
///     pixel stage into a program.
/// </summary>
public sealed class GLShader : Shader
{
    private readonly GLDevice _device;
    private ShaderObject _object;

    public GLShader(GLDevice device)
    {
        _device = device;
    }

    /// <summary>
    ///     File name or other label used in error messages.
    /// </summary>
    public string Name
    {
        get;
        set;
    } = "<inline shader>";

    /// <summary>
    ///     The OpenGL shader name.
    /// </summary>
    public int Handle => _object?.Handle ?? 0;

    /// <summary>
    ///     Uniform block name to constant buffer slot, as declared with <c>UNIFORM_BLOCK</c>.
    /// </summary>
    public IReadOnlyDictionary<string, int> UniformBlockSlots
    {
        get;
        private set;
    }

    /// <summary>
    ///     Sampler name to texture slot, as declared with <c>TEXTURE_2D</c> or <c>STRUCTURED_BUFFER</c>.
    /// </summary>
    public IReadOnlyDictionary<string, int> TextureSlots
    {
        get;
        private set;
    }

    public override void Dispose()
    {
        _object?.Dispose();
        InputLayout?.Dispose();
    }

    protected override void CompileFileInternal(ShaderStage shaderStage, string filePath, VertexType vertexType)
    {
        Name = Path.GetFileName(filePath);
        CompileStringInternal(shaderStage, ShaderText.Read(_device.BackendName, filePath), vertexType);
    }

    protected override void CompileStringInternal(ShaderStage shaderStage, string shaderText, VertexType vertexType)
    {
        UniformBlockSlots = ShaderText.FindUniformBlockSlots(shaderText);
        TextureSlots = ShaderText.FindTextureSlots(shaderText);

        var handle = GL.CreateShader(shaderStage.ToOpenTK());
        GL.ShaderSource(handle, ShaderText.Assemble(_device.GlslVersionDirective, ShaderText.OpenGLPrelude, shaderStage,
            Macros, shaderText));
        GL.CompileShader(handle);

        GL.GetShader(handle, ShaderParameter.CompileStatus, out var compiled);
        if (compiled == 0)
        {
            var log = GL.GetShaderInfoLog(handle);
            GL.DeleteShader(handle);
            _device.Logger?.Error("[{0}] {1} failed to compile: {2}", _device.BackendName, Name, log);
            throw new EngineApiException(_device.BackendName, $"{Name} failed to compile:\n{log}");
        }

        _device.Label(ObjectLabelIdentifier.Shader, handle, Name);
        _object = new ShaderObject(_device, handle);

        if (shaderStage == ShaderStage.Vertex)
        {
            InputLayout = new GLInputLayout(_device, VertexLayouts.For(vertexType));
        }
    }

    private sealed class ShaderObject : GLResource
    {
        public ShaderObject(GLDevice device, int handle) : base(device)
        {
            Handle = handle;
        }

        public int Handle
        {
            get;
        }

        protected override void Release()
        {
            GL.DeleteShader(Handle);
        }
    }
}
