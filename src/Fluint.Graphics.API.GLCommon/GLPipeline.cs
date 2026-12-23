//
// GLPipeline.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System;
using System.Collections.Generic;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;
using OpenTK.Graphics.OpenGL4;

namespace Fluint.Graphics.API.GLCommon;

/// <summary>
///     A linked shader program together with the fixed state it is drawn with.
///     <para>
///         Linking is where OpenGL checks that the vertex stage's outputs match the pixel stage's inputs, so a
///         mismatch fails here, when the pipeline is created, and not as a black screen at draw time.
///     </para>
/// </summary>
public sealed class GLPipeline : GLResource, IPipeline
{
    /// <summary>
    ///     A uniform block of the linked program: where it is bound and how many bytes the shader will read.
    /// </summary>
    public readonly record struct UniformBlock(string Name, int Slot, int SizeInBytes);

    private readonly List<UniformBlock> _uniformBlocks = [];

    public GLPipeline(GLDevice device, GLShader vertexShader, GLShader pixelShader, IInputLayout inputLayout,
        IBlendState blendState, IDepthStencilState depthStencilState, IRasterizerState rasterizerState,
        Viewport viewport, PrimitiveTopology primitiveTopology) : base(device)
    {
        try
        {
            if (vertexShader?.Stage != ShaderStage.Vertex || pixelShader?.Stage != ShaderStage.Pixel)
            {
                throw new ArgumentException("A pipeline needs one vertex shader and one pixel shader.");
            }

            VertexShader = vertexShader;
            PixelShader = pixelShader;
            Layout = GLInputLayout.From(inputLayout ?? vertexShader.InputLayout);
            Blend = GLBlendState.From(blendState);
            DepthStencil = GLDepthStencilState.From(depthStencilState);
            Rasterizer = GLRasterizerState.From(rasterizerState);
            Viewport = viewport;
            PrimitiveTopology = primitiveTopology;

            Program = Link(vertexShader, pixelShader);
            AssignBindings(vertexShader, pixelShader);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>
    ///     The OpenGL program name.
    /// </summary>
    public int Program
    {
        get;
    }

    public IReadOnlyList<UniformBlock> UniformBlocks => _uniformBlocks;

    internal GLInputLayout Layout
    {
        get;
    }

    internal GLBlendState Blend
    {
        get;
    }

    internal GLDepthStencilState DepthStencil
    {
        get;
    }

    internal GLRasterizerState Rasterizer
    {
        get;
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

    public IInputLayout InputLayout => Layout;

    public IRasterizerState RasterizerState => Rasterizer;

    public IDepthStencilState DepthStencilState => DepthStencil;

    public IBlendState BlendState => Blend;

    public Viewport Viewport
    {
        get;
        set;
    }

    internal static GLPipeline From(IPipeline pipeline)
    {
        return pipeline as GLPipeline ??
               throw new ArgumentException("The pipeline was not created by the OpenGL backend.");
    }

    protected override void Release()
    {
        if (Program != 0)
        {
            GL.DeleteProgram(Program);
        }
    }

    private int Link(GLShader vertexShader, GLShader pixelShader)
    {
        var name = $"{vertexShader.Name} + {pixelShader.Name}";
        var program = GL.CreateProgram();

        GL.AttachShader(program, vertexShader.Handle);
        GL.AttachShader(program, pixelShader.Handle);

        // Ties each vertex attribute to its location by name. A layout(location = n) in the shader wins over this.
        foreach (var attribute in Layout.Attributes)
        {
            GL.BindAttribLocation(program, attribute.Index, attribute.Name);
        }

        GL.LinkProgram(program);
        GL.GetProgram(program, GetProgramParameterName.LinkStatus, out var linked);

        // The program keeps its own copy of the compiled code; the stages can be reused or deleted from here on.
        GL.DetachShader(program, vertexShader.Handle);
        GL.DetachShader(program, pixelShader.Handle);

        if (linked == 0)
        {
            var log = GL.GetProgramInfoLog(program);
            GL.DeleteProgram(program);
            Device.Logger?.Error("[{0}] {1} failed to link: {2}", Device.BackendName, name, log);
            throw new EngineApiException(Device.BackendName, $"{name} failed to link:\n{log}");
        }

        Device.Label(ObjectLabelIdentifier.Program, program, name);
        return program;
    }

    /// <summary>
    ///     Connects the names used in the shaders to the slot numbers the command list binds resources to.
    /// </summary>
    private void AssignBindings(GLShader vertexShader, GLShader pixelShader)
    {
        GL.GetProgram(Program, GetProgramParameterName.ActiveUniformBlocks, out var blockCount);

        for (var index = 0; index < blockCount; index++)
        {
            GL.GetActiveUniformBlockName(Program, index, 256, out _, out string blockName);
            GL.GetActiveUniformBlock(Program, index, ActiveUniformBlockParameter.UniformBlockDataSize,
                out int size);

            if (!vertexShader.UniformBlockSlots.TryGetValue(blockName, out var slot) &&
                !pixelShader.UniformBlockSlots.TryGetValue(blockName, out slot))
            {
                Device.Logger?.Warning(
                    "[{0}] Uniform block '{1}' is not declared with UNIFORM_BLOCK(slot, name); it reads slot 0",
                    Device.BackendName, blockName);
                slot = 0;
            }

            GL.UniformBlockBinding(Program, index, slot);
            _uniformBlocks.Add(new UniformBlock(blockName, slot, size));
        }

        // A sampler uniform is an integer holding the number of the texture unit it reads from. Before OpenGL 4.1
        // a uniform can only be set on the program that is currently in use.
        GL.UseProgram(Program);

        foreach (var shader in new[] { vertexShader, pixelShader })
        {
            foreach (var (samplerName, slot) in shader.TextureSlots)
            {
                var location = GL.GetUniformLocation(Program, samplerName);
                if (location >= 0)
                {
                    GL.Uniform1(location, slot);
                }
            }
        }

        GL.UseProgram(0);
    }
}
