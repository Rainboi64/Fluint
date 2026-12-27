//
// GL46Device.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System;
using System.Collections.Generic;
using Fluint.Graphics.API.Common;
using Fluint.Graphics.API.GLCommon;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using OpenTK.Graphics.OpenGL4;
// What only OpenGL 4.6 has is called through OpenTK.
using GL = OpenTK.Graphics.OpenGL4.GL;
using OpenTK.Windowing.Common;

// macOS never went past OpenGL 4.1, so this backend cannot start there. Nobody has run it on real hardware yet, hence
// the low priority: it has to be asked for.
[assembly: GraphicsBackend("GL46", Family = "GL", Priority = 2, Platforms = ["windows", "linux"])]

namespace Fluint.Graphics.API.GL46;

/// <summary>
///     The OpenGL 4.6 core backend. It shares everything with the 3.3 backend except the methods below, which
///     replace "bind, then edit what is bound" with direct state access (DSA, core since OpenGL 4.5): each call
///     names the object it changes.
///     <para>
///         The practical gain is that creating or updating a resource can no longer disturb what is bound for
///         drawing, and that objects can carry debug labels.
///     </para>
///     <para>
///         A DSA call only accepts an object made by one of the <c>glCreate*</c> functions. A name from
///         <c>glGen*</c> is just a reserved number until it is bound for the first time, which is why every
///         creation method is overridden together with the methods that edit its result.
///     </para>
/// </summary>
public sealed class GL46Device : GLDevice
{
    public GL46Device(ModulePacket packet) : base(packet)
    {
    }

    public override string BackendName => "GL46";

    public override Version ContextVersion => new(4, 6);

    public override string GlslVersionDirective => "#version 460 core";

#if DEBUG
    // A debug context makes the driver report every error, with a description, through the debug callback.
    public override ContextFlags ContextFlags => ContextFlags.ForwardCompatible | ContextFlags.Debug;
#endif

    public override int CreateBuffer()
    {
        GL.CreateBuffers(1, out int buffer);
        return buffer;
    }

    public override void BufferData(int buffer, BufferTarget target, int sizeInBytes, IntPtr data,
        BufferUsageHint usage)
    {
        // Not glNamedBufferStorage: that makes the size permanent, and buffers here are re-filled with a
        // different amount of data whenever their contents change.
        GL.NamedBufferData(buffer, sizeInBytes, data, usage);
    }

    public override void BufferSubData(int buffer, BufferTarget target, int sizeInBytes, IntPtr data)
    {
        GL.NamedBufferSubData(buffer, IntPtr.Zero, sizeInBytes, data);
    }

    public override int CreateTexture2D(int width, int height, int mipLevels, PixelInternalFormat internalFormat,
        PixelFormat format, PixelType type)
    {
        GL.CreateTextures(TextureTarget.Texture2D, 1, out int texture);

        // Immutable storage: size, format and number of mip levels are fixed here for the texture's lifetime.
        // Both enums hold the same OpenGL constants; the binding just types this parameter differently.
        GL.TextureStorage2D(texture, mipLevels, (SizedInternalFormat)internalFormat, width, height);
        return texture;
    }

    public override void TextureSubImage2D(int texture, int firstRow, int width, int height, PixelFormat format, PixelType type,
        IntPtr data)
    {
        GL.TextureSubImage2D(texture, 0, 0, firstRow, width, height, format, type, data);
    }

    public override void GenerateMipmaps(int texture)
    {
        GL.GenerateTextureMipmap(texture);
    }

    public override void TextureParameter(int texture, TextureParameterName name, int value)
    {
        GL.TextureParameter(texture, name, value);
    }

    public override int CreateBufferTexture(int buffer)
    {
        GL.CreateTextures(TextureTarget.TextureBuffer, 1, out int texture);
        GL.TextureBuffer(texture, SizedInternalFormat.Rgba32f, buffer);
        return texture;
    }

    public override void BindTextureUnit(int unit, TextureTarget target, int texture)
    {
        // The texture knows its own target, so the unit number is all that is needed.
        GL.BindTextureUnit(unit, texture);
    }

    public override int CreateRenderbuffer(RenderbufferStorage storage, int width, int height, int samples = 1)
    {
        GL.CreateRenderbuffers(1, out int renderbuffer);
        if (samples > 1)
        {
            GL.NamedRenderbufferStorageMultisample(renderbuffer, samples, storage, width, height);
        }
        else
        {
            GL.NamedRenderbufferStorage(renderbuffer, storage, width, height);
        }

        return renderbuffer;
    }

    protected override int CreateFramebuffer(GLTextureView[] colors, GLTextureView depth)
    {
        GL.CreateFramebuffers(1, out int framebuffer);

        for (var i = 0; i < colors.Length; i++)
        {
            Attach(framebuffer, FramebufferAttachment.ColorAttachment0 + i, colors[i]);
        }

        if (depth != null)
        {
            Attach(framebuffer, depth.HasStencil ? FramebufferAttachment.DepthStencilAttachment
                : FramebufferAttachment.DepthAttachment, depth);
        }

        if (colors.Length == 0)
        {
            GL.NamedFramebufferDrawBuffer(framebuffer, DrawBufferMode.None);
            GL.NamedFramebufferReadBuffer(framebuffer, ReadBufferMode.None);
        }
        else
        {
            GL.NamedFramebufferDrawBuffers(framebuffer, colors.Length, ColorAttachments(colors.Length));
        }

        var status = GL.CheckNamedFramebufferStatus(framebuffer, FramebufferTarget.Framebuffer);
        if (status != FramebufferStatus.FramebufferComplete)
        {
            GL.DeleteFramebuffer(framebuffer);
            throw new EngineApiException(BackendName, $"render target combination is not usable: {status}");
        }

        return framebuffer;

        static void Attach(int framebuffer, FramebufferAttachment attachment, GLTextureView view)
        {
            if (view.IsRenderbuffer)
            {
                GL.NamedFramebufferRenderbuffer(framebuffer, attachment, RenderbufferTarget.Renderbuffer,
                    view.DrawnName);
            }
            else
            {
                GL.NamedFramebufferTexture(framebuffer, attachment, view.Name, 0);
            }
        }
    }

    public override int CreateVertexArray(IReadOnlyList<VertexElement> attributes)
    {
        GL.CreateVertexArrays(1, out int vertexArray);

        // Since 4.3 the format of an attribute and the buffer it reads from are two separate things. The format
        // is described once, here; every attribute reads from "binding 0", and attaching a buffer later is a
        // single call that fills that binding.
        foreach (var attribute in attributes)
        {
            var (type, components, normalized) = GLInputLayout.Describe(attribute.Format);

            GL.EnableVertexArrayAttrib(vertexArray, attribute.Location);
            GL.VertexArrayAttribFormat(vertexArray, attribute.Location, components, type, normalized,
                attribute.Offset);
            GL.VertexArrayAttribBinding(vertexArray, attribute.Location, 0);
        }

        return vertexArray;
    }

    public override void VertexArrayVertexBuffer(int vertexArray, IReadOnlyList<VertexElement> attributes,
        int buffer, int stride)
    {
        GL.VertexArrayVertexBuffer(vertexArray, 0, buffer, IntPtr.Zero, stride);
    }

    public override void VertexArrayIndexBuffer(int vertexArray, int buffer)
    {
        GL.VertexArrayElementBuffer(vertexArray, buffer);
    }

    public override void Label(ObjectLabelIdentifier kind, int name, string label)
    {
        GL.ObjectLabel(kind, name, label.Length, label);
    }
}
