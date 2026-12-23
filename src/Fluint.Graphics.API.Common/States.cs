//
// States.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using Fluint.Layer.Graphics.API;

namespace Fluint.Graphics.API.Common;

// Plain descriptions, shared by every backend. OpenGL turns them into switches on the context when a pass begins;
// Metal and Vulkan bake most of them into a pipeline object. They are records so that two descriptions with the
// same contents count as equal, which is what lets those backends look up a pipeline they have already built.

public sealed record BlendState(
    bool IsBlendEnabled,
    Blend SourceBlend,
    Blend DestinationBlend,
    BlendOperation BlendOperation,
    Blend SourceAlphaBlend,
    Blend DestinationAlphaBlend,
    BlendOperation BlendOperationAlpha) : IBlendState
{
    /// <summary>
    ///     Used when a pipeline is created without a blend state: the pixel shader's output replaces the target.
    /// </summary>
    public static readonly BlendState Default = new(false, Blend.One, Blend.Zero, BlendOperation.Add, Blend.One,
        Blend.Zero, BlendOperation.Add);

    public void Dispose()
    {
    }

    public static BlendState From(IBlendState state)
    {
        return state switch
        {
            null => Default,
            BlendState own => own,
            _ => throw new ArgumentException("The blend state was not created by this graphics factory.")
        };
    }
}

public sealed record DepthStencilState(
    bool IsDepthTestEnabled,
    bool IsDepthWriteEnabled,
    ComparisonFunction DepthComparison) : IDepthStencilState
{
    /// <summary>
    ///     Used when a pipeline is created without a depth-stencil state: nearer pixels win and record their depth.
    /// </summary>
    public static readonly DepthStencilState Default = new(true, true, ComparisonFunction.LessEqual);

    public void Dispose()
    {
    }

    public static DepthStencilState From(IDepthStencilState state)
    {
        return state switch
        {
            null => Default,
            DepthStencilState own => own,
            _ => throw new ArgumentException("The depth-stencil state was not created by this graphics factory.")
        };
    }
}

public sealed record RasterizerState(
    CullMode CullMode,
    FillMode FillMode,
    bool IsDepthClipEnabled,
    bool IsScissorEnabled,
    bool IsMultiSampleEnabled,
    bool IsAntialiasedLineEnabled,
    bool IsPolygonOffsetEnabled = false) : IRasterizerState
{
    /// <summary>
    ///     Used when a pipeline is created without a rasterizer state: filled triangles, both sides visible.
    /// </summary>
    public static readonly RasterizerState Default = new(CullMode.None, FillMode.Solid, true, false, false, false);

    public void Dispose()
    {
    }

    public static RasterizerState From(IRasterizerState state)
    {
        return state switch
        {
            null => Default,
            RasterizerState own => own,
            _ => throw new ArgumentException("The rasterizer state was not created by this graphics factory.")
        };
    }
}
