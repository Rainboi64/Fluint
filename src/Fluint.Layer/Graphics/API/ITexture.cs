//
// ITexture.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System;

namespace Fluint.Layer.Graphics.API;

public interface ITexture : IDisposable
{
    int Width
    {
        get;
    }

    int Height
    {
        get;
    }

    Format Format
    {
        get;
    }

    TextureView View
    {
        get;
    }

    /// <summary>
    ///     Replaces the whole image. <paramref name="data" /> is tightly packed in the texture's
    ///     <see cref="Format" />; its first row is the one sampled at v = 0.
    /// </summary>
    void SetData<T>(T[] data) where T : unmanaged;

    /// <summary>
    ///     Replaces some rows of an image without mipmaps and leaves the others as they are. What was drawn before still sees the old ones.
    /// </summary>
    /// <param name="data">All of the image, as for <see cref="SetData{T}" />.</param>
    /// <param name="first">The first row to be replaced.</param>
    /// <param name="count">How many.</param>
    void SetRows<T>(T[] data, int first, int count) where T : unmanaged;
}
