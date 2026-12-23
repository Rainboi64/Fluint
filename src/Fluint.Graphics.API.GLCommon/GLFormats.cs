//
// GLFormats.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using Fluint.Layer.Graphics.API;
using OpenTK.Graphics.OpenGL4;

namespace Fluint.Graphics.API.GLCommon;

/// <summary>
///     What one <see cref="Format" /> means to OpenGL. The API wants the same fact said three ways: how the GPU
///     stores a pixel (<see cref="InternalFormat" />), and what the bytes handed to an upload call look like
///     (<see cref="PixelFormat" /> names the channels, <see cref="PixelType" /> the type of each).
/// </summary>
public readonly record struct GLFormat(
    PixelInternalFormat InternalFormat,
    PixelFormat PixelFormat,
    PixelType PixelType)
{
    public static GLFormat From(Format format)
    {
        return format switch
        {
            Format.R8UNorm => new GLFormat(PixelInternalFormat.R8, PixelFormat.Red, PixelType.UnsignedByte),
            Format.R8G8B8UNorm => new GLFormat(PixelInternalFormat.Rgb8, PixelFormat.Rgb, PixelType.UnsignedByte),
            Format.R8G8B8A8UNorm => new GLFormat(PixelInternalFormat.Rgba8, PixelFormat.Rgba, PixelType.UnsignedByte),
            Format.R16UInt => new GLFormat(PixelInternalFormat.R16ui, PixelFormat.RedInteger,
                PixelType.UnsignedShort),
            Format.R32UInt => new GLFormat(PixelInternalFormat.R32ui, PixelFormat.RedInteger, PixelType.UnsignedInt),
            Format.R16G16Float => new GLFormat(PixelInternalFormat.Rg16f, PixelFormat.Rg, PixelType.HalfFloat),
            Format.R16G16B16A16Float => new GLFormat(PixelInternalFormat.Rgba16f, PixelFormat.Rgba,
                PixelType.HalfFloat),
            Format.R32Float => new GLFormat(PixelInternalFormat.R32f, PixelFormat.Red, PixelType.Float),
            Format.R32G32Float => new GLFormat(PixelInternalFormat.Rg32f, PixelFormat.Rg, PixelType.Float),
            Format.R32G32B32Float => new GLFormat(PixelInternalFormat.Rgb32f, PixelFormat.Rgb, PixelType.Float),
            Format.R32G32B32A32Float => new GLFormat(PixelInternalFormat.Rgba32f, PixelFormat.Rgba, PixelType.Float),
            Format.D24UnormS8UInt => new GLFormat(PixelInternalFormat.Depth24Stencil8, PixelFormat.DepthStencil,
                PixelType.UnsignedInt248),
            Format.D32Float => new GLFormat(PixelInternalFormat.DepthComponent32f, PixelFormat.DepthComponent,
                PixelType.Float),
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, null)
        };
    }
}
