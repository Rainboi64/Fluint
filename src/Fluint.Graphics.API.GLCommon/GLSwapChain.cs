//
// GLSwapChain.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System;
using Fluint.Layer.Graphics.API;
using OpenTK.Graphics.OpenGL4;

namespace Fluint.Graphics.API.GLCommon;

/// <summary>
///     An off-screen colour texture with a depth-stencil renderbuffer of the same size. It owns both and releases
///     both, together with the framebuffer objects the device built around them.
/// </summary>
public sealed class GLSwapChain : ISwapChain
{
    private readonly GLDevice _device;
    private GLTexture _color;
    private GLRenderbuffer _depth;
    private SwapChainDescriptor _descriptor;

    public GLSwapChain(GLDevice device, SwapChainDescriptor descriptor)
    {
        _device = device;
        Create(descriptor);
    }

    public TextureView TextureView => _color?.View;

    public TextureView DepthStencilView => _depth?.View;

    public void Present()
    {
        // Nothing to copy: the colour texture is rendered to directly and is ready to be sampled as it is. A
        // multisampled swap chain would resolve its samples into the texture here.
    }

    public void Modify(SwapChainDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        if (_descriptor != null && descriptor.Width == _descriptor.Width && descriptor.Height == _descriptor.Height &&
            descriptor.ColorFormat == _descriptor.ColorFormat &&
            descriptor.DepthStencilFormat == _descriptor.DepthStencilFormat)
        {
            return;
        }

        // A texture cannot change size once it has storage, so the old pair is released and a new one made.
        // That is also why the views must be read from the swap chain each frame.
        Release();
        Create(descriptor);
    }

    public void Dispose()
    {
        Release();
    }

    private void Create(SwapChainDescriptor descriptor)
    {
        _descriptor = descriptor;

        var width = Math.Max(descriptor.Width, 1);
        var height = Math.Max(descriptor.Height, 1);

        _color = new GLTexture(_device, width, height, descriptor.ColorFormat, Filter.Nearest,
            TextureAddressMode.Clamp, false, TextureViewType.RenderTarget | TextureViewType.ShaderResource);
        _depth = new GLRenderbuffer(_device, width, height, descriptor.DepthStencilFormat);
        _device.SetPremultiplied(_color.Handle, true);

        // New storage holds whatever was in that memory before. Clear it once so the image is never shown as
        // garbage before the first frame has been drawn into it.
        var previous = _device.CurrentFramebuffer;
        var views = new[] { (GLTextureView)_color.View };

        GL.BindFramebuffer(FramebufferTarget.Framebuffer, _device.GetFramebuffer(views, _depth.View));
        GL.Disable(EnableCap.ScissorTest);
        GL.ColorMask(true, true, true, true);
        GL.DepthMask(true);
        GL.ClearColor(0f, 0f, 0f, 0f);
        GL.ClearDepth(1.0);
        GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit | ClearBufferMask.StencilBufferBit);
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, previous);
    }

    private void Release()
    {
        if (_color != null)
        {
            // OpenGL will hand this number to some later texture; the mark must not outlive the texture.
            _device.SetPremultiplied(_color.Handle, false);
        }

        _color?.Dispose();
        _depth?.Dispose();
        _color = null;
        _depth = null;
    }
}
