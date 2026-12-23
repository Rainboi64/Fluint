//
// IBlendState.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System;

namespace Fluint.Layer.Graphics.API;

/// <summary>
///     How a pixel shader's output is combined with what the render target already holds:
///     <c>result = source * SourceBlend (op) destination * DestinationBlend</c>, separately for colour and alpha.
///     It is immutable: describe it once, reuse it for every pass that needs it.
/// </summary>
public interface IBlendState : IDisposable
{
    bool IsBlendEnabled
    {
        get;
    }

    Blend SourceBlend
    {
        get;
    }

    Blend DestinationBlend
    {
        get;
    }

    BlendOperation BlendOperation
    {
        get;
    }

    Blend SourceAlphaBlend
    {
        get;
    }

    Blend DestinationAlphaBlend
    {
        get;
    }

    BlendOperation BlendOperationAlpha
    {
        get;
    }
}
