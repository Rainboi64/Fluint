//
// WebGLDevice.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using System.Collections.Generic;
using Fluint.Graphics.API.Common;
using Fluint.Graphics.API.Common.Windowing;
using Fluint.Graphics.API.GLCommon;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using OpenTK.Graphics.OpenGL4;
using GL = Fluint.Graphics.API.GLCommon.GL;

namespace Fluint.Graphics.API.WebGL;

/// <summary>
///     WebGL2 is OpenGL ES 3.0 with a few rules more, and that is close to OpenGL 3.3: the same calls, minus some. This
///     class holds what has to be done in another way.
/// </summary>
/// <remarks>
///     What is missing and cannot be replaced: the address mode <see cref="TextureAddressMode.Border" />, and in some browsers triangles
///     as their edges (<see cref="FillMode.Wireframe" />).
/// </remarks>
public sealed class WebGLDevice(ModulePacket packet) : GLDevice(packet)
{
    // GLSL ES has no numbers without a stated precision, and no buffer textures: see WebGLStructuredBuffer.
    private const string Prelude =
        """
        precision highp float;
        precision highp int;
        precision highp sampler2D;
        #define UNIFORM_BLOCK(slot, name) layout(std140) uniform name
        #define STRUCTURED_BUFFER(slot, name) uniform sampler2D name
        #define STRUCTURED_LOAD(name, index) structured_load(name, index)
        #define TEXTURE_2D(slot, name) uniform sampler2D name
        #define VARYING(location_)
        #define VERTEX_ID gl_VertexID
        #define INSTANCE_ID gl_InstanceID
        vec4 structured_load(sampler2D from, int at) { return texelFetch(from, ivec2(at & 2047, at >> 11), 0); }

        """;

    private bool _canClampDepth, _canDrawEdges;
    private (int VertexArray, IReadOnlyList<VertexElement> Attributes, int Buffer, int Stride) _vertices;

    public override string BackendName => "WebGL2";

    public override Version ContextVersion => new(3, 0);

    public override string GlslVersionDirective => "#version 300 es";

    public override string GlslPrelude => Prelude;

    // The page waits for another process to answer, which took half of the time of a frame. Browsers write every error into their console by themselves.
    public override bool ChecksEveryPass => ValidateEveryCommand;

    public override void AttachSurface(IWindowSurface surface)
    {
        if (!WebGLCalls.TryCreateContext("#canvas"))
        {
            throw new EngineApiException(BackendName, "this browser gives the page no WebGL2");
        }

        base.AttachSurface(surface);
        _canClampDepth = HasExtension("GL_EXT_depth_clamp");
        _canDrawEdges = HasExtension("GL_WEBGL_polygon_mode");
    }

    // The only one that is there under another name is the first.
    protected override nint FindFunction(string name)
    {
        return WebGLCalls.Find(name == "glPolygonMode" ? "glPolygonModeWEBGL" : name);
    }

    // A buffer that was bound once as something else can never hold indices, and the other way round. So a new one is not bound at all.
    public override int CreateBuffer()
    {
        return GL.GenBuffer();
    }

    public override void IndexBufferData(int buffer, int sizeInBytes, IntPtr data, BufferUsageHint usage)
    {
        GL.BindVertexArray(0); // Otherwise the one that is bound would get these indices.
        BufferData(buffer, BufferTarget.ElementArrayBuffer, sizeInBytes, data, usage);
    }

    public override GLStructuredBuffer CreateStructuredBuffer()
    {
        return new WebGLStructuredBuffer(this);
    }

    public override void DrawElements(PrimitiveType type, int count, DrawElementsType indexType, IntPtr offset, int baseVertex)
    {
        // There is no call for this, so the attributes are read from further on instead.
        if (baseVertex != 0)
        {
            PointAttributes(baseVertex);
        }

        GL.DrawElements(type, count, indexType, offset);
        if (baseVertex != 0)
        {
            PointAttributes(0);
        }
    }

    public override void VertexArrayVertexBuffer(int vertexArray, IReadOnlyList<VertexElement> attributes, int buffer, int stride)
    {
        base.VertexArrayVertexBuffer(vertexArray, attributes, buffer, stride);
        _vertices = (vertexArray, attributes, buffer, stride);
    }

    private void PointAttributes(int firstVertex)
    {
        var (vertexArray, attributes, buffer, stride) = _vertices;
        GL.BindVertexArray(vertexArray);
        GL.BindBuffer(BufferTarget.ArrayBuffer, buffer);
        foreach (var attribute in attributes)
        {
            var (type, components, normalized) = GLInputLayout.Describe(attribute.Format);
            GL.VertexAttribPointer(attribute.Location, components, (VertexAttribPointerType)type, normalized, stride, attribute.Offset + firstVertex * stride);
        }
    }

    public override void SetFillMode(FillMode mode)
    {
        if (_canDrawEdges)
        {
            base.SetFillMode(mode);
        }
    }

    public override void SetOptional(EnableCap capability, bool enabled)
    {
        if (capability == EnableCap.DepthClamp && _canClampDepth)
        {
            base.SetOptional(capability, enabled);
        }
    }

    public override void ClearDepthValue(float depth)
    {
        GL.ClearDepth(depth);
    }

    // Only framebuffers can be read.
    protected override void ReadPixels(GLTextureView view, in GLFormat format, byte[] pixels)
    {
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, view.HasSamples ? AveragedFramebuffer(view) : GetFramebuffer([view], null));
        GL.ReadPixels(0, 0, view.Width, view.Height, format.PixelFormat, format.PixelType, pixels);
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, CurrentFramebuffer);
    }

    protected override void DrawNoColors()
    {
        GL.DrawBuffers(1, [DrawBuffersEnum.None]);
        GL.ReadBuffer(ReadBufferMode.None);
    }
}
