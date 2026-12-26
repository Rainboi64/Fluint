//
// OffscreenSwapChain.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.API.Common;

/// <summary>
///     An off-screen colour texture with a depth-stencil buffer of the same size. It owns both and releases both.
/// </summary>
public sealed class OffscreenSwapChain : ISwapChain
{
    private readonly GraphicsDeviceBase _device;
    private ITexture _color;
    private IDepthBuffer _depth;
    private SwapChainDescriptor _descriptor;

    public OffscreenSwapChain(GraphicsDeviceBase device, SwapChainDescriptor descriptor)
    {
        _device = device;
        Create(descriptor);
    }

    public TextureView TextureView => _color?.View;

    public TextureView DepthStencilView => _depth?.View;

    public void Present()
    {
        // Nothing to copy: the colour texture is rendered to directly and is ready to be sampled as it is. Samples
        // are averaged by the device whenever drawing into it ends.
    }

    public void Modify(SwapChainDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        if (_descriptor != null && descriptor.Width == _descriptor.Width && descriptor.Height == _descriptor.Height &&
            descriptor.ColorFormat == _descriptor.ColorFormat &&
            descriptor.DepthStencilFormat == _descriptor.DepthStencilFormat && descriptor.Samples == _descriptor.Samples)
        {
            return;
        }

        // A texture cannot change size once it has storage, so the old pair is released and a new one made.
        // That is also why the views must be read from the swap chain each frame.
        Dispose();
        Create(descriptor);
    }

    public void Dispose()
    {
        _color?.Dispose();
        _depth?.Dispose();
        _color = null;
        _depth = null;
    }

    private void Create(SwapChainDescriptor descriptor)
    {
        _descriptor = descriptor;

        var width = Math.Max(descriptor.Width, 1);
        var height = Math.Max(descriptor.Height, 1);

        _color = _device.CreateTexture(new TextureDescription(width, height, descriptor.ColorFormat, Filter.Nearest,
            TextureAddressMode.Clamp, false, TextureViewType.RenderTarget | TextureViewType.ShaderResource, descriptor.Samples));
        _depth = _device.CreateDepthBuffer(width, height, descriptor.DepthStencilFormat, descriptor.Samples);

        // See ISwapChain: whatever is drawn into this target leaves colour already multiplied by alpha.
        ((BackendTextureView)_color.View).IsPremultiplied = true;

        // New storage holds whatever was in that memory before. Clear it once so the image is never shown as
        // garbage before the first frame has been drawn into it.
        var list = _device.CreateCommandList();
        list.Begin("New Swap Chain", null);
        list.ClearRenderTarget(_color.View, new Color4(0f, 0f, 0f, 0f));
        list.ClearDepthStencil(_depth.View, 1f, 0);
        list.End();
        list.Submit();
    }
}
