//
// VulkanConversions.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Silk.NET.Vulkan;
using Format = Fluint.Layer.Graphics.API.Format;
using PrimitiveTopology = Fluint.Layer.Graphics.API.PrimitiveTopology;
using VkFormat = Silk.NET.Vulkan.Format;
using VkTopology = Silk.NET.Vulkan.PrimitiveTopology;

namespace Fluint.Graphics.API.VK;

internal static class VulkanConversions
{
    /// <summary>
    ///     Vulkan functions return a code instead of throwing.
    /// </summary>
    public static void Check(this Result result, string what)
    {
        if (result != Result.Success)
        {
            throw new EngineApiException("VK", $"{what} failed: {result}");
        }
    }

    public static VkFormat ToVulkan(this Format format)
    {
        return format switch
        {
            Format.R8UNorm => VkFormat.R8Unorm,
            Format.R8G8B8A8UNorm => VkFormat.R8G8B8A8Unorm,
            Format.R16UInt => VkFormat.R16Uint,
            Format.R32UInt => VkFormat.R32Uint,
            Format.R16G16Float => VkFormat.R16G16Sfloat,
            Format.R16G16B16A16Float => VkFormat.R16G16B16A16Sfloat,
            Format.R32Float => VkFormat.R32Sfloat,
            Format.R32G32Float => VkFormat.R32G32Sfloat,
            Format.R32G32B32A32Float => VkFormat.R32G32B32A32Sfloat,
            Format.D24UnormS8UInt => VkFormat.D24UnormS8Uint,
            Format.D32Float => VkFormat.D32Sfloat,
            _ => throw new NotSupportedException(
                $"Vulkan GPUs do not generally support textures of format {format}; use the four-channel one.")
        };
    }

    public static VkFormat ToVulkanVertex(this Format format)
    {
        return format switch
        {
            Format.R32Float => VkFormat.R32Sfloat,
            Format.R32G32Float => VkFormat.R32G32Sfloat,
            Format.R32G32B32Float => VkFormat.R32G32B32Sfloat,
            Format.R32G32B32A32Float => VkFormat.R32G32B32A32Sfloat,
            Format.R8G8B8A8UNorm => VkFormat.R8G8B8A8Unorm,
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Not a vertex format.")
        };
    }

    public static VkTopology ToVulkan(this PrimitiveTopology topology)
    {
        return topology switch
        {
            PrimitiveTopology.TriangleList => VkTopology.TriangleList,
            PrimitiveTopology.LineList => VkTopology.LineList,
            PrimitiveTopology.LineStrip => VkTopology.LineStrip,
            _ => throw new ArgumentOutOfRangeException(nameof(topology), topology, null)
        };
    }

    public static CompareOp ToVulkan(this ComparisonFunction comparison)
    {
        return comparison switch
        {
            ComparisonFunction.Never => CompareOp.Never,
            ComparisonFunction.Less => CompareOp.Less,
            ComparisonFunction.Equal => CompareOp.Equal,
            ComparisonFunction.LessEqual => CompareOp.LessOrEqual,
            ComparisonFunction.Greater => CompareOp.Greater,
            ComparisonFunction.NotEqual => CompareOp.NotEqual,
            ComparisonFunction.GreaterEqual => CompareOp.GreaterOrEqual,
            ComparisonFunction.Always => CompareOp.Always,
            _ => throw new ArgumentOutOfRangeException(nameof(comparison), comparison, null)
        };
    }

    public static CullModeFlags ToVulkan(this CullMode cullMode)
    {
        return cullMode switch
        {
            CullMode.None => CullModeFlags.None,
            CullMode.Front => CullModeFlags.FrontBit,
            CullMode.Back => CullModeFlags.BackBit,
            _ => throw new ArgumentOutOfRangeException(nameof(cullMode), cullMode, null)
        };
    }

    public static BlendFactor ToVulkan(this Blend blend)
    {
        return blend switch
        {
            Blend.Zero => BlendFactor.Zero,
            Blend.One => BlendFactor.One,
            Blend.SourceColor => BlendFactor.SrcColor,
            Blend.InverseSourceColor => BlendFactor.OneMinusSrcColor,
            Blend.SourceAlpha => BlendFactor.SrcAlpha,
            Blend.InverseSourceAlpha => BlendFactor.OneMinusSrcAlpha,
            Blend.DestinationColor => BlendFactor.DstColor,
            Blend.InverseDestinationColor => BlendFactor.OneMinusDstColor,
            Blend.DestinationAlpha => BlendFactor.DstAlpha,
            Blend.InverseDestinationAlpha => BlendFactor.OneMinusDstAlpha,
            _ => throw new ArgumentOutOfRangeException(nameof(blend), blend, null)
        };
    }

    public static BlendOp ToVulkan(this BlendOperation operation)
    {
        return operation switch
        {
            BlendOperation.Add => BlendOp.Add,
            BlendOperation.Subtract => BlendOp.Subtract,
            BlendOperation.Min => BlendOp.Min,
            BlendOperation.Max => BlendOp.Max,
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, null)
        };
    }

    public static SamplerAddressMode ToVulkan(this TextureAddressMode addressMode)
    {
        return addressMode switch
        {
            TextureAddressMode.Border => SamplerAddressMode.ClampToBorder,
            TextureAddressMode.Clamp => SamplerAddressMode.ClampToEdge,
            TextureAddressMode.Mirror => SamplerAddressMode.MirroredRepeat,
            TextureAddressMode.Wrap => SamplerAddressMode.Repeat,
            _ => throw new ArgumentOutOfRangeException(nameof(addressMode), addressMode, null)
        };
    }
}
