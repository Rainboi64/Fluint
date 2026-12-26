// 
// ITextureFactory.cs
// 
// Copyright (C) 2021 Yaman Alhalabi

using System;

namespace Fluint.Layer.Graphics.API;

public interface ITextureFactory : IDisposable
{
    /// <summary>A texture to draw into, and to read afterwards.</summary>
    /// <param name="width">In pixels.</param>
    /// <param name="height">In pixels.</param>
    /// <param name="format">What it can hold.</param>
    /// <param name="samples">
    ///     How many places in every pixel the edges of triangles are tested at: 1 or 4. With several the edges are smooth. Whoever reads the texture
    ///     gets their average, which is made whenever drawing into it ends. The samples themselves are kept, so drawing can go on later.
    ///     Everything that is drawn into together needs the same number.
    /// </param>
    ITexture CreateRenderTarget(int width, int height, Format format, int samples = 1);

    ITexture CreateTexture(int width, int height, Format format, bool createMipMaps = true);
    ITexture CreateTexture(int width, int height);

    ITexture CreateTextureFromFile(string filePath, bool createMipMaps);
}