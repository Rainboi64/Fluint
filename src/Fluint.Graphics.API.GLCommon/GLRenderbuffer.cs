//
// GLRenderbuffer.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using Fluint.Graphics.API.Common;
using Fluint.Layer.Graphics.API;
using OpenTK.Graphics.OpenGL4;

namespace Fluint.Graphics.API.GLCommon;

/// <summary>
///     Storage that can only be rendered into. Used for depth-stencil buffers that are never sampled.
/// </summary>
public sealed class GLRenderbuffer : GLResource, IDepthBuffer
{
    public GLRenderbuffer(GLDevice device, int width, int height, Format format, int samples = 1) : base(device)
    {
        try
        {
            var glFormat = GLFormat.From(format);
            if (!TextureFormats.IsDepth(format))
            {
                throw new ArgumentException($"{format} is not a depth format.", nameof(format));
            }

            Handle = device.CreateRenderbuffer((RenderbufferStorage)glFormat.InternalFormat, width, height, samples);
            View = new GLTextureView(this, Handle, TextureViewType.DepthStencil, width, height, format,
                true, samples);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public int Handle
    {
        get;
    }

    public TextureView View
    {
        get;
    }

    protected override void Release()
    {
        if (View != null)
        {
            Device.ForgetView((GLTextureView)View);
        }

        if (Handle != 0)
        {
            GL.DeleteRenderbuffer(Handle);
        }
    }
}
