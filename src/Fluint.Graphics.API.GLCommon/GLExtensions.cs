//
// OpenTKHelper.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System;
using Fluint.Layer.Graphics.API;
using OpenTK.Graphics.OpenGL4;

namespace Fluint.Graphics.API.GLCommon;

public static class GLExtensions
{
    public static TextureMagFilter MagFilterToOpenTK(this Filter filter)
    {
        return filter switch
        {
            Filter.None or Filter.Nearest => TextureMagFilter.Nearest,
            Filter.Linear or Filter.Anisotropic => TextureMagFilter.Linear,
            _ => throw new ArgumentOutOfRangeException(nameof(filter), filter, null)
        };
    }

    public static TextureMinFilter MinFilterToOpenTK(this Filter filter)
    {
        return filter switch
        {
            Filter.None or Filter.Nearest => TextureMinFilter.Nearest,
            Filter.Linear => TextureMinFilter.Linear,
            // Anisotropic filtering works across mip levels, so it needs a texture that was created with them.
            Filter.Anisotropic => TextureMinFilter.LinearMipmapLinear,
            _ => throw new ArgumentOutOfRangeException(nameof(filter), filter, null)
        };
    }

    public static TextureWrapMode ToOpenTK(this TextureAddressMode textureAddressMode)
    {
        return textureAddressMode switch
        {
            TextureAddressMode.Border => TextureWrapMode.ClampToBorder,
            TextureAddressMode.Clamp => TextureWrapMode.ClampToEdge,
            TextureAddressMode.Mirror => TextureWrapMode.MirroredRepeat,
            TextureAddressMode.Wrap => TextureWrapMode.Repeat,
            _ => throw new ArgumentOutOfRangeException(nameof(textureAddressMode), textureAddressMode, null)
        };
    }

    public static PrimitiveType ToOpenTK(this PrimitiveTopology primitiveTopology)
    {
        return primitiveTopology switch
        {
            PrimitiveTopology.TriangleList => PrimitiveType.Triangles,
            PrimitiveTopology.LineList => PrimitiveType.Lines,
            PrimitiveTopology.LineStrip => PrimitiveType.LineStrip,
            _ => throw new ArgumentOutOfRangeException(nameof(primitiveTopology), primitiveTopology, null)
        };
    }

    public static ShaderType ToOpenTK(this ShaderStage shaderStage)
    {
        return shaderStage switch
        {
            ShaderStage.Vertex => ShaderType.VertexShader,
            ShaderStage.Pixel => ShaderType.FragmentShader,
            ShaderStage.Geometry => ShaderType.GeometryShader,
            _ => throw new ArgumentOutOfRangeException(nameof(shaderStage), shaderStage,
                "This shader stage is not available in OpenGL 3.3.")
        };
    }

    public static DepthFunction ToDepthFunction(this ComparisonFunction comparisonFunction)
    {
        return comparisonFunction switch
        {
            ComparisonFunction.Never => DepthFunction.Never,
            ComparisonFunction.Less => DepthFunction.Less,
            ComparisonFunction.Equal => DepthFunction.Equal,
            ComparisonFunction.LessEqual => DepthFunction.Lequal,
            ComparisonFunction.Greater => DepthFunction.Greater,
            ComparisonFunction.NotEqual => DepthFunction.Notequal,
            ComparisonFunction.GreaterEqual => DepthFunction.Gequal,
            ComparisonFunction.Always => DepthFunction.Always,
            _ => throw new ArgumentOutOfRangeException(nameof(comparisonFunction), comparisonFunction, null)
        };
    }
}