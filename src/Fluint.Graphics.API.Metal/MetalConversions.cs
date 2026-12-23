//
// MetalConversions.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using Fluint.Layer.Graphics.API;
using SharpMetal.Metal;

namespace Fluint.Graphics.API.Metal;

internal static class MetalConversions
{
    public static MTLPixelFormat ToMetal(this Format format)
    {
        return format switch
        {
            Format.R8UNorm => MTLPixelFormat.R8Unorm,
            Format.R8G8B8A8UNorm => MTLPixelFormat.RGBA8Unorm,
            Format.R16UInt => MTLPixelFormat.R16Uint,
            Format.R32UInt => MTLPixelFormat.R32Uint,
            Format.R16G16Float => MTLPixelFormat.RG16Float,
            Format.R16G16B16A16Float => MTLPixelFormat.RGBA16Float,
            Format.R32Float => MTLPixelFormat.R32Float,
            Format.R32G32Float => MTLPixelFormat.RG32Float,
            Format.R32G32B32A32Float => MTLPixelFormat.RGBA32Float,
            Format.D32Float => MTLPixelFormat.Depth32Float,

            // Apple GPUs have no 24-bit depth; this is the nearest format that also has a stencil.
            Format.D24UnormS8UInt => MTLPixelFormat.Depth32FloatStencil8,
            _ => throw new NotSupportedException(
                $"Metal has no texture format {format}. Formats with three channels do not exist there; use the four-channel one.")
        };
    }

    public static MTLVertexFormat ToMetalVertex(this Format format)
    {
        return format switch
        {
            Format.R32Float => MTLVertexFormat.Float,
            Format.R32G32Float => MTLVertexFormat.Float2,
            Format.R32G32B32Float => MTLVertexFormat.Float3,
            Format.R32G32B32A32Float => MTLVertexFormat.Float4,
            Format.R8G8B8A8UNorm => MTLVertexFormat.UChar4Normalized,
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Not a vertex format.")
        };
    }

    public static MTLPrimitiveType ToMetal(this PrimitiveTopology topology)
    {
        return topology switch
        {
            PrimitiveTopology.TriangleList => MTLPrimitiveType.Triangle,
            PrimitiveTopology.LineList => MTLPrimitiveType.Line,
            PrimitiveTopology.LineStrip => MTLPrimitiveType.LineStrip,
            _ => throw new ArgumentOutOfRangeException(nameof(topology), topology, null)
        };
    }

    public static MTLCompareFunction ToMetal(this ComparisonFunction comparison)
    {
        return comparison switch
        {
            ComparisonFunction.Never => MTLCompareFunction.Never,
            ComparisonFunction.Less => MTLCompareFunction.Less,
            ComparisonFunction.Equal => MTLCompareFunction.Equal,
            ComparisonFunction.LessEqual => MTLCompareFunction.LessEqual,
            ComparisonFunction.Greater => MTLCompareFunction.Greater,
            ComparisonFunction.NotEqual => MTLCompareFunction.NotEqual,
            ComparisonFunction.GreaterEqual => MTLCompareFunction.GreaterEqual,
            ComparisonFunction.Always => MTLCompareFunction.Always,
            _ => throw new ArgumentOutOfRangeException(nameof(comparison), comparison, null)
        };
    }

    public static MTLCullMode ToMetal(this CullMode cullMode)
    {
        return cullMode switch
        {
            CullMode.None => MTLCullMode.None,
            CullMode.Front => MTLCullMode.Front,
            CullMode.Back => MTLCullMode.Back,
            _ => throw new ArgumentOutOfRangeException(nameof(cullMode), cullMode, null)
        };
    }

    public static MTLBlendFactor ToMetal(this Blend blend)
    {
        return blend switch
        {
            Blend.Zero => MTLBlendFactor.Zero,
            Blend.One => MTLBlendFactor.One,
            Blend.SourceColor => MTLBlendFactor.SourceColor,
            Blend.InverseSourceColor => MTLBlendFactor.OneMinusSourceColor,
            Blend.SourceAlpha => MTLBlendFactor.SourceAlpha,
            Blend.InverseSourceAlpha => MTLBlendFactor.OneMinusSourceAlpha,
            Blend.DestinationColor => MTLBlendFactor.DestinationColor,
            Blend.InverseDestinationColor => MTLBlendFactor.OneMinusDestinationColor,
            Blend.DestinationAlpha => MTLBlendFactor.DestinationAlpha,
            Blend.InverseDestinationAlpha => MTLBlendFactor.OneMinusDestinationAlpha,
            _ => throw new ArgumentOutOfRangeException(nameof(blend), blend, null)
        };
    }

    public static MTLBlendOperation ToMetal(this BlendOperation operation)
    {
        return operation switch
        {
            BlendOperation.Add => MTLBlendOperation.Add,
            BlendOperation.Subtract => MTLBlendOperation.Subtract,
            BlendOperation.Min => MTLBlendOperation.Min,
            BlendOperation.Max => MTLBlendOperation.Max,
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, null)
        };
    }

    public static MTLSamplerAddressMode ToMetal(this TextureAddressMode addressMode)
    {
        return addressMode switch
        {
            TextureAddressMode.Border => MTLSamplerAddressMode.ClampToBorderColor,
            TextureAddressMode.Clamp => MTLSamplerAddressMode.ClampToEdge,
            TextureAddressMode.Mirror => MTLSamplerAddressMode.MirrorRepeat,
            TextureAddressMode.Wrap => MTLSamplerAddressMode.Repeat,
            _ => throw new ArgumentOutOfRangeException(nameof(addressMode), addressMode, null)
        };
    }
}
