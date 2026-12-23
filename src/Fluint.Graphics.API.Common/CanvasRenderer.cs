//
// CanvasRenderer.cs
//
// Copyright (C) 2022 Yaman Alhalabi

using Fluint.Layer.Graphics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Graphics.Renderers;

namespace Fluint.Graphics.API.Common;

/// <summary>
///     Copies a CPU-side <see cref="ICanvas" /> into a texture so it can be shown.
/// </summary>
public sealed class CanvasRenderer : ICanvasRenderer
{
    private readonly GraphicsDeviceBase _device;
    private ICanvas _canvas;
    private ITexture _texture;

    public CanvasRenderer(IGraphicsDevice device)
    {
        _device = GraphicsDeviceBase.From(device);
    }

    public ITexture Texture => _texture;

    public ICanvas Canvas
    {
        get => _canvas;
        set
        {
            _canvas = value;
            Update();
        }
    }

    public void Update()
    {
        if (_canvas == null || _canvas.Width <= 0 || _canvas.Height <= 0)
        {
            return;
        }

        // The canvas is recreated when its window is resized; the texture has to follow or the upload would read
        // the wrong number of pixels.
        if (_texture == null || _texture.Width != _canvas.Width || _texture.Height != _canvas.Height)
        {
            _texture?.Dispose();
            _texture = _device.CreateTexture(new TextureDescription(_canvas.Width, _canvas.Height,
                Format.R8G8B8A8UNorm, Filter.Linear, TextureAddressMode.Clamp, false,
                TextureViewType.ShaderResource));
        }

        _texture.SetData(_canvas.Pixels);
    }
}
