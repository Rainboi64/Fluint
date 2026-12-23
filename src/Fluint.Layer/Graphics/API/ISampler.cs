//
// ISampler.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System;

namespace Fluint.Layer.Graphics.API;

/// <summary>
///     How a texture is read: filtering and what happens outside the 0..1 range. It is a separate object from the
///     texture so one texture can be sampled in different ways.
/// </summary>
public interface ISampler : IDisposable
{
    TextureAddressMode AddressModeU
    {
        get;
    }

    TextureAddressMode AddressModeV
    {
        get;
    }

    Filter Filter
    {
        get;
    }

    /// <summary>
    ///     <see cref="ComparisonFunction.Never" /> for an ordinary sampler; anything else makes it a comparison
    ///     (shadow) sampler.
    /// </summary>
    ComparisonFunction ComparisonFunction
    {
        get;
    }
}
