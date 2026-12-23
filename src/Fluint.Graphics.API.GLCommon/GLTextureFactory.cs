//
// GLTextureFactory.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System.IO;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Fluint.Graphics.API.GLCommon;

public sealed class GLTextureFactory : ITextureFactory
{
    private const TextureViewType Sampled = TextureViewType.ShaderResource;

    private readonly GLDevice _device;
    private readonly ILogger _logger;

    public GLTextureFactory(GLDevice device, ILogger logger)
    {
        _device = device;
        _logger = logger;
    }

    public void Dispose()
    {
    }

    public ITexture CreateRenderTarget(int width, int height, Format format)
    {
        return new GLTexture(_device, width, height, format, Filter.Nearest, TextureAddressMode.Clamp, false,
            TextureViewType.RenderTarget | Sampled);
    }

    public ITexture CreateTexture(int width, int height, Format format, bool createMipMaps = true)
    {
        return new GLTexture(_device, width, height, format, Filter.Nearest, TextureAddressMode.Clamp,
            createMipMaps, Sampled);
    }

    public ITexture CreateTexture(int width, int height)
    {
        return CreateTexture(width, height, Format.R8G8B8A8UNorm, false);
    }

    public ITexture CreateTextureFromFile(string filePath, bool createMipMaps)
    {
        if (!File.Exists(filePath))
        {
            _logger?.Error("[{0}] Texture not found {1}", _device.BackendName, filePath);
            return CreateMissingTexture(createMipMaps);
        }

        using var image = Image.Load<Rgba32>(filePath);
        var pixels = new byte[image.Width * image.Height * 4];
        image.CopyPixelDataTo(pixels);

        var texture = CreateTexture(image.Width, image.Height, Format.R8G8B8A8UNorm, createMipMaps);
        texture.SetData(pixels);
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
