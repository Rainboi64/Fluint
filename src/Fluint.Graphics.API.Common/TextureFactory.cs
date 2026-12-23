//
// TextureFactory.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System;
using System.IO;
using Fluint.Layer.Graphics.API;
using StbImageSharp;

namespace Fluint.Graphics.API.Common;

public sealed class TextureFactory : ITextureFactory
{
    private readonly GraphicsDeviceBase _device;

    public TextureFactory(GraphicsDeviceBase device)
    {
        _device = device;
    }

    public void Dispose()
    {
    }

    public ITexture CreateRenderTarget(int width, int height, Format format)
    {
        return _device.CreateTexture(new TextureDescription(width, height, format, Filter.Nearest,
            TextureAddressMode.Clamp, false, TextureViewType.RenderTarget | TextureViewType.ShaderResource));
    }

    public ITexture CreateTexture(int width, int height, Format format, bool createMipMaps = true)
    {
        return _device.CreateTexture(new TextureDescription(width, height, format, Filter.Nearest,
            TextureAddressMode.Clamp, createMipMaps, TextureViewType.ShaderResource));
    }

    public ITexture CreateTexture(int width, int height)
    {
        return CreateTexture(width, height, Format.R8G8B8A8UNorm, false);
    }

    public ITexture CreateTextureFromFile(string filePath, bool createMipMaps)
    {
        if (!File.Exists(filePath))
        {
            _device.Logger?.Error("[{0}] Texture not found {1}", _device.BackendName, filePath);
            return CreateMissingTexture(createMipMaps);
        }

        ImageResult image;
        try
        {
            // PNG, JPEG, BMP, TGA, PSD, GIF (its first frame) and HDR, always as four bytes per pixel.
            image = ImageResult.FromMemory(File.ReadAllBytes(filePath), ColorComponents.RedGreenBlueAlpha);
        }
        catch (Exception exception)
        {
            // A damaged or unknown file is any exception here, and no reason to stop the program.
            _device.Logger?.Error("[{0}] Texture {1} could not be read: {2}", _device.BackendName, filePath, exception.Message);
            return CreateMissingTexture(createMipMaps);
        }

        var texture = CreateTexture(image.Width, image.Height, Format.R8G8B8A8UNorm, createMipMaps);
        texture.SetData(image.Data);
        return texture;
    }

    /// <summary>
    ///     A black and white checkerboard, so a missing file is obvious on screen instead of invisible.
    /// </summary>
    private ITexture CreateMissingTexture(bool createMipMaps)
    {
        const int size = 256;
        const int cellSize = 50;

        var pixels = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var index = (y * size + x) * 4;
                var shade = (x / cellSize + y / cellSize) % 2 == 0 ? (byte)255 : (byte)0;
                pixels[index] = shade;
                pixels[index + 1] = shade;
                pixels[index + 2] = shade;
                pixels[index + 3] = 255;
            }
        }

        var texture = CreateTexture(size, size, Format.R8G8B8A8UNorm, createMipMaps);
        texture.SetData(pixels);
        return texture;
    }
}
