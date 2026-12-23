//
// IDepthStencilState.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System;

namespace Fluint.Layer.Graphics.API;

/// <summary>
///     Whether a pixel is compared against the depth buffer, whether it then writes its own depth, and which
///     comparison decides. Stencil is not modelled yet.
/// </summary>
public interface IDepthStencilState : IDisposable
{
    bool IsDepthTestEnabled
    {
        get;
    }

    bool IsDepthWriteEnabled
    {
        get;
    }

    ComparisonFunction DepthComparison
    {
        get;
    }
}
